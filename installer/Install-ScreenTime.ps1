param(
    [switch]$StartWithWindows,
    [switch]$SkipPublish,
    [switch]$LaunchAfterInstall
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $repoRoot "dist\publish\win-x64"
$installDir = Join-Path $env:LOCALAPPDATA "Programs\ScreenTime"
$exePath = Join-Path $installDir "ScreenTime.exe"

if (-not $SkipPublish -or -not (Test-Path (Join-Path $publishDir "ScreenTime.exe"))) {
    & (Join-Path $PSScriptRoot "publish.ps1")
}

# Stop running ScreenTime instance before replacing files
Get-Process -Name "ScreenTime" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

Write-Host "Installing ScreenTime to $installDir..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $installDir | Out-Null
Copy-Item -Path (Join-Path $publishDir "*") -Destination $installDir -Recurse -Force
Copy-Item -Path (Join-Path $PSScriptRoot "Uninstall-ScreenTime.ps1") -Destination (Join-Path $installDir "Uninstall-ScreenTime.ps1") -Force

# Create Start Menu and Desktop shortcuts
$wsh = New-Object -ComObject WScript.Shell
$startMenuDir = Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs"
$startShortcut = $wsh.CreateShortcut((Join-Path $startMenuDir "ScreenTime.lnk"))
$startShortcut.TargetPath = $exePath
$startShortcut.WorkingDirectory = $installDir
$startShortcut.Description = "ScreenTime – Windows Desktop Activity Monitor"
$startShortcut.Save()

$desktopShortcut = $wsh.CreateShortcut((Join-Path ([Environment]::GetFolderPath("Desktop")) "ScreenTime.lnk"))
$desktopShortcut.TargetPath = $exePath
$desktopShortcut.WorkingDirectory = $installDir
$desktopShortcut.Description = "ScreenTime – Windows Desktop Activity Monitor"
$desktopShortcut.Save()

# Register in Windows Installed Apps (per-user, no admin required)
$uninstallKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenTime"
New-Item -Path $uninstallKey -Force | Out-Null
Set-ItemProperty -Path $uninstallKey -Name "DisplayName" -Value "ScreenTime"
Set-ItemProperty -Path $uninstallKey -Name "DisplayVersion" -Value "1.0.0"
Set-ItemProperty -Path $uninstallKey -Name "Publisher" -Value "ScreenTime"
Set-ItemProperty -Path $uninstallKey -Name "InstallLocation" -Value $installDir
Set-ItemProperty -Path $uninstallKey -Name "DisplayIcon" -Value $exePath
Set-ItemProperty -Path $uninstallKey -Name "UninstallString" -Value "powershell.exe -ExecutionPolicy Bypass -File `"$installDir\Uninstall-ScreenTime.ps1`""
Set-ItemProperty -Path $uninstallKey -Name "NoModify" -Value 1 -Type DWord
Set-ItemProperty -Path $uninstallKey -Name "NoRepair" -Value 1 -Type DWord

if ($StartWithWindows) {
    $runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
    Set-ItemProperty -Path $runKey -Name "ScreenTime" -Value "`"$exePath`" --minimized"
}

Write-Host "ScreenTime installed successfully!" -ForegroundColor Green
Write-Host "Location: $exePath" -ForegroundColor Gray

if ($LaunchAfterInstall) {
    Start-Process -FilePath $exePath
}
