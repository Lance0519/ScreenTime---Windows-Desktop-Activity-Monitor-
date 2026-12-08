# ScreenTime

[![Build & Test](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml/badge.svg)](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D4?logo=windows)
![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?logo=dotnet)
![Storage](https://img.shields.io/badge/Storage-SQLite%20(Local)-003B57?logo=sqlite)
![License](https://img.shields.io/badge/License-MIT-10B981)

ScreenTime is a local Windows 10 and Windows 11 (64-bit) desktop app for tracking computer screen time. It is written in C# with .NET 10, WPF, SQLite, and LiveCharts2.

Everything runs offline on your machine with no account, cloud sync, or telemetry. Idle detection uses the Windows `GetLastInputInfo` API and never logs keystrokes, mouse coordinates, or window contents.

## Screenshots

![ScreenTime dashboard in Midnight dark theme](docs/screenshots/dashboard-dark.png)

<details>
<summary>More views and themes (Daylight, Nord, Forest, Espresso, Paper, History, Reports, Goals, Settings)</summary>

### Daylight light theme
![ScreenTime dashboard in Daylight light theme](docs/screenshots/dashboard-light.png)

### Nord theme
![ScreenTime dashboard in Nord theme](docs/screenshots/theme-nord.png)

### Forest theme
![ScreenTime dashboard in Forest theme](docs/screenshots/theme-forest.png)

### Paper theme
![ScreenTime dashboard in Paper theme](docs/screenshots/theme-paper.png)

### Application history
![ScreenTime application history](docs/screenshots/app-history.png)

### Usage reports and power sessions
![ScreenTime usage reports](docs/screenshots/reports.png)

### Daily goals and app limits
![ScreenTime goals](docs/screenshots/goals.png)

### Settings and theme picker
![ScreenTime settings and themes](docs/screenshots/settings.png)

</details>

## What it tracks

| Area | Details |
|---|---|
| Activity and idle time | Uses `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`) with 1-second idle polling. Transitions to idle after a configurable threshold (5 minutes by default) and trims the inactive period out of active time. Handles screen lock, unlock, sleep, hibernation, shutdown, and clock jumps after unannounced sleep. |
| Applications | Tracks Win32/x64 desktop apps, UWP and MSIX apps hosted under `ApplicationFrameHost.exe` (via child `CoreWindow` lookup or window-title fallback), and elevated processes. Ignores the lock screen, taskbar, desktop wallpaper, and system shell hosts while keeping File Explorer windows. |
| Local storage | Writes to a WAL-mode SQLite database at `%LocalAppData%\ScreenTime\screentime.db`. Splits intervals across local midnight, prevents overlapping records, and closes orphaned sessions after an unexpected shutdown. |
| Dashboard | Shows five daily summary cards (total time, active time, idle time, top app, apps used), daily target progress, 24-hour active/idle columns, app usage donut chart, 7/14/30-day trend with goal line, weekly comparison, and a clickable app ranking. |
| Application history | Search, sort by duration, name, or session count, filter by date preset or custom range, inspect an app's daily chart and recent sessions, set a limit or exclude an app, and compare two days side by side. |
| Reports and CSV export | Daily, weekly, and monthly views, computer startup/shutdown/lock/sleep session logs, and CSV export for both app summaries and raw activity records. |
| Goals and notifications | Daily screen time target with 7-day compliance plus per-app daily limits. Sends Windows tray notifications at 80% and 100%. |
| Themes and tray footprint | Six color themes (Midnight, Daylight, Nord, Forest, Espresso, Paper) that update charts and the Windows title bar. Closing the window tears down the WPF visual tree and LiveCharts surfaces so background tray usage stays around 6 to 11 MB working set. |

## Architecture

```mermaid
flowchart LR
    Win32["Win32 APIs and SystemEvents\n(Foreground Hook, GetLastInputInfo, Power/Lock)"]
    Engine["ActivityTrackingEngine\n(State Machine and Caching)"]
    Repo["ScreenTimeRepository\n(SQLite WAL, Midnight Split, Overlap Guard)"]
    Services["Analytics, Goals, Startup, CSV Export"]
    UI["WPF Desktop App\n(MVVM, LiveCharts2, System Tray)"]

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
│   └── screenshots/                  # App views and color theme snapshots
├── src/
│   ├── ScreenTime.Core/              # SQLite layer, Win32 tracker, analytics, goals, export
│   └── ScreenTime.App/               # WPF views, 6 themes, LiveCharts2 charts, system tray
├── tests/
│   └── ScreenTime.Core.Tests/        # 34 xUnit tests for tracking, storage, and analytics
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

This compiles `dist\installer\ScreenTime-Setup-1.3.0-win-x64.exe`.

## License

Licensed under the [MIT License](LICENSE).
