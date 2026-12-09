# ScreenTime

[![Build & Test](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml/badge.svg)](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D4?logo=windows)
![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?logo=dotnet)
![Storage](https://img.shields.io/badge/Storage-SQLite%20(Local)-003B57?logo=sqlite)
![License](https://img.shields.io/badge/License-MIT-15803D)

ScreenTime is a lightweight Windows 10 and Windows 11 (64-bit) desktop application for tracking computer screen time. It is written in C# with .NET 10, WPF, SQLite, and LiveCharts2.

All activity history stays on your machine in a local SQLite database with no account, cloud sync, or telemetry. Idle detection uses the Windows `GetLastInputInfo` API and never logs keystrokes, mouse coordinates, or window contents. Optional online category lookup queries only application names against public catalogs (Wikidata, App Store, and Steam) and caches results locally.

## Screenshots

![ScreenTime dashboard in Daylight theme](docs/screenshots/dashboard-light.png)

<details>
<summary>More views and themes (Charcoal, Paper, Nord, Forest, App History, Reports, Goals, Settings, Release Notes)</summary>

### Charcoal dark theme
![ScreenTime dashboard in Charcoal dark theme](docs/screenshots/dashboard-dark.png)

### Paper theme
![ScreenTime dashboard in Paper theme](docs/screenshots/theme-paper.png)

### Nord theme
![ScreenTime dashboard in Nord theme](docs/screenshots/theme-nord.png)

### Forest theme
![ScreenTime dashboard in Forest theme](docs/screenshots/theme-forest.png)

### Application history and categories
![ScreenTime application history](docs/screenshots/app-history.png)

### Usage reports and power sessions
![ScreenTime usage reports](docs/screenshots/reports.png)

### Daily goals, break reminders, and app limits
![ScreenTime goals](docs/screenshots/goals.png)

### Settings and theme picker
![ScreenTime settings and themes](docs/screenshots/settings.png)

### Release notes
![ScreenTime release notes](docs/screenshots/release-notes.png)

</details>

## Performance & Task Manager Footprint

ScreenTime is engineered to run continuously in the background without noticeable memory or CPU overhead. Measured on Windows 11 x64 (`Release`, self-contained ReadyToRun `win-x64` build) using the exact Windows Task Manager **Memory** counter (`\Process(ScreenTime)\Working Set - Private`):

| Mode | Task Manager Memory (`Private WS`) | Total Working Set | Private Bytes | CPU (3s avg) | Threads | Handles |
|---|---:|---:|---:|---:|---:|---:|
| **Startup in System Tray (`--minimized`)** | **1.8 MB** | 7.1 MB | 15.2 MB | **0.03%** | 20 | 403 |
| **Closed to System Tray (reclaimed)** | **8.5 MB** | 10.2 MB | 82.3 MB | **0.00%** | 44 | 959 |
| **Dashboard Open (WPF + LiveCharts2)** | **70.6 MB** | 181.5 MB | 99.1 MB | 2.75% *(initial render)* | 43 | 943 |

### How it stays lightweight
- **Zero UI loaded at Windows startup:** Launching with `--minimized` runs only the Win32 foreground hook, idle tracker, SQLite engine, and tray icon — never instantiating `MainWindow` or loading SkiaSharp/LiveCharts2 assemblies (`1.8 MB` in Task Manager).
- **On-demand window teardown (-88% RAM when closed to tray):** Closing the window destroys `MainWindow`, `MainViewModel`, WPF visual trees, and chart surfaces. `BackgroundMemoryOptimizer` then clears icon/SQLite pools, compacts the Gen2/LOH heap, and trims the process working set (`EmptyWorkingSet` / `SetProcessWorkingSetSizeEx`), dropping memory from `70.6 MB` to `8.5 MB` and `0.00%` CPU.
- **Event-driven tracking:** Uses `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`) with coalesced SQLite checkpoints and WAL mode (`PRAGMA synchronous = NORMAL`), avoiding heavy polling loops.
- **Workstation GC without VM retention:** Configured with `<ServerGarbageCollection>false</ServerGarbageCollection>` and `<RetainVMGarbageCollection>false</RetainVMGarbageCollection>` so freed memory returns promptly to Windows.

You can verify these numbers locally on the published binary:

```powershell
# Start in background tray mode and inspect Task Manager's Private Working Set counter
Start-Process .\dist\publish\win-x64\ScreenTime.exe -ArgumentList "--minimized"
Start-Sleep -Seconds 4
Get-Counter "\Process(ScreenTime)\Working Set - Private"
```

## What it tracks

| Area | Details |
|---|---|
| Activity and idle time | Uses `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`) with 1-second idle polling. Transitions to idle after a configurable threshold (5 minutes by default) and trims the inactive period out of active time. Handles screen lock, unlock, sleep, hibernation, shutdown, and clock jumps after unannounced sleep. |
| Applications | Tracks Win32/x64 desktop apps, UWP and MSIX apps hosted under `ApplicationFrameHost.exe` (via child `CoreWindow` lookup or window-title fallback), and elevated processes grouped by stable title identities. Ignores lock screen, taskbar, wallpaper, and shell hosts while keeping File Explorer windows. |
| App categories & API lookup | Classifies apps into 8 categories (`Development`, `Productivity`, `Browsing`, `Communication`, `Design`, `Media & Games`, `System`, `Other`) using 220+ local executable rules, install-path hints, and PE version metadata, backed by optional free online lookup (Wikidata, Apple App Store, and Steam Store APIs) with persistent SQLite caching and manual override preservation. |
| Local storage | Writes to a WAL-mode SQLite database at `%LocalAppData%\ScreenTime\screentime.db`. Splits intervals across local midnight, prevents overlapping records, and closes orphaned sessions after unexpected shutdowns. |
| Dashboard | Unified KPI summary strip (total, active, idle, top app, apps used), daily target progress, 24-hour active/idle distribution, app usage donut, 7/14/30-day trend with goal line, weekly comparison, clickable category breakdown, and hairline-separated app ranking. |
| Application history | Search, filter by category or date range, sort by usage/name/sessions, inspect daily charts and recent sessions, assign or auto-detect categories via API, set limits or exclusions, and compare two days side by side. |
| Reports and CSV export | Daily, weekly, and monthly views, computer startup/shutdown/lock/sleep session logs, and formula-safe CSV exports (including categories) for both app summaries and raw activity records. |
| Goals & break reminders | Daily screen time target with 7-day compliance, per-app daily limits with 80% and 100% tray notifications, and configurable continuous-stretch break reminders with automatic reset on idle/lock breaks. |
| Themes & accessibility | Six neutral WCAG AA themes (`Daylight`, `Charcoal`, `Paper`, `Nord`, `Forest`, `Espresso`) with solid opaque surfaces, tabular numerals, keyboard focus rings, and Windows 11 title bar syncing. |

