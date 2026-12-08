using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using ScreenTime.Core.Data;

namespace ScreenTime.Core.Tracking;

public sealed partial class ApplicationNameResolver
{
    private readonly ConcurrentDictionary<string, string> _pathCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, string> KnownFriendlyNames = new(StringComparer.OrdinalIgnoreCase)
    {
        ["chrome.exe"] = "Google Chrome",
        ["msedge.exe"] = "Microsoft Edge",
        ["firefox.exe"] = "Mozilla Firefox",
        ["brave.exe"] = "Brave Browser",
        ["opera.exe"] = "Opera",
        ["vivaldi.exe"] = "Vivaldi",
        ["arc.exe"] = "Arc Browser",
        ["zen.exe"] = "Zen Browser",
        ["code.exe"] = "Visual Studio Code",
        ["code - insiders.exe"] = "VS Code Insiders",
        ["cursor.exe"] = "Cursor",
        ["windsurf.exe"] = "Windsurf",
        ["antigravity.exe"] = "Antigravity",
        ["devenv.exe"] = "Visual Studio",
        ["rider64.exe"] = "JetBrains Rider",
        ["idea64.exe"] = "IntelliJ IDEA",
        ["pycharm64.exe"] = "PyCharm",
        ["webstorm64.exe"] = "WebStorm",
        ["goland64.exe"] = "GoLand",
        ["clion64.exe"] = "CLion",
        ["discord.exe"] = "Discord",
        ["spotify.exe"] = "Spotify",
        ["explorer.exe"] = "File Explorer",
        ["windowsterminal.exe"] = "Windows Terminal",
        ["powershell.exe"] = "Windows PowerShell",
        ["pwsh.exe"] = "PowerShell",
        ["cmd.exe"] = "Command Prompt",
        ["slack.exe"] = "Slack",
        ["teams.exe"] = "Microsoft Teams",
        ["ms-teams.exe"] = "Microsoft Teams",
        ["zoom.exe"] = "Zoom",
        ["telegram.exe"] = "Telegram",
        ["whatsapp.exe"] = "WhatsApp",
        ["whatsapp.root.exe"] = "WhatsApp",
        ["notion.exe"] = "Notion",
        ["obsidian.exe"] = "Obsidian",
        ["figma.exe"] = "Figma",
        ["winword.exe"] = "Microsoft Word",
        ["excel.exe"] = "Microsoft Excel",
        ["powerpnt.exe"] = "Microsoft PowerPoint",
        ["onenote.exe"] = "Microsoft OneNote",
        ["outlook.exe"] = "Microsoft Outlook",
        ["olk.exe"] = "Microsoft Outlook",
        ["notepad.exe"] = "Notepad",
        ["notepad++.exe"] = "Notepad++",
        ["sublime_text.exe"] = "Sublime Text",
        ["steam.exe"] = "Steam",
        ["steamwebhelper.exe"] = "Steam",
        ["epicgameslauncher.exe"] = "Epic Games Launcher",
        ["riotclientux.exe"] = "Riot Client",
        ["battle.net.exe"] = "Battle.net",
        ["vlc.exe"] = "VLC Media Player",
        ["mpv.exe"] = "mpv Media Player",
        ["obs64.exe"] = "OBS Studio",
        ["blender.exe"] = "Blender",
        ["unity.exe"] = "Unity Editor",
        ["unrealeditor.exe"] = "Unreal Editor",
        ["godot.exe"] = "Godot Engine",
        ["photoshop.exe"] = "Adobe Photoshop",
        ["illustrator.exe"] = "Adobe Illustrator",
        ["premiere pro.exe"] = "Adobe Premiere Pro",
        ["afterfx.exe"] = "Adobe After Effects",
        ["acrobat.exe"] = "Adobe Acrobat",
        ["mspaint.exe"] = "Paint",
        ["snippingtool.exe"] = "Snipping Tool",
        ["calculatorapp.exe"] = "Calculator",
        ["systemsettings.exe"] = "Windows Settings",
        ["taskmgr.exe"] = "Task Manager",
        ["winstore.app.exe"] = "Microsoft Store",
        ["photos.exe"] = "Microsoft Photos",
        ["microsoft.photos.exe"] = "Microsoft Photos",
        ["phoneexperiencehost.exe"] = "Phone Link",
        ["xboxpcapp.exe"] = "Xbox",
        ["postman.exe"] = "Postman",
        ["docker desktop.exe"] = "Docker Desktop",
        ["githubdesktop.exe"] = "GitHub Desktop",
        ["mmc.exe"] = "Management Console",
        ["regedit.exe"] = "Registry Editor",
        ["screentime.exe"] = "ScreenTime"
    };

