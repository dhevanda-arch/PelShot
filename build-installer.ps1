$ErrorActionPreference = "Stop"

Write-Host "1. Publishing PelShot.exe (Single-File Self-Contained)..." -ForegroundColor Cyan
dotnet publish .\PelShot.csproj `
  -c Release `
  -r win-x64 `
  --self-contained true `
  -p:PublishSingleFile=true `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o .\publish

Write-Host "2. Building installer with Inno Setup..." -ForegroundColor Cyan
$isccPaths = @(
  "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
  "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
  "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
)
$iscc = $isccPaths | Where-Object { Test-Path $_ } | Select-Object -First 1

if (-not $iscc) {
  throw "Inno Setup 6 (ISCC.exe) was not found. Please install it from https://jrsoftware.org/isdl.php"
}

& $iscc .\installer\PelShot.iss
Write-Host "Done! Installer generated at .\dist\PelShot-Setup-2.0.0.exe" -ForegroundColor Green
