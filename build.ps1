$ErrorActionPreference = "Stop"
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) {
    throw "Cannot find .NET Framework 64-bit csc.exe at $csc"
}

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$outExe = Join-Path $root "LiteHUD.exe"
$sources = Get-ChildItem (Join-Path $root "src") -Filter "*.cs" | ForEach-Object { $_.FullName }

$manifest = Join-Path $root "src\app.manifest"
$icon = Join-Path $root "src\app.ico"
Write-Host "Building LiteHUD.exe (x64, PerMonitorV2 DPI-aware, native Win32/NVML/ETW)..." -ForegroundColor Cyan
& $csc /nologo /platform:x64 /target:winexe /optimize+ `
    /win32manifest:$manifest `
    /win32icon:$icon `
    /out:$outExe `
    /reference:System.dll `
    /reference:System.Drawing.dll `
    /reference:System.Windows.Forms.dll `
    $sources

if ($LASTEXITCODE -ne 0) {
    throw "Compilation failed with exit code $LASTEXITCODE"
}

$info = Get-Item $outExe
Write-Host ("Build succeeded: {0} ({1:N1} KB)" -f $info.FullName, ($info.Length / 1KB)) -ForegroundColor Green
