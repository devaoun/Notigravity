$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$bin = Join-Path $root "bin"
$hookExe = Join-Path $bin "AgyNotifyHook.exe"
$widgetExe = Join-Path $bin "AgyNotifier.exe"

Write-Host "=== Notigravity Installer ===" -ForegroundColor Cyan

# 1. Build both executables using Windows built-in .NET Framework csc.exe
Write-Host "[1/3] Building Notigravity..." -ForegroundColor Yellow
& powershell -ExecutionPolicy Bypass -File (Join-Path $root "build.ps1")
if ($LASTEXITCODE -ne 0) {
    throw "Build failed ($LASTEXITCODE)"
}

# 2. Register or update global Antigravity hook cleanly (preserving any other hooks)
Write-Host "[2/3] Registering global hook in ~/.gemini/config/hooks.json ..." -ForegroundColor Yellow
$cfgDir = Join-Path $env:USERPROFILE ".gemini\config"
if (-not (Test-Path $cfgDir)) {
    New-Item -ItemType Directory -Path $cfgDir | Out-Null
}
$hooksPath = Join-Path $cfgDir "hooks.json"

$hooksObj = [ordered]@{}
if (Test-Path $hooksPath) {
    try {
        $existing = Get-Content $hooksPath -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($existing) {
            foreach ($prop in $existing.PSObject.Properties) {
                $hooksObj[$prop.Name] = $prop.Value
            }
        }
    } catch {
        Write-Warning "Existing hooks.json could not be parsed; creating a backup first."
        Copy-Item $hooksPath "$hooksPath.bak" -Force
    }
}

$hooksObj["agy-notifier"] = [ordered]@{
    enabled = $true
    SessionStart = @(
        [ordered]@{
            type = "command"
            command = "$hookExe --event SessionStart"
            timeout = 5
        }
    )
    PreInvocation = @(
        [ordered]@{
            type = "command"
            command = "$hookExe --event PreInvocation"
            timeout = 5
        }
    )
    PreToolUse = @(
        [ordered]@{
            matcher = "ask_question"
            hooks = @(
                [ordered]@{
                    type = "command"
                    command = "$hookExe --event PreToolUse"
                    timeout = 5
                }
            )
        }
    )
    PostToolUse = @(
        [ordered]@{
            matcher = "*"
            hooks = @(
                [ordered]@{
                    type = "command"
                    command = "$hookExe --event PostToolUse"
                    timeout = 5
                }
            )
        }
    )
    Stop = @(
        [ordered]@{
            type = "command"
            command = "$hookExe --event Stop"
            timeout = 5
        }
    )
}

$jsonOut = $hooksObj | ConvertTo-Json -Depth 10
[System.IO.File]::WriteAllText($hooksPath, $jsonOut + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))

if ($hookExe -match " ") {
    Write-Warning "Install path contains spaces ($hookExe). Moving repo to a path without spaces (e.g. C:\Tools\Notigravity) is recommended if cmd.exe hook invocation has issues."
}

# 3. Launch Notigravity
Write-Host "[3/3] Starting Notigravity..." -ForegroundColor Yellow
Start-Process $widgetExe

Write-Host ""
Write-Host "Done! Notigravity is installed and hooked globally." -ForegroundColor Green
Write-Host "  Hook registered at: $hooksPath"
Write-Host "  Hook executable   : $hookExe"
Write-Host "  Tip: Open Settings (gear icon) inside Notigravity to toggle 'Start with Windows'."
