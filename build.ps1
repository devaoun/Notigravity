$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$bin = Join-Path $root "bin"
$assets = Join-Path $root "assets"
$fw = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$csc = Join-Path $fw "csc.exe"

if (-not (Test-Path $bin)) {
    New-Item -ItemType Directory -Path $bin | Out-Null
}

# Stop running widget if open so exe can be overwritten
Get-Process -Name "AgyNotifier" -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 300

Write-Host "Building AgyNotifyHook.exe ..."
& $csc /nologo /target:winexe /optimize+ /utf8output `
    /win32icon:"$assets\notigravity.ico" `
    /out:"$bin\AgyNotifyHook.exe" `
    /r:"$fw\System.dll" `
    /r:"$fw\System.Core.dll" `
    /r:"$fw\System.Web.Extensions.dll" `
    "$src\AgyCommon.cs" `
    "$src\AgyNotifyHook.cs"

if ($LASTEXITCODE -ne 0) { throw "AgyNotifyHook build failed ($LASTEXITCODE)" }

Write-Host "Building Notigravity (AgyNotifier.exe) ..."
& $csc /nologo /target:winexe /optimize+ /utf8output `
    /win32icon:"$assets\notigravity.ico" `
    /resource:"$assets\notigravity-mark.png,notigravity-mark.png" `
    /resource:"$assets\notigravity.ico,notigravity.ico" `
    /out:"$bin\AgyNotifier.exe" `
    /r:"$fw\System.dll" `
    /r:"$fw\System.Core.dll" `
    /r:"$fw\System.Drawing.dll" `
    /r:"$fw\System.Windows.Forms.dll" `
    /r:"$fw\System.Web.Extensions.dll" `
    /r:"$fw\System.Xaml.dll" `
    /r:"$fw\WPF\PresentationCore.dll" `
    /r:"$fw\WPF\PresentationFramework.dll" `
    /r:"$fw\WPF\WindowsBase.dll" `
    "$src\AgyCommon.cs" `
    "$src\AgyNotifier.cs"

if ($LASTEXITCODE -ne 0) { throw "AgyNotifier build failed ($LASTEXITCODE)" }

Write-Host "Build succeeded!"
Get-ChildItem $bin | Select-Object Name, Length | Format-Table -AutoSize
