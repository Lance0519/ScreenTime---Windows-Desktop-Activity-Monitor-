using ScreenTime.Core.Data;

namespace ScreenTime.Core.Tracking;

public static class AppCategories
{
    public const string Development = "Development";
    public const string Productivity = "Productivity";
    public const string Browsing = "Browsing";
    public const string Communication = "Communication";
    public const string Design = "Design";
    public const string MediaAndGames = "Media & Games";
    public const string System = "System";
    public const string Other = "Other";

    public static IReadOnlyList<string> All { get; } =
    [
        Development,
        Productivity,
        Browsing,
        Communication,
        Design,
        MediaAndGames,
        System,
        Other
    ];

    private static readonly Dictionary<string, string> ColorMap = new(StringComparer.OrdinalIgnoreCase)
    {
        [Development] = "#6366F1",
        [Productivity] = "#10B981",
        [Browsing] = "#38BDF8",
        [Communication] = "#8B5CF6",
        [Design] = "#EC4899",
        [MediaAndGames] = "#F59E0B",
        [System] = "#64748B",
        [Other] = "#94A3B8"
    };

    public static string Normalize(string? category)
    {
        if (string.IsNullOrWhiteSpace(category))
        {
            return Other;
        }

        var match = All.FirstOrDefault(c => string.Equals(c, category.Trim(), StringComparison.OrdinalIgnoreCase));
        return match ?? Other;
    }

    public static string GetColorHex(string? category) =>
        ColorMap.TryGetValue(Normalize(category), out var hex) ? hex : "#94A3B8";
}

public static class ApplicationCategoryResolver
{
    private static readonly Dictionary<string, string> KnownExecutableCategories = new(StringComparer.OrdinalIgnoreCase)
    {
        // Development
        ["code.exe"] = AppCategories.Development,
        ["code - insiders.exe"] = AppCategories.Development,
        ["cursor.exe"] = AppCategories.Development,
        ["windsurf.exe"] = AppCategories.Development,
        ["antigravity.exe"] = AppCategories.Development,
        ["devenv.exe"] = AppCategories.Development,
        ["rider64.exe"] = AppCategories.Development,
        ["idea64.exe"] = AppCategories.Development,
        ["pycharm64.exe"] = AppCategories.Development,
        ["webstorm64.exe"] = AppCategories.Development,
        ["goland64.exe"] = AppCategories.Development,
        ["clion64.exe"] = AppCategories.Development,
        ["windowsterminal.exe"] = AppCategories.Development,
        ["powershell.exe"] = AppCategories.Development,
        ["pwsh.exe"] = AppCategories.Development,
        ["cmd.exe"] = AppCategories.Development,
        ["postman.exe"] = AppCategories.Development,
        ["docker desktop.exe"] = AppCategories.Development,
        ["githubdesktop.exe"] = AppCategories.Development,
        ["sublime_text.exe"] = AppCategories.Development,
        ["notepad++.exe"] = AppCategories.Development,
        ["unity.exe"] = AppCategories.Development,
        ["unrealeditor.exe"] = AppCategories.Development,
        ["godot.exe"] = AppCategories.Development,

        // Browsing
        ["chrome.exe"] = AppCategories.Browsing,
        ["msedge.exe"] = AppCategories.Browsing,
        ["firefox.exe"] = AppCategories.Browsing,
        ["brave.exe"] = AppCategories.Browsing,
        ["opera.exe"] = AppCategories.Browsing,
        ["vivaldi.exe"] = AppCategories.Browsing,
        ["arc.exe"] = AppCategories.Browsing,
        ["zen.exe"] = AppCategories.Browsing,

        // Communication
        ["discord.exe"] = AppCategories.Communication,
        ["slack.exe"] = AppCategories.Communication,
        ["teams.exe"] = AppCategories.Communication,
        ["ms-teams.exe"] = AppCategories.Communication,
        ["zoom.exe"] = AppCategories.Communication,
        ["telegram.exe"] = AppCategories.Communication,
        ["whatsapp.exe"] = AppCategories.Communication,
        ["whatsapp.root.exe"] = AppCategories.Communication,
        ["outlook.exe"] = AppCategories.Communication,
        ["olk.exe"] = AppCategories.Communication,
        ["phoneexperiencehost.exe"] = AppCategories.Communication,

        // Productivity
        ["winword.exe"] = AppCategories.Productivity,
        ["excel.exe"] = AppCategories.Productivity,
        ["powerpnt.exe"] = AppCategories.Productivity,
        ["onenote.exe"] = AppCategories.Productivity,
        ["notion.exe"] = AppCategories.Productivity,
        ["obsidian.exe"] = AppCategories.Productivity,
        ["notepad.exe"] = AppCategories.Productivity,
        ["acrobat.exe"] = AppCategories.Productivity,
        ["calculatorapp.exe"] = AppCategories.Productivity,

        // Design & Creative
        ["figma.exe"] = AppCategories.Design,
        ["blender.exe"] = AppCategories.Design,
        ["photoshop.exe"] = AppCategories.Design,
        ["illustrator.exe"] = AppCategories.Design,
        ["premiere pro.exe"] = AppCategories.Design,
        ["afterfx.exe"] = AppCategories.Design,
        ["mspaint.exe"] = AppCategories.Design,
        ["photos.exe"] = AppCategories.Design,
        ["microsoft.photos.exe"] = AppCategories.Design,

        // Media & Games
        ["spotify.exe"] = AppCategories.MediaAndGames,
        ["vlc.exe"] = AppCategories.MediaAndGames,
        ["mpv.exe"] = AppCategories.MediaAndGames,
        ["obs64.exe"] = AppCategories.MediaAndGames,
        ["steam.exe"] = AppCategories.MediaAndGames,
        ["steamwebhelper.exe"] = AppCategories.MediaAndGames,
        ["epicgameslauncher.exe"] = AppCategories.MediaAndGames,
        ["riotclientux.exe"] = AppCategories.MediaAndGames,
        ["battle.net.exe"] = AppCategories.MediaAndGames,
        ["xboxpcapp.exe"] = AppCategories.MediaAndGames,

        // System & Utilities
        ["explorer.exe"] = AppCategories.System,
        ["systemsettings.exe"] = AppCategories.System,
        ["taskmgr.exe"] = AppCategories.System,
        ["snippingtool.exe"] = AppCategories.System,
        ["winstore.app.exe"] = AppCategories.System,
        ["mmc.exe"] = AppCategories.System,
        ["regedit.exe"] = AppCategories.System,
        ["screentime.exe"] = AppCategories.System
    };

    public static string InferCategory(string? executableName, string? displayName = null)
    {
        if (!string.IsNullOrWhiteSpace(executableName))
        {
            var norm = ScreenTimeRepository.NormalizeExecutable(executableName);
            if (KnownExecutableCategories.TryGetValue(norm, out var category))
            {
                return category;
            }
        }

        if (!string.IsNullOrWhiteSpace(displayName))
        {
            var d = displayName.Trim();
            if (d.Contains("Studio", StringComparison.OrdinalIgnoreCase) ||
                d.Contains("Terminal", StringComparison.OrdinalIgnoreCase) ||
                d.Contains("Git", StringComparison.OrdinalIgnoreCase))
            {
                return AppCategories.Development;
            }
            if (d.Contains("Browser", StringComparison.OrdinalIgnoreCase))
            {
                return AppCategories.Browsing;
            }
            if (d.Contains("Settings", StringComparison.OrdinalIgnoreCase) ||
                d.Contains("Calculator", StringComparison.OrdinalIgnoreCase))
            {
                return AppCategories.System;
            }
        }

        return AppCategories.Other;
    }
}
