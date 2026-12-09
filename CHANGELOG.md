# Changelog

All notable changes to ScreenTime are listed here.

## [1.4.1] - 2026-12-09

### Changed
- Rebuilt all six themes (`Daylight`, `Charcoal`, `Paper`, `Nord`, `Forest`, `Espresso`) around solid opaque neutral surfaces, a single intentional primary accent, and verified WCAG AA contrast (`>= 4.5:1` text, `>= 3:1` control borders), making warm neutral `Daylight` the default theme.
- Applied global `tabular-nums` alignment across KPI metrics, stopwatches, percentages, timestamps, and tables; replaced nested row cards and rainbow KPI icon boxes with unified `1px`-divided strips and hairline tables.
- Added visible `2px` keyboard focus rings across all interactive controls, inline indeterminate loading bars during API category lookups, actionable empty states (`Reset Filters`, period empty states), and automated GitHub Release builds (`.github/workflows/release.yml`).
- Updated all 10 README UI snapshots and added live-measured Windows Task Manager performance benchmarks (`1.8 MB` startup in tray, `8.5 MB` closed to tray, `0.00%` idle CPU).

## [1.4.0] - 2026-12-09

### Added
- Online application category API lookup (`ApplicationCategoryApiService`) using free public APIs (Wikidata, Apple App Store, and Steam Store) with persistent SQLite caching (`CategoryLookupCache`), strict app-name matching, and offline/timeout fallback.
- **Auto-Detect Categories** toolbar button and per-app **Detect via API** button with source badge (`Auto`, `Api`, `Manual`) in Application History.
- Clickable **Time by Category** cards on the Dashboard that jump directly to Application History filtered by that category.
- Online category lookup toggle and **Auto-Detect Uncategorized Apps** action in Settings (only app names are queried; usage times, paths, and window titles never leave your PC).
- `Category` column in exported summary and raw activity CSV files.

### Changed
- Expanded local `ApplicationCategoryResolver` to 220+ Windows executables, install-path rules (Steam, Epic, Riot, JetBrains, Adobe, Office, System32), Unreal/DX shipping suffix rules, and PE version metadata inspection.
- Migrated SQLite schema to v3 with `CategorySource` (`Auto` / `Api` / `Manual`) so manual category overrides are preserved while uncategorized `Other` apps upgrade automatically on startup and as paths/names resolve.

### Fixed
- In-place `ObservableCollection` syncing in Application History prevents the 5-second auto-refresh from dropping row selection or closing the Category dropdown mid-edit.
- Fixed `"Studio"` and `"Calculator"` heuristic conflicts (OBS Studio, FL Studio, Clip Studio Paint, and DaVinci Resolve Studio are no longer misclassified as `Development`).
- Clicking an app on the Dashboard now clears any active Category filter in Application History, and widened the Category badge column to prevent label clipping.

## [1.3.0] - 2026-12-08

### Added
- Break Reminders in Goals with configurable interval presets (`20m`, `45m`, `60m`, `90m`), custom reminder message, live continuous active stretch progress, manual reset, and automatic reset after idle or lock breaks.
- App Categories (`Development`, `Productivity`, `Browsing`, `Communication`, `Design`, `Media & Games`, `System`, `Other`) with automatic categorization, Dashboard Time by Category breakdown, App History category filtering, and one-click per-app re-categorization.
- In-app **What's New** tab (`Ctrl+6`) displaying structured release history and update highlights.
- Bounded rolling diagnostic logging (`%LocalAppData%\ScreenTime\logs\screentime.log`) and global unhandled exception capture.

### Changed
- Added SQLite `EndUtc` and `SessionGroupId` indexes, per-connection `PRAGMA synchronous = NORMAL`, private WAL cache mode, SQL-level daily duration aggregates, schema `user_version` migration, and `VACUUM` on history clear.

### Fixed
- Resuming from sleep while on the Windows Lock Screen now stays in `Locked` state until unlock.
- Elevated/protected fallback apps group under stable title-derived identities (`protected-<app>.app`) instead of fragmenting by PID.
- Daily goal notification state now persists across restarts; Dashboard overnight rollover works after sleep/wake; CSV export neutralizes formula injection; Settings preserves polling/gap preferences and syncs Windows startup state from the registry.

## [1.2.0] - 2026-11-29

### Added
- Day navigation bar (`◀` / `▶` / `Back to Today`) and prior-day delta comparison directly on the Dashboard.
- Centered active-time readout inside the Application Breakdown donut chart, paired with a percentage-share legend and per-theme series palettes.
- Quick-pick duration preset chips (`4h`, `6h`, `8h`, `10h` and `30m`, `1h`, `2h`, `3h`) and inline Pause/Enable toggles on per-app limits in Goals.
- Floating toast notifications, smooth page entrance transitions, responsive KPI column reflow, and keyboard shortcuts (`Ctrl+1..5`, `F5`/`Ctrl+R`, `Ctrl+P`, `Ctrl+F`, `Esc`).

## [1.1.0] - 2026-11-29

### Added
- Four additional color themes alongside Midnight (dark) and Daylight (light): Nord, Forest, Espresso, and Paper.
- Theme swatch picker in Settings and a header theme switcher dropdown that updates WPF controls, LiveCharts2 palettes, and the Windows 11 DWM title bar.

### Fixed
- Dark mode donut chart legends and chart tooltips now use theme-matched text and background paints.
- Replaced malformed 90-degree SVG arc paths on the clock, target, and settings icons with 180-degree half-circle arcs.
- Widened the start timestamp column in Reports so seconds are no longer truncated, and wrapped Recent Sessions in a ScrollViewer.
- Added a themed DatePicker control template and fixed horizontal scrollbar track direction.

## [1.0.1] - 2026-11-29

### Changed
- Closing the window to the system tray now destroys `MainWindow`, `MainViewModel`, WPF visual trees, and LiveCharts2 surfaces, recreating them on demand when reopened.
- Starting with `--minimized` skips creating `MainWindow` and loading SkiaSharp/LiveCharts2 assemblies (~6 MB working set, ~15 MB private bytes).
- Replaced simultaneous 5-view layout in `MainWindow.xaml` with a `ContentControl` so only the active tab lives in memory.
- Added `BackgroundMemoryOptimizer` to clear the icon cache and SQLite pools, compact Gen2/LOH heaps, and trim the process working set (`SetProcessWorkingSetSizeEx` and `EmptyWorkingSet`), with Workstation GC and `RetainVMGarbageCollection=false`.

## [1.0.0] - 2026-11-29

### Added
- Foreground window and idle tracking using `GetForegroundWindow`, `QueryFullProcessImageName`, `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`), UWP `ApplicationFrameHost.exe` resolution, elevated process fallback, and `GetLastInputInfo` with back-dated idle transitions.
- Power and session tracking for lock, unlock, sleep, hibernation, shutdown, and orphaned session recovery.
- WAL-mode SQLite storage in `%LocalAppData%\ScreenTime\screentime.db` with overlap prevention and midnight interval splitting.
- WPF dashboard with five KPI cards, daily target bar, 24-hour distribution chart, app breakdown donut, 7/14/30-day trend, weekly comparison, and clickable top apps list.
- Application history with search, sort, date filters, per-app daily charts, and two-day comparison.
- Daily, weekly, and monthly reports with system power/lock session logs and CSV export.
- Daily screen time target, per-app daily limits with 80% and 100% tray notifications, custom process exclusions, and optional Windows startup.
- Self-contained `win-x64` publish script, Inno Setup 6 script, per-user Windows installer/uninstaller scripts, and 19 xUnit tests.
