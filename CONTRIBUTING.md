# Contributing to ScreenTime

ScreenTime follows three constraints for every change:

- Keep everything local and offline. Do not add telemetry, analytics, accounts, or network calls.
- Limit idle detection to OS idle timestamps (`GetLastInputInfo`). Never record keystrokes, clipboard data, mouse coordinates, or screenshots.
- Keep background tray usage low and avoid running UI timers or chart redraws when no window is open.

## Workflow

1. Fork the repository and create a branch from `main`.
2. Build in Release mode with zero warnings:
   ```powershell
   dotnet build ScreenTime.slnx -c Release
   ```
3. Run the xUnit test suite and add tests for any changes to tracking, storage, or analytics:
   ```powershell
   dotnet test ScreenTime.slnx -c Release
   ```
4. Open a pull request describing what changed and how you verified it.
