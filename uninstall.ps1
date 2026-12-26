$ErrorActionPreference = "Stop"

Write-Host "=== Notigravity Uninstaller ===" -ForegroundColor Cyan

# Stop running widget
Get-Process -Name "AgyNotifier" -ErrorAction SilentlyContinue | Stop-Process -Force

# Remove agy-notifier entry from ~/.gemini/config/hooks.json (preserve other hooks)
$hooksPath = Join-Path $env:USERPROFILE ".gemini\config\hooks.json"
if (Test-Path $hooksPath) {
    try {
        $existing = Get-Content $hooksPath -Raw -Encoding UTF8 | ConvertFrom-Json
        $newObj = [ordered]@{}
        foreach ($prop in $existing.PSObject.Properties) {
            if ($prop.Name -ne "agy-notifier") {
                $newObj[$prop.Name] = $prop.Value
            }
        }
        if ($newObj.Count -gt 0) {
            $jsonOut = $newObj | ConvertTo-Json -Depth 10
            [System.IO.File]::WriteAllText($hooksPath, $jsonOut + [Environment]::NewLine, (New-Object System.Text.UTF8Encoding($false)))
        } else {
            Remove-Item $hooksPath -Force
        }
        Write-Host "Removed agy-notifier hook from $hooksPath" -ForegroundColor Green
    } catch {
        Write-Warning "Could not update hooks.json automatically: $_"
    }
}

# Remove Windows startup entry if present
$runKey = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Run"
Remove-ItemProperty -Path $runKey -Name "Notigravity" -ErrorAction SilentlyContinue
Remove-ItemProperty -Path $runKey -Name "AgyNotifierWidget" -ErrorAction SilentlyContinue

Write-Host "Uninstall complete." -ForegroundColor Green
