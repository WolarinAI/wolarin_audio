param(
    [string]$Version = "1.1.1"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$proj = Join-Path $root "src\WolarinAudio\WolarinAudio.csproj"
$msixSrc = Join-Path $root "packaging\msix"
$dist = Join-Path $root "dist"
$staging = Join-Path $dist "msix-staging"
$priStaging = Join-Path $dist "msix-pri-src"

# Ensure 4-part MSIX version ending with .0 (Microsoft Store requirement)
$parts = $Version.Split('.')
while ($parts.Count -lt 3) { $parts += "0" }
$msixVersion = "$($parts[0]).$($parts[1]).$($parts[2]).0"
$msixOut = Join-Path $dist "WolarinAudio-$Version-win-x64.msix"

New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
if (Test-Path $priStaging) { Remove-Item $priStaging -Recurse -Force }
if (Test-Path $msixOut) { Remove-Item $msixOut -Force }
New-Item -ItemType Directory -Force -Path $staging | Out-Null
New-Item -ItemType Directory -Force -Path $priStaging | Out-Null

Write-Host "Publishing Wolarin Audio $Version for MSIX (self-contained win-x64, non-single-file)..."
dotnet publish $proj -c Release -r win-x64 --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=none `
    -p:SatelliteResourceLanguages="en;ru" `
    -p:Version=$Version `
    -o $staging

if ($LASTEXITCODE -ne 0) { throw "dotnet publish for MSIX failed with exit code $LASTEXITCODE" }

# Stamp 4-part MSIX version into AppxManifest.xml
$manifestContent = [System.IO.File]::ReadAllText((Join-Path $msixSrc "AppxManifest.xml"), [System.Text.Encoding]::UTF8)
$manifestContent = [regex]::Replace($manifestContent, 'Version="[0-9]+\.[0-9]+\.[0-9]+\.[0-9]+"', "Version=`"$msixVersion`"")
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)

[System.IO.File]::WriteAllText((Join-Path $staging "AppxManifest.xml"), $manifestContent, $utf8NoBom)
[System.IO.File]::WriteAllText((Join-Path $priStaging "AppxManifest.xml"), $manifestContent, $utf8NoBom)

# Copy Store visual assets into both staging and isolated PRI source folder
$assetsDest = Join-Path $staging "Assets"
$priAssetsDest = Join-Path $priStaging "Assets"
New-Item -ItemType Directory -Force -Path $assetsDest | Out-Null
New-Item -ItemType Directory -Force -Path $priAssetsDest | Out-Null
Copy-Item -Path (Join-Path $msixSrc "Assets\*") -Destination $assetsDest -Recurse -Force
Copy-Item -Path (Join-Path $msixSrc "Assets\*") -Destination $priAssetsDest -Recurse -Force

# Locate Windows SDK MakeAppx.exe and MakePri.exe
$sdkRoot = "C:\Program Files (x86)\Windows Kits\10\bin"
$sdkDir = $null
if (Test-Path $sdkRoot) {
    $sdkDir = Get-ChildItem $sdkRoot -Directory |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName "x64" } |
        Where-Object { (Test-Path (Join-Path $_ "makeappx.exe")) -and (Test-Path (Join-Path $_ "makepri.exe")) } |
        Select-Object -First 1
}

if (-not $sdkDir) {
    throw "Windows 10/11 SDK (makeappx.exe & makepri.exe) not found under $sdkRoot. Run on GitHub Actions windows-latest or install Windows SDK."
}

$makePri = Join-Path $sdkDir "makepri.exe"
$makeAppx = Join-Path $sdkDir "makeappx.exe"
Write-Host "Using Windows SDK tools from: $sdkDir"

$priConfig = Join-Path $dist "priconfig.xml"
$priOut = Join-Path $staging "resources.pri"
if (Test-Path $priConfig) { Remove-Item $priConfig -Force }

& $makePri createconfig /cf $priConfig /dq en-US /pv 10.0.0 /o
if ($LASTEXITCODE -ne 0) { throw "makepri createconfig failed with exit code $LASTEXITCODE" }

# Index ONLY Assets/ and AppxManifest.xml (never .NET runtime DLLs)
& $makePri new /pr $priStaging /cf $priConfig /mn (Join-Path $priStaging "AppxManifest.xml") /of $priOut /o
if ($LASTEXITCODE -ne 0) { throw "makepri new failed with exit code $LASTEXITCODE" }

Write-Host "Packing MSIX package: $msixOut"
& $makeAppx pack /d $staging /p $msixOut /o
if ($LASTEXITCODE -ne 0) { throw "makeappx pack failed with exit code $LASTEXITCODE" }

Remove-Item $priConfig -Force -ErrorAction SilentlyContinue
Remove-Item $priStaging -Recurse -Force -ErrorAction SilentlyContinue
Write-Host "MSIX package ready: $msixOut ($((Get-Item $msixOut).Length) bytes)"
