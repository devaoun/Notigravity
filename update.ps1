$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
Set-Location $root

Write-Host "=== Notigravity Updater ===" -ForegroundColor Cyan

if (-not (Test-Path (Join-Path $root ".git"))) {
    Write-Warning "This folder is not a git clone. Opening GitHub releases page..."
    Start-Process "https://github.com/devaoun/Notigravity/releases/latest"
    exit 0
}

Write-Host "[1/3] Pulling latest changes from GitHub..." -ForegroundColor Yellow
git pull --ff-only
if ($LASTEXITCODE -ne 0) {
    throw "git pull failed ($LASTEXITCODE). Please check your internet connection or local changes."
}

Write-Host "[2/3] Rebuilding executables..." -ForegroundColor Yellow
& powershell -ExecutionPolicy Bypass -File (Join-Path $root "build.ps1")
if ($LASTEXITCODE -ne 0) {
    throw "Build failed ($LASTEXITCODE)"
}

Write-Host "[3/3] Restarting Notigravity..." -ForegroundColor Yellow
Start-Process (Join-Path $root "bin\AgyNotifier.exe")

Write-Host "Update complete!" -ForegroundColor Green