## Architecture

```mermaid
flowchart LR
    Win32["Win32 APIs and SystemEvents\n(Foreground Hook, GetLastInputInfo, Power/Lock)"]
    Engine["ActivityTrackingEngine\n(State Machine and Caching)"]
    Repo["ScreenTimeRepository\n(SQLite WAL, Midnight Split, Overlap Guard)"]
    Services["Analytics, Goals, Category API Cache, Startup, CSV Export"]
    UI["WPF Desktop App\n(MVVM, LiveCharts2, System Tray, Memory Trimmer)"]

    Win32 --> Engine
    Engine --> Repo
    Repo --> Services
    Services --> UI
    Engine -. "Live status and flush" .-> UI
```

## Project layout

```text
ScreenTime/
├── .github/
│   ├── workflows/ci.yml              # GitHub Actions build, test, and win-x64 publish
│   └── ISSUE_TEMPLATE/               # Bug report and feature request templates
├── docs/
│   └── screenshots/                  # Updated UI views and theme snapshots
├── src/
│   ├── ScreenTime.Core/              # SQLite layer, Win32 tracker, category API, analytics, goals, export
│   └── ScreenTime.App/               # WPF views, 6 themes, LiveCharts2 charts, system tray, memory optimizer
├── tests/
│   └── ScreenTime.Core.Tests/        # 54 xUnit tests for tracking, storage, categories, and analytics
├── installer/
│   ├── publish.ps1                   # Self-contained ReadyToRun win-x64 publish script
│   ├── ScreenTime.iss                # Inno Setup 6 installer script
│   ├── Install-ScreenTime.ps1        # Per-user Windows installer (shortcuts and Installed Apps)
│   └── Uninstall-ScreenTime.ps1      # Uninstaller
├── ScreenTime.slnx
├── CHANGELOG.md
├── CONTRIBUTING.md
└── LICENSE
```

## Build and run

Requirements: Windows 10 or Windows 11 (64-bit) and the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```powershell
# Build the solution
dotnet build ScreenTime.slnx -c Release

# Run the xUnit test suite
dotnet test ScreenTime.slnx -c Release

# Start the app
dotnet run --project src/ScreenTime.App/ScreenTime.App.csproj
```

## Install on Windows

### Direct per-user install (no admin prompt)

```powershell
powershell -ExecutionPolicy Bypass -File .\installer\Install-ScreenTime.ps1 -StartWithWindows -LaunchAfterInstall
```

This publishes a self-contained 64-bit build to `%LocalAppData%\Programs\ScreenTime`, creates Start Menu and Desktop shortcuts, and registers ScreenTime in Windows Installed Apps so you can remove it with `Uninstall-ScreenTime.ps1`.

### Inno Setup 6 installer (.exe)

```powershell
powershell -ExecutionPolicy Bypass -File .\installer\publish.ps1 -BuildInnoInstaller
```

This compiles `dist\installer\ScreenTime-Setup-1.4.1-win-x64.exe`.

## License

Licensed under the [MIT License](LICENSE).
