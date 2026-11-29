# Contributing to ScreenTime

Thank you for your interest in contributing to **ScreenTime**!

## Core Principles
- **Local & Offline First:** Never add telemetry, analytics beacons, accounts, or network dependencies.
- **Privacy by Design:** Idle detection must only use OS idle timestamps (`GetLastInputInfo`). Never record keystrokes, clipboard data, mouse coordinates, or screenshots.
- **Native Windows Performance:** Keep background tracking lightweight and avoid unnecessary UI work while minimized to the system tray.

## Development Workflow
1. Fork the repository and create a feature branch from `main`.
2. Ensure the solution builds cleanly with zero warnings:
   ```powershell
   dotnet build ScreenTime.slnx -c Release
   ```
3. Run the full xUnit test suite and add tests for any new tracking, repository, or analytics logic:
   ```powershell
   dotnet test ScreenTime.slnx -c Release
   ```
4. Open a pull request describing your changes and verification steps.
