param(
    [switch]$RemoveLocalData
)

$ErrorActionPreference = "Stop"
$installDir = Join-Path $env:LOCALAPPDATA "Programs\ScreenTime"
$dataDir = Join-Path $env:LOCALAPPDATA "ScreenTime"

Write-Host "Uninstalling ScreenTime..." -ForegroundColor Cyan

Get-Process -Name "ScreenTime" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 400

Remove-ItemProperty -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run" -Name "ScreenTime" -ErrorAction SilentlyContinue
Remove-Item -Path "HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\ScreenTime" -Recurse -Force -ErrorAction SilentlyContinue

Remove-Item -Path (Join-Path $env:APPDATA "Microsoft\Windows\Start Menu\Programs\ScreenTime.lnk") -Force -ErrorAction SilentlyContinue
Remove-Item -Path (Join-Path ([Environment]::GetFolderPath("Desktop")) "ScreenTime.lnk") -Force -ErrorAction SilentlyContinue

if (Test-Path $installDir) {
    Remove-Item -Path $installDir -Recurse -Force -ErrorAction SilentlyContinue
}

if ($RemoveLocalData -and (Test-Path $dataDir)) {
    Remove-Item -Path $dataDir -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Local activity database removed." -ForegroundColor Yellow
}

Write-Host "ScreenTime has been uninstalled." -ForegroundColor Green
