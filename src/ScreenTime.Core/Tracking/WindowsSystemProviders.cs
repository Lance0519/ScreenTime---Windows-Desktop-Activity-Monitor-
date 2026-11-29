using System.Collections.Concurrent;
using System.Diagnostics;

namespace ScreenTime.Core.Tracking;

public sealed record ForegroundAppSnapshot(
    string ExecutableName,
    string? ExecutablePath,
    string WindowClassName,
    string? WindowTitle = null);

public interface IForegroundWindowProvider
{
    ForegroundAppSnapshot? GetForegroundApp();
}

public interface IIdleTimeProvider
{
    TimeSpan GetIdleTime();
}

public interface IClock
{
    DateTime UtcNow { get; }
}

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}

public sealed class WindowsIdleTimeProvider : IIdleTimeProvider
{
    public TimeSpan GetIdleTime() => Win32Api.GetIdleTime();
}

/// <summary>
/// Event-driven Win32 foreground change hook (EVENT_SYSTEM_FOREGROUND).
/// Must be installed on a thread with a Windows message pump (such as the WPF UI thread).
/// </summary>
public sealed class WindowsForegroundEventHook : IDisposable
{
    private readonly Win32Api.WinEventDelegate _callback;
    private IntPtr _hookHandle;
    private bool _disposed;

    public event EventHandler? ForegroundWindowChanged;

    public WindowsForegroundEventHook()
    {
        _callback = OnWinEvent;
    }

    public void Start()
    {
        if (_hookHandle != IntPtr.Zero) return;
        _hookHandle = Win32Api.SetWinEventHook(
            Win32Api.EVENT_SYSTEM_FOREGROUND,
            Win32Api.EVENT_SYSTEM_FOREGROUND,
            IntPtr.Zero,
            _callback,
            0,
            0,
            Win32Api.WINEVENT_OUTOFCONTEXT);
    }

    private void OnWinEvent(
        IntPtr hWinEventHook,
        uint eventType,
        IntPtr hwnd,
        int idObject,
        int idChild,
        uint dwEventThread,
        uint dwmsEventTime)
    {
        if (eventType == Win32Api.EVENT_SYSTEM_FOREGROUND && hwnd != IntPtr.Zero)
        {
            ForegroundWindowChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_hookHandle != IntPtr.Zero)
        {
            Win32Api.UnhookWinEvent(_hookHandle);
            _hookHandle = IntPtr.Zero;
        }
    }
}

public sealed class WindowsForegroundWindowProvider : IForegroundWindowProvider
{
    // Cache PID -> (ExeName, ExePath) briefly so repeated polls on the same process avoid repeated OpenProcess syscalls.
    private readonly ConcurrentDictionary<uint, (string ExeName, string? ExePath, long StampTick)> _pidCache = new();
    private long _lastPruneTick = Environment.TickCount64;

    public ForegroundAppSnapshot? GetForegroundApp()
    {
        var hWnd = Win32Api.GetForegroundWindow();
        if (hWnd == IntPtr.Zero)
        {
            return null;
        }

        var className = Win32Api.GetWindowClassName(hWnd);
        var title = Win32Api.GetWindowTitle(hWnd);
        _ = Win32Api.GetWindowThreadProcessId(hWnd, out var pid);

        // If foreground is a child popup/dialog without its own process metadata, check root owner too.
        if (pid == 0)
        {
            var root = Win32Api.GetAncestor(hWnd, Win32Api.GA_ROOTOWNER);
            if (root != IntPtr.Zero && root != hWnd)
            {
                _ = Win32Api.GetWindowThreadProcessId(root, out pid);
                if (string.IsNullOrWhiteSpace(title))
                {
                    title = Win32Api.GetWindowTitle(root);
                }
            }
        }

        if (pid == 0)
        {
            return null;
        }

        var (exeName, exePath) = ResolveProcessInfo(pid, title);
        if (string.IsNullOrWhiteSpace(exeName))
        {
            return null;
        }

        // UWP / packaged Windows apps are hosted inside ApplicationFrameHost.exe.
        // Inspect child windows (preferring CoreWindow) to identify the real hosted application process.
        if (string.Equals(exeName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
        {
            var uwpPid = FindHostedUwpProcessId(hWnd, pid);
            if (uwpPid != 0)
            {
                var (uwpName, uwpPath) = ResolveProcessInfo(uwpPid, title);
                if (!string.IsNullOrWhiteSpace(uwpName) &&
                    !string.Equals(uwpName, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    return new ForegroundAppSnapshot(uwpName, uwpPath, className, title);
                }
            }
        }

        return new ForegroundAppSnapshot(exeName, exePath, className, title);
    }

    private (string ExeName, string? ExePath) ResolveProcessInfo(uint pid, string? windowTitle)
    {
        var nowTick = Environment.TickCount64;
        if (nowTick - _lastPruneTick > 60_000)
        {
            PruneStaleCache(nowTick);
            _lastPruneTick = nowTick;
        }

        if (_pidCache.TryGetValue(pid, out var cached) && (nowTick - cached.StampTick) < 30_000)
        {
            return (cached.ExeName, cached.ExePath);
        }

        var exePath = TryGetExecutablePath(pid);
        var exeName = ExtractExecutableName(pid, exePath);

        // Ultimate fallback for protected/elevated processes where Windows denies process inspection:
        // still record the app cleanly using its window title so no application is silently dropped.
        if (string.IsNullOrWhiteSpace(exeName) && !string.IsNullOrWhiteSpace(windowTitle))
        {
            exeName = $"pid-{pid}.exe";
        }

        if (!string.IsNullOrWhiteSpace(exeName))
        {
            _pidCache[pid] = (exeName, exePath, nowTick);
        }

        return (exeName ?? string.Empty, exePath);
    }

    private void PruneStaleCache(long nowTick)
    {
        foreach (var kv in _pidCache)
        {
            if (nowTick - kv.Value.StampTick > 60_000)
            {
                _pidCache.TryRemove(kv.Key, out _);
            }
        }
    }

    private static uint FindHostedUwpProcessId(IntPtr parentHwnd, uint hostPid)
    {
        uint coreWindowPid = 0;
        uint fallbackChildPid = 0;

        Win32Api.EnumChildWindows(parentHwnd, (childHwnd, lParam) =>
        {
            _ = Win32Api.GetWindowThreadProcessId(childHwnd, out var childPid);
            if (childPid != 0 && childPid != hostPid)
            {
                var childClass = Win32Api.GetWindowClassName(childHwnd);
                if (string.Equals(childClass, "Windows.UI.Core.CoreWindow", StringComparison.OrdinalIgnoreCase))
                {
                    coreWindowPid = childPid;
                    return false;
                }

                if (fallbackChildPid == 0)
                {
                    fallbackChildPid = childPid;
                }
            }
            return true;
        }, IntPtr.Zero);

        return coreWindowPid != 0 ? coreWindowPid : fallbackChildPid;
    }

    private static string? TryGetExecutablePath(uint pid)
    {
        var path = Win32Api.GetProcessExecutablePath(pid);
        if (!string.IsNullOrWhiteSpace(path))
        {
            return path;
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return proc.MainModule?.FileName;
        }
        catch
        {
            return null;
        }
    }

    private static string? ExtractExecutableName(uint pid, string? exePath)
    {
        if (!string.IsNullOrWhiteSpace(exePath))
        {
            return Path.GetFileName(exePath);
        }

        try
        {
            using var proc = Process.GetProcessById((int)pid);
            return string.IsNullOrWhiteSpace(proc.ProcessName) ? null : proc.ProcessName + ".exe";
        }
        catch
        {
            return null;
        }
    }
}
