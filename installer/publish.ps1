param(
    [string]$Configuration = "Release",
    [string]$Runtime = "win-x64",
    [switch]$SelfContained = $true,
    [switch]$BuildInnoInstaller
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$appProj = Join-Path $repoRoot "src\ScreenTime.App\ScreenTime.App.csproj"
$publishDir = Join-Path $repoRoot "dist\publish\$Runtime"

Write-Host "Publishing ScreenTime ($Configuration | $Runtime | SelfContained=$SelfContained)..." -ForegroundColor Cyan

Get-Process -Name "ScreenTime" -ErrorAction SilentlyContinue | Where-Object {
    $_.Path -like "$publishDir*"
} | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 350

if (Test-Path $publishDir) {
    Remove-Item -Recurse -Force $publishDir
}

$scFlag = if ($SelfContained) { "true" } else { "false" }

dotnet publish $appProj `
    -c $Configuration `
    -r $Runtime `
    --self-contained $scFlag `
    -p:PublishSingleFile=false `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    -p:DebugSymbols=false `
    -o $publishDir

Write-Host "Publish complete: $publishDir" -ForegroundColor Green

if ($BuildInnoInstaller) {
    $iscc = Get-Command iscc -ErrorAction SilentlyContinue
    if (-not $iscc) {
        $defaultIscc = "C:\Program Files (x86)\Inno Setup 6\ISCC.exe"
        if (Test-Path $defaultIscc) {
            $iscc = Get-Item $defaultIscc
        }
    }

    if (-not $iscc) {
        throw "Inno Setup 6 (ISCC.exe) was not found. Install Inno Setup 6 or run installer\Install-ScreenTime.ps1 directly."
    }

    $issFile = Join-Path $PSScriptRoot "ScreenTime.iss"
    & $iscc.FullName $issFile
    Write-Host "Inno Setup installer built in dist\installer\" -ForegroundColor Green
}
