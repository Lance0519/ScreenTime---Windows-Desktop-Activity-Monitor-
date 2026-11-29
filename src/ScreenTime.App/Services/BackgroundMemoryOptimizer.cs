using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using Microsoft.Data.Sqlite;

namespace ScreenTime.App.Services;

public static class BackgroundMemoryOptimizer
{
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSizeEx(
        IntPtr hProcess,
        IntPtr dwMinimumWorkingSetSize,
        IntPtr dwMaximumWorkingSetSize,
        uint flags);

    [DllImport("psapi.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EmptyWorkingSet(IntPtr hProcess);

    /// <summary>
    /// Aggressively releases UI caches, SQLite connection pools, Gen2/LOH managed memory,
    /// and trims the OS working set when ScreenTime transitions to background tray mode.
    /// </summary>
    public static void ReclaimBackgroundMemory()
    {
        try
        {
            AppIconCache.Clear();
            SqliteConnection.ClearAllPools();

            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
            GC.WaitForPendingFinalizers();
            GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
            GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);

            using var process = Process.GetCurrentProcess();
            var handle = process.Handle;
            _ = SetProcessWorkingSetSizeEx(handle, new IntPtr(-1), new IntPtr(-1), 0);
            _ = EmptyWorkingSet(handle);
        }
        catch
        {
            // Non-critical memory trim.
        }
    }
}
