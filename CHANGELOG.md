# Changelog

All notable changes to **ScreenTime** are documented in this file.

## [1.0.1] - 2026-11-29

### Performance & Memory Optimization
- **On-Demand UI Lifecycle:** Closing the window to the system tray now destroys `MainWindow`, `MainViewModel`, WPF visual trees, and LiveCharts2/SkiaSharp surfaces completely and recreates them instantly when reopened.
- **Ultra-Light Tray Startup:** Launching with `--minimized` skips instantiating `MainWindow`, `MainViewModel`, and SkiaSharp/LiveCharts2 assemblies entirely (~6 MB Working Set / ~15 MB Private Bytes).
- **Lazy Tab Loading:** Replaced simultaneous 5-view rendering in `MainWindow.xaml` with a `ContentControl` so only the currently active tab's visual tree and charts occupy RAM.
- **Aggressive Background Memory Trim:** Added `BackgroundMemoryOptimizer` (clears icon cache & SQLite pools, compacts Gen2/LOH, and trims OS working set via `SetProcessWorkingSetSizeEx` / `EmptyWorkingSet`) and configured Workstation GC with `RetainVMGarbageCollection=false`.

## [1.0.0] - 2026-11-29

### Added
- **Automatic Screen Time Tracking:** Win32 foreground detection (`GetForegroundWindow`, `QueryFullProcessImageName`), event-driven `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`) switch capture, UWP `ApplicationFrameHost.exe` resolution with title fallback, elevated/protected app fallback, and `GetLastInputInfo` idle detection with back-dated idle transitions.
- **Power & Session Tracking:** Lock/unlock (`SessionSwitch`), sleep/hibernation (`PowerModeChanged` + wall-clock sleep-gap detection), shutdown handling (`SessionEnding`), and orphaned session recovery.
- **Local SQLite Storage:** WAL-mode SQLite database (`%LocalAppData%\ScreenTime\screentime.db`) with overlap/duplicate prevention and automatic local midnight boundary splitting.
- **Modern WPF Dashboard:** 5 KPI overview cards, daily goal progress strip, 24-hour Active/Idle distribution chart, Application Breakdown donut chart, 7/14/30-day Daily Trend chart with goal target line, Weekly Comparison chart, and interactive clickable Most-Used Applications ranking.
- **Application History & Reports:** Searchable, sortable app history with custom date ranges, individual app daily charts, side-by-side two-day comparison, Daily/Weekly/Monthly usage reports, computer power/lock session logs, and CSV export.
- **Screen Time Goals & Settings:** Daily screen time target with 7-day compliance, per-application daily limits with Windows tray warning/exceeded notifications, Dark/Light themes with Windows 11 DWM dark title bar, custom process exclusions, and optional Windows startup.
- **Windows Installers & Tests:** Self-contained `win-x64` publisher (`installer/publish.ps1`), Inno Setup 6 script (`installer/ScreenTime.iss`), direct per-user installer/uninstaller scripts, and 19 xUnit tests.
