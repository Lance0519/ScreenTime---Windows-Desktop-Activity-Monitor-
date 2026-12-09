using CommunityToolkit.Mvvm.ComponentModel;

namespace ScreenTime.App.ViewModels;

public sealed class ChangelogHighlightItem
{
    public required string Kind { get; init; } // "NEW", "IMPROVED", "FIXED"
    public required string BadgeColorHex { get; init; }
    public required string Text { get; init; }
}

public sealed class ReleaseNoteVm
{
    public required string Version { get; init; }
    public required string ReleaseDate { get; init; }
    public required string Headline { get; init; }
    public bool IsLatest { get; init; }
    public required IReadOnlyList<ChangelogHighlightItem> Highlights { get; init; }
}

public sealed partial class WhatsNewViewModel : ObservableObject
{
    public string CurrentVersionLabel => "v1.4.1";
    public IReadOnlyList<ReleaseNoteVm> Releases { get; }

    public WhatsNewViewModel()
    {
        Releases =
        [
            new ReleaseNoteVm
            {
                Version = "v1.4.1",
                ReleaseDate = "2026-12-09",
                Headline = "Neutral WCAG AA UI Redesign & Automated Releases",
                IsLatest = true,
                Highlights =
                [
                    Improved("Rebuilt all six themes (Daylight, Charcoal, Paper, Nord, Forest, Espresso) with solid opaque neutral surfaces, a single primary accent, and WCAG AA contrast; warm neutral Daylight is now the default."),
                    Improved("Enforced global tabular-nums alignment across metrics, timers, and tables, with unified 1px-divided KPI strips, neutral dot-pill category badges, and hairline-separated lists."),
                    New("Added 2px keyboard focus rings across all interactive controls, inline loading states during API lookups, actionable Reset Filters empty states, and automated Windows x64 GitHub Releases.")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.4.0",
                ReleaseDate = "2026-12-09",
                Headline = "Smart App Categorization & Online API Lookup",
                Highlights =
                [
                    New("Online category lookup API (Wikidata, App Store & Steam Store) with persistent SQLite caching, offline resilience, and a Settings toggle — zero API keys required."),
                    New("Auto-Detect Categories toolbar button, per-app Detect via API button, and Auto/Api/Manual source badge in Application History."),
                    New("Clickable Time by Category cards on the Dashboard that filter Application History directly, plus Category column in CSV exports."),
                    Improved("Expanded local category resolver with 220+ known Windows apps, install-path detection (Steam, Epic, Riot, JetBrains, Adobe, Office), and PE metadata fallback."),
                    Improved("SQLite v3 schema tracks CategorySource so manual overrides are never overwritten while uncategorized apps auto-upgrade on startup."),
                    Fixed("Application History now updates rows in-place so the 5-second auto-refresh no longer drops selection or closes the Category dropdown while editing, and fixed OBS Studio / FL Studio / Calculator misclassifications.")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.3.0",
                ReleaseDate = "2026-12-08",
                Headline = "Break Reminders, App Categories, What's New & Engine Reliability",
                Highlights =
                [
                    New("Break Reminders in Goals: get gentle tray notifications after continuous active stretches (presets: 20m, 45m, 60m, 90m) with live stretch progress and automatic reset after idle or lock breaks."),
                    New("App Categories: automatic categorization (Development, Productivity, Browsing, Communication, Design, Media & Games, System, Other) with Dashboard category breakdown, App History category filtering, and one-click per-app re-categorization."),
                    New("In-app What's New tab (Ctrl+6) to browse release highlights directly inside ScreenTime."),
                    Improved("Faster SQLite storage: added EndUtc and SessionGroupId indexes, per-connection synchronous=NORMAL, SQL-level daily aggregates for trends/weekly comparisons, and VACUUM on history clear."),
                    Improved("Added bounded rolling diagnostic logging (%LocalAppData%\\ScreenTime\\logs\\screentime.log) and global crash handlers."),
                    Fixed("Waking from sleep on the Windows Lock Screen now stays Locked until unlock; protected/elevated apps group under stable title identities; daily goal alerts persist across restarts; overnight Dashboard auto-rolls to Today; CSV exports neutralize formula injection.")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.2.0",
                ReleaseDate = "2026-11-29",
                Headline = "Dashboard Day Navigation, Centered Donut Readout & Goal Presets",
                Highlights =
                [
                    New("Day navigation bar (◀ / ▶ / Back to Today) and prior-day delta comparison directly on the Dashboard."),
                    New("Centered active-time readout inside the Application Breakdown donut chart, paired with a percentage-share legend and per-theme series palettes."),
                    New("Quick-pick duration preset chips (4h/6h/8h/10h and 30m/1h/2h/3h) and inline Pause/Enable toggles on per-app limits in Goals."),
                    New("Floating toast notifications, smooth page entrance transitions, responsive KPI column reflow, and keyboard shortcuts (Ctrl+1..6, F5/Ctrl+R, Ctrl+P, Ctrl+F, Esc).")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.1.0",
                ReleaseDate = "2026-11-29",
                Headline = "Four New Themes & Chart Polish",
                Highlights =
                [
                    New("Added Nord, Forest, Espresso, and Paper color themes alongside Midnight and Daylight."),
                    New("Theme swatch picker in Settings and header theme switcher dropdown updating WPF controls, LiveCharts2 palettes, and the Windows 11 DWM title bar."),
                    Fixed("Dark mode donut legends/tooltips, SVG icon arcs, Reports timestamp column width, themed DatePicker template, and scrollbar track direction.")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.0.1",
                ReleaseDate = "2026-11-29",
                Headline = "Ultra-Low Tray Memory Footprint",
                Highlights =
                [
                    Improved("Closing to the system tray tears down MainWindow, WPF visual trees, and LiveCharts2 surfaces, recreating them on demand when reopened (~6 to 11 MB working set in tray)."),
                    Improved("Launching with --minimized skips instantiating MainWindow and loading SkiaSharp/LiveCharts2 assemblies."),
                    Improved("Replaced simultaneous 5-view layout with a lazy ContentControl and added BackgroundMemoryOptimizer.")
                ]
            },
            new ReleaseNoteVm
            {
                Version = "v1.0.0",
                ReleaseDate = "2026-11-29",
                Headline = "Initial Release",
                Highlights =
                [
                    New("Offline Win32/UWP foreground window and idle tracking with lock, sleep, hibernation, and orphaned session recovery."),
                    New("WAL-mode local SQLite storage with midnight interval splitting and overlap protection."),
                    New("Dashboard, Application History with two-day comparison, Usage Reports with CSV export, Daily/App Goals, and Windows installer scripts.")
                ]
            }
        ];
    }

    private static ChangelogHighlightItem New(string text) => new()
    {
        Kind = "NEW",
        BadgeColorHex = "#15803D",
        Text = text
    };

    private static ChangelogHighlightItem Improved(string text) => new()
    {
        Kind = "IMPROVED",
        BadgeColorHex = "#1D4ED8",
        Text = text
    };

    private static ChangelogHighlightItem Fixed(string text) => new()
    {
        Kind = "FIXED",
        BadgeColorHex = "#B45309",
        Text = text
    };
}
