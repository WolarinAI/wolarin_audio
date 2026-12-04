param(
    [string]$Version = "1.1.1"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "src\WolarinAudio\WolarinAudio.csproj"
$dist = Join-Path $root "dist"
$scDir = Join-Path $dist "self-contained"
$zipPath = Join-Path $dist "WolarinAudio-$Version-win-x64-portable.zip"

New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (Test-Path $scDir) { Remove-Item $scDir -Recurse -Force }
if (Test-Path $zipPath) { Remove-Item $zipPath -Force }

Write-Host "Publishing Wolarin Audio $Version (self-contained single-file win-x64)..."
dotnet publish $proj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:EnableCompressionInSingleFile=true `
    -p:DebugType=none `
    -p:Version=$Version `
    -o $scDir

if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Copy-Item (Join-Path $root "README.md") $scDir -Force
Copy-Item (Join-Path $root "LICENSE") $scDir -Force

Write-Host "Creating portable archive: $zipPath"
Compress-Archive -Path "$scDir\*" -DestinationPath $zipPath -CompressionLevel Optimal

$iscc = @(
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe",
    "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
) | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { $iscc = (Get-Command ISCC.exe -ErrorAction SilentlyContinue).Source }

if ($iscc) {
    Write-Host "Compiling Inno Setup installer..."
    & $iscc "/DMyAppVersion=$Version" (Join-Path $root "installer\wolarin-audio.iss")
    if ($LASTEXITCODE -ne 0) { throw "ISCC failed with exit code $LASTEXITCODE" }
} else {
    Write-Host "Inno Setup (ISCC.exe) not installed locally — installer will be built automatically by GitHub Actions."
}

Write-Host "Done! Artifacts in ${dist}:"
Get-ChildItem $dist -File | Select-Object Name, Length
