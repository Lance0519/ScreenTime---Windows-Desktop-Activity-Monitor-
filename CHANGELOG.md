# Changelog

All notable changes to ScreenTime are listed here.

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