    private static readonly HashSet<string> DefaultIgnoredExecutables = new(StringComparer.OrdinalIgnoreCase)
    {
        "lockapp.exe",
        "logonui.exe",
        "searchhost.exe",
        "searchapp.exe",
        "searchui.exe",
        "shellexperiencehost.exe",
        "startmenuexperiencehost.exe",
        "screenclippinghost.exe",
        "textinputhost.exe",
        "dwm.exe",
        "csrss.exe",
        "lsass.exe",
        "winlogon.exe",
        "idle.exe",
        "system.exe",
        "credentialuibroker.exe",
        "useroobebroker.exe",
        "pickerhost.exe"
    };

    private static readonly HashSet<string> IgnoredExplorerShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow",
        "TaskListThumbnailWnd",
        "MultitaskingViewFrame",
        "ForegroundStaging",
        "Windows.UI.Core.CoreWindow",
        "Xaml_WindowedPopupClass",
        "TopLevelWindowForOverflowXamlIsland"
    };

    public static IReadOnlyCollection<string> BuiltInIgnoredExecutables => DefaultIgnoredExecutables;

    public bool IsIgnoredWindow(
        string? executableName,
        string? windowClassName,
        IEnumerable<string>? customExclusions = null,
        string? windowTitle = null)
    {
        if (string.IsNullOrWhiteSpace(executableName))
        {
            return true;
        }

        var normalized = ScreenTimeRepository.NormalizeExecutable(executableName);
        if (DefaultIgnoredExecutables.Contains(normalized))
        {
            return true;
        }

        // Only ignore ApplicationFrameHost if we couldn't resolve either a hosted UWP child PID OR a window title.
        if (string.Equals(normalized, "applicationframehost.exe", StringComparison.OrdinalIgnoreCase) &&
            string.IsNullOrWhiteSpace(windowTitle))
        {
            return true;
        }

        if (customExclusions is not null)
        {
            foreach (var ex in customExclusions)
            {
                if (string.Equals(ScreenTimeRepository.NormalizeExecutable(ex), normalized, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }

        // Ignore desktop wallpaper, taskbar, and system flyouts hosted by explorer.exe,
        // while keeping actual File Explorer windows (CabinetWClass / ExploreWClass).
        if (string.Equals(normalized, "explorer.exe", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(windowClassName) &&
            IgnoredExplorerShellClasses.Contains(windowClassName))
        {
            return true;
        }

        return false;
    }

    /// <summary>
    /// Normalizes a raw foreground snapshot into a canonical executable key and readable display name.
    /// Ensures UWP fallback apps, Electron/WebView hosts, and elevated apps without paths are all recorded cleanly.
    /// </summary>
    public (string CanonicalExecutable, string DisplayName) ResolveApplicationIdentity(
        string executableName,
        string? executablePath,
        string? windowTitle = null)
    {
        var normalized = ScreenTimeRepository.NormalizeExecutable(executableName);

        // If a UWP app couldn't expose its inner child process PID, group it cleanly by its ApplicationFrameHost title
        // (e.g., "Settings", "Calculator", "Microsoft Store") instead of dropping it or lumping all UWP apps together.
        if (string.Equals(normalized, "applicationframehost.exe", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(windowTitle))
        {
            var cleanTitle = ExtractPrimaryTitle(windowTitle);
            var slug = SanitizeSlug(cleanTitle);
            return ($"uwp-{slug}.app", cleanTitle);
        }

        // If a protected/elevated process could not be queried (pid-XXXX.exe), stabilize its identity by window title
        // so repeated launches aggregate into one app entry instead of fragmenting by ephemeral PID.
        if (string.IsNullOrWhiteSpace(executablePath) &&
            !string.IsNullOrWhiteSpace(windowTitle) &&
            normalized.StartsWith("pid-", StringComparison.OrdinalIgnoreCase))
        {
            var cleanTitle = ExtractPrimaryTitle(windowTitle);
            var slug = SanitizeSlug(cleanTitle);
            return ($"protected-{slug}.app", cleanTitle);
        }

        // For generic virtual runtimes (javaw.exe, electron.exe, pythonw.exe) that have no curated brand name,
        // keep the executable grouped but prefer PE metadata when available.
        var display = ResolveDisplayName(normalized, executablePath, windowTitle);
        return (normalized, display);
    }

    public string ResolveDisplayName(string executableName, string? executablePath, string? windowTitle = null)
    {
        var normalized = ScreenTimeRepository.NormalizeExecutable(executableName);
        if (KnownFriendlyNames.TryGetValue(normalized, out var known))
        {
            return known;
        }

        if (!string.IsNullOrWhiteSpace(executablePath))
        {
            var resolvedFromPe = _pathCache.GetOrAdd(executablePath, path =>
            {
                try
                {
                    if (File.Exists(path))
                    {
                        var info = FileVersionInfo.GetVersionInfo(path);
                        var candidate = CleanMetadataName(info.FileDescription)
                                        ?? CleanMetadataName(info.ProductName);
                        if (!string.IsNullOrWhiteSpace(candidate))
                        {
                            return candidate;
                        }
                    }
                }
                catch
                {
                    // Ignore metadata read errors and fall back to formatted filename.
                }

                return string.Empty;
            });

            if (!string.IsNullOrWhiteSpace(resolvedFromPe))
            {
                return resolvedFromPe;
            }
        }

        // If process path was inaccessible (e.g. elevated / protected game process) and exe name is cryptic,
        // use clean window title fallback if available and concise.
        if (string.IsNullOrWhiteSpace(executablePath) &&
            !string.IsNullOrWhiteSpace(windowTitle) &&
            normalized.StartsWith("pid-", StringComparison.OrdinalIgnoreCase))
        {
            return ExtractPrimaryTitle(windowTitle);
        }

        return FormatExecutableFallback(normalized);
    }

    private static string ExtractPrimaryTitle(string title)
    {
        var trimmed = title.Trim();
        // If a title has "Document - App Name", take the rightmost short segment when reasonable; otherwise keep trimmed.
        var parts = trimmed.Split([" - ", " — ", " | "], StringSplitOptions.RemoveEmptyEntries);
        var chosen = parts.Length > 1 && parts[^1].Length is >= 2 and <= 40 ? parts[^1].Trim() : trimmed;
        return chosen.Length > 48 ? chosen[..48].Trim() : chosen;
    }

    private static string SanitizeSlug(string text)
    {
        var slug = NonAlphaNumRegex().Replace(text.ToLowerInvariant(), "-").Trim('-');
        return string.IsNullOrWhiteSpace(slug) ? "app" : slug[..Math.Min(slug.Length, 32)];
    }

    private static string? CleanMetadataName(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        var trimmed = value.Trim();
        if (trimmed.Length < 2 || trimmed.Length > 64)
        {
            return null;
        }

        if (trimmed.Equals("Application", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Host Process", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Windows", StringComparison.OrdinalIgnoreCase) ||
            trimmed.Equals("Electron", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return trimmed;
    }

    private static string FormatExecutableFallback(string normalizedExe)
    {
        var baseName = Path.GetFileNameWithoutExtension(normalizedExe);
        if (string.IsNullOrWhiteSpace(baseName))
        {
            return "Unknown Application";
        }

        var cleaned = baseName.Replace('_', ' ').Replace('-', ' ');
        return CultureInfo.InvariantCulture.TextInfo.ToTitleCase(cleaned);
    }

    [GeneratedRegex("[^a-z0-9]+")]
    private static partial Regex NonAlphaNumRegex();
}
