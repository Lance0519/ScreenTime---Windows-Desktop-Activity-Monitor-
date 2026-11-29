# ScreenTime – Windows Desktop Activity Monitor

[![Build & Test](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml/badge.svg)](https://github.com/Lance0519/ScreenTime---Windows-Desktop-Activity-Monitor-/actions/workflows/ci.yml)
![Platform](https://img.shields.io/badge/Platform-Windows%2010%20%7C%2011%20(x64)-0078D4?logo=windows)
![.NET](https://img.shields.io/badge/.NET-10.0%20WPF-512BD4?logo=dotnet)
![Storage](https://img.shields.io/badge/Storage-SQLite%20(100%25%20Local)-003B57?logo=sqlite)
![License](https://img.shields.io/badge/License-MIT-10B981)

A native, **100% offline** desktop activity monitor and digital wellness dashboard for **Windows 10 and Windows 11 (64-bit)** built with **C#**, **.NET 10**, **WPF**, **SQLite**, and **LiveCharts2**.

> **Privacy First:** ScreenTime is a personal productivity and digital wellness tool — not surveillance software. It works completely offline with zero accounts, telemetry, or cloud servers. Idle detection strictly uses Windows `GetLastInputInfo` without ever recording keystrokes, mouse coordinates, or window contents.

---

## Screenshots

### Dashboard (Dark & Light Themes)

![ScreenTime Dashboard - Dark Theme](docs/screenshots/dashboard-dark.png)

<details>
<summary>View Light Theme, App History, Reports, Goals &amp; Settings</summary>

#### Dashboard — Light Theme
![ScreenTime Dashboard - Light Theme](docs/screenshots/dashboard-light.png)

#### Application History & Daily Comparison
![ScreenTime Application History](docs/screenshots/app-history.png)

#### Usage Reports & System Power/Lock Sessions
![ScreenTime Usage Reports](docs/screenshots/reports.png)

#### Screen Time Goals & Per-Application Limits
![ScreenTime Goals](docs/screenshots/goals.png)

#### Settings & Local Storage
![ScreenTime Settings](docs/screenshots/settings.png)

</details>

---

## Core Capabilities

| Area | Highlights |
|---|---|
| **Automatic Tracking** | Event-driven `SetWinEventHook` (`EVENT_SYSTEM_FOREGROUND`) + lightweight 1s idle polling, back-dated idle transitions (default 5 min), lock/unlock, sleep/hibernation, shutdown handling, and unannounced sleep-gap protection. |
| **Complete App Capture** | Tracks standard Win32/64 desktop apps, UWP/MSIX packaged apps (`ApplicationFrameHost.exe` child `CoreWindow` resolution + title fallback), and elevated/protected apps while filtering desktop wallpaper, taskbar, and lock screen shells. |
| **Local SQLite Engine** | WAL-mode SQLite database in `%LocalAppData%\ScreenTime\screentime.db` with overlap/duplicate prevention, local midnight-boundary interval splitting, and orphaned session recovery. |
| **Live Dashboard** | 5 KPI overview cards, daily target progress strip, 24-hour Active/Idle distribution chart, Application Usage donut chart, 7/14/30-day Daily Trend with target line, Weekly Comparison chart, and clickable Most-Used Apps ranking. |
| **App History** | Search, sort (duration/name/sessions), date presets & custom range, per-app daily usage charts, recent session timeline, quick **Set Limit** / **Exclude** actions, and side-by-side two-day comparison. |
| **Reports & Export** | Daily, Weekly, and Monthly usage reports, computer startup/shutdown/lock/sleep session history, and one-click CSV exports (summary & raw activity log). |
| **Goals & Alerts** | Daily screen time target with 7-day compliance tracking + per-application daily usage limits with Windows tray alerts at 80% warning and 100% limit reached. |
| **Modern UX & Efficiency** | Dark/Light themes with native Windows 11 DWM titlebar styling, zero-overhead tray idling when minimized, flicker-free in-place chart updates, single-instance guard, and optional Windows startup. |

---

## Architecture

```mermaid
flowchart LR
    Win32["Win32 APIs & SystemEvents\n(Foreground Hook, GetLastInputInfo, Power/Lock)"]
    Engine["ActivityTrackingEngine\n(State Machine + App/PID Caching)"]
    Repo["ScreenTimeRepository\n(SQLite WAL + Midnight Split + Overlap Guard)"]
    Services["Analytics, Goals, Startup & CSV Export"]
    UI["WPF Desktop App\n(MVVM + LiveCharts2 + System Tray)"]

    Win32 --> Engine
    Engine --> Repo
    Repo --> Services
    Services --> UI
    Engine -. "Live Status & Flush" .-> UI
```

---

## Solution Structure

```text
ScreenTime/
├── .github/
│   ├── workflows/ci.yml              # GitHub Actions CI: build, test & publish win-x64 artifact
│   └── ISSUE_TEMPLATE/               # Bug report & feature request templates
├── docs/
│   └── screenshots/                  # Dark/Light Dashboard, App History, Reports, Goals & Settings
├── src/
│   ├── ScreenTime.Core/              # SQLite database, Win32 tracking engine, analytics, goals & export
│   └── ScreenTime.App/               # WPF UI, Dark/Light themes, LiveCharts2 dashboards & system tray
├── tests/
│   └── ScreenTime.Core.Tests/        # 19 xUnit tests covering tracking, UWP/idle/sleep, DB & analytics
├── installer/
│   ├── publish.ps1                   # Self-contained ReadyToRun win-x64 release publisher
│   ├── ScreenTime.iss                # Inno Setup 6 Windows installer wizard script
│   ├── Install-ScreenTime.ps1        # Direct per-user Windows installer (shortcuts + Installed Apps)
│   └── Uninstall-ScreenTime.ps1      # Clean uninstaller
├── ScreenTime.slnx
├── CHANGELOG.md
├── CONTRIBUTING.md
└── LICENSE
```

---

## Build, Run & Test

### Prerequisites
- Windows 10 or Windows 11 (64-bit)
- [.NET 10 SDK](https://dotnet.microsoft.com/download)

### Commands
```powershell
# Build the entire solution
dotnet build ScreenTime.slnx -c Release

# Run all 19 xUnit tests
dotnet test ScreenTime.slnx -c Release

# Launch the desktop application
dotnet run --project src/ScreenTime.App/ScreenTime.App.csproj
```

---

## Installing on Windows

### Option 1: Direct Per-User Windows Installer (No Admin Required)
```powershell
powershell -ExecutionPolicy Bypass -File .\installer\Install-ScreenTime.ps1 -StartWithWindows -LaunchAfterInstall
```
Publishes a self-contained 64-bit build to `%LocalAppData%\Programs\ScreenTime`, creates Start Menu & Desktop shortcuts, and registers **ScreenTime** in Windows **Installed Apps** for easy removal via `Uninstall-ScreenTime.ps1`.

### Option 2: Build an `.exe` Setup Wizard (Inno Setup 6)
```powershell
powershell -ExecutionPolicy Bypass -File .\installer\publish.ps1 -BuildInnoInstaller
```
Outputs `dist\installer\ScreenTime-Setup-1.0.0-win-x64.exe`.

---

## License

Licensed under the [MIT License](LICENSE).
