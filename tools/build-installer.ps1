<#
.SYNOPSIS
    Build CamelWorksSetup.exe on this PC, without GitHub Actions.

.DESCRIPTION
    The same steps as .github/workflows/release.yml, minus publishing: build CamelWorks for
    Navisworks 2024 to 2027, stage the bundle, fold in the latest Dyncamelo and BIMCamel IFC
    exporter releases, and build the graphical installer. Nothing is uploaded anywhere.

    Needs Windows, the .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0) and Git.
    Navisworks does not have to be installed: the API comes from NuGet.

.PARAMETER Version
    The version stamped into the bundle and the installer, e.g. 0.18.1-local. Defaults to the
    current date and time, so two local builds are never confused.

.PARAMETER NoCompanions
    Skip downloading Dyncamelo and the IFC exporter. The installer then carries CamelWorks only.

.PARAMETER Out
    Where CamelWorksSetup.exe and the zip are written. Defaults to .\out in the repository.

.EXAMPLE
    git pull
    powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1
#>
param(
    [string]$Version = ("0.0.0-local" + (Get-Date -Format "yyyyMMddHHmm")),
    [switch]$NoCompanions,
    [string]$Out
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Out) { $Out = Join-Path $root "out" }

# global.json pins the build to SDK 8 on purpose, and a newer SDK on its own will not do: dotnet
# refuses to build at all. Said here in plain words rather than left to dotnet's own message.
$hasEight = $false
if (Get-Command dotnet -ErrorAction SilentlyContinue) {
    $hasEight = [bool](& dotnet --list-sdks 2>$null | Where-Object { $_ -match '^8\.' })
}

if (-not $hasEight) {
    Write-Host "The .NET 8 SDK is needed and is not installed. It installs next to any newer SDK." -ForegroundColor Red
    Write-Host "Install it with:   winget install Microsoft.DotNet.SDK.8"
    Write-Host "or download it:    https://dotnet.microsoft.com/download/dotnet/8.0  (SDK, Windows x64)"
    Write-Host "Then open a new PowerShell window and run this script again."
    exit 1
}

$numeric = $Version.TrimStart('v')
$work    = Join-Path $root ".local-build"
$staging = Join-Path $work "staging"

# A fresh staging folder each time, so a file left over from an earlier build cannot ship.
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $staging, $Out | Out-Null

# ---- Build and stage the per-year bundle --------------------------------------------------------

$years = '2024', '2025', '2026', '2027'

foreach ($year in $years) {
    Write-Host "=== Building for Navisworks $year ===" -ForegroundColor Cyan

    # --no-incremental: the sources are the same for every year, so an up-to-date check would skip
    # the rebuild against the next year's API and ship one year's DLL four times.
    dotnet build CamelWorks.UI/CamelWorks.UI.csproj -c Release --no-incremental `
        -p:NavisworksYear=$year -p:Version=$numeric -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "CamelWorks.UI did not build for $year" }

    dotnet build CamelWorks.Nav.Clash/CamelWorks.Nav.Clash.csproj -c Release --no-incremental `
        -p:NavisworksYear=$year -p:Version=$numeric -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "CamelWorks.Nav.Clash did not build for $year" }

    $yeardir = Join-Path $staging "CamelWorks.bundle/$year"
    New-Item -ItemType Directory -Force -Path "$yeardir/en-US", "$yeardir/Resources" | Out-Null

    $files = @{
        "CamelWorks.UI/bin/Release/net48/CamelWorks.UI.dll"               = "CamelWorks.UI.dll"
        "CamelWorks.Nav/bin/Release/net48/CamelWorks.Nav.dll"             = "CamelWorks.Nav.dll"
        "CamelWorks.Nav.Clash/bin/Release/net48/CamelWorks.Nav.Clash.dll" = "CamelWorks.Nav.Clash.dll"
        "CamelWorks.Core/bin/Release/netstandard2.0/CamelWorks.Core.dll"  = "CamelWorks.Core.dll"
    }

    foreach ($from in $files.Keys) {
        $alt = $from -replace "/bin/Release/", "/bin/x64/Release/"
        $source = if (Test-Path $from) { $from } elseif (Test-Path $alt) { $alt } else { $null }
        if (-not $source) { throw "Missing build output for ${year}: $($files[$from])" }
        Copy-Item $source -Destination (Join-Path $yeardir $files[$from])
    }

    Copy-Item "CamelWorks.UI/CamelWorks.xaml" -Destination "$yeardir/en-US"
    Copy-Item "CamelWorks.UI/Resources/*.png" -Destination "$yeardir/Resources"
}

# Stamped through the XML DOM: a hand-edited manifest that Navisworks dislikes is ignored silently.
[xml]$doc = Get-Content "dist/CamelWorks.bundle/PackageContents.xml" -Raw
$doc.ApplicationPackage.Version = "$numeric.0"
$doc.Save((Join-Path $staging "CamelWorks.bundle/PackageContents.xml"))

Copy-Item "dist/README.md" -Destination $staging
Copy-Item "LICENSE"        -Destination $staging
Copy-Item "NOTICE"         -Destination $staging

# ---- Dyncamelo and the IFC exporter -------------------------------------------------------------

if (-not $NoCompanions) {
    $companions = @(
        @{ Name = 'Dyncamelo'; Repo = 'mrshoma99-rgb/dyncamelo'; Asset = 'Dyncamelo-navisworks.zip'; Bundle = 'Dyncamelo.bundle' },
        @{ Name = 'BIMCamel IFC exporter'; Repo = 'mrshoma99-rgb/bimcamel-ifc-exporter'; Asset = 'BIMCamel-ifc-exporter-navisworks.zip'; Bundle = 'BIMCamel.bundle' }
    )

    foreach ($companion in $companions) {
        Write-Host "=== $($companion.Name) ===" -ForegroundColor Cyan

        $dir = Join-Path $work ("companion-" + $companion.Bundle)
        New-Item -ItemType Directory -Force -Path $dir | Out-Null
        $zip = Join-Path $dir $companion.Asset

        try {
            $base = "https://github.com/$($companion.Repo)/releases/latest/download"
            Invoke-WebRequest -Uri "$base/$($companion.Asset)" -OutFile $zip -UseBasicParsing
            Invoke-WebRequest -Uri "$base/$($companion.Asset).sha256" -OutFile "$zip.sha256" -UseBasicParsing

            $want = ((Get-Content "$zip.sha256" -Raw) -split '\s+')[0]
            $got  = (Get-FileHash $zip -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($want -and $want.ToLowerInvariant() -ne $got) { throw "checksum mismatch" }

            Expand-Archive -Path $zip -DestinationPath $dir -Force

            $found = Get-ChildItem -Path $dir -Recurse -Directory |
                     Where-Object { $_.Name -eq $companion.Bundle } | Select-Object -First 1
            if (-not $found) { throw "no $($companion.Bundle) folder inside $($companion.Asset)" }

            Copy-Item $found.FullName -Destination $staging -Recurse -Force
            Write-Host "$($companion.Name) included"
        }
        catch {
            Write-Warning "$($companion.Name) not included: $($_.Exception.Message)"
        }
    }
}

# ---- The installer ------------------------------------------------------------------------------

Write-Host "=== Building CamelWorksSetup.exe ===" -ForegroundColor Cyan

$payload = Join-Path $work "payload.zip"
Compress-Archive -Path (Join-Path $staging "*.bundle") -DestinationPath $payload

# --no-incremental is required: an incremental build does not notice the embedded payload changed
# and produces an installer with no payload.
dotnet build installer/CamelWorks.Installer/CamelWorks.Installer.csproj -c Release `
    -p:BundlePayload="$payload" -p:Version=$numeric --no-incremental -v q --nologo `
    -o (Join-Path $work "installer-out")
if ($LASTEXITCODE -ne 0) { throw "The installer did not build" }

$exe = Join-Path $work "installer-out/CamelWorksSetup.exe"
if ((Get-Item $exe).Length -le (Get-Item $payload).Length) {
    throw "CamelWorksSetup.exe is smaller than its payload: the bundle was not embedded"
}

Copy-Item $exe -Destination (Join-Path $Out "CamelWorksSetup.exe") -Force

$zipOut = Join-Path $Out "CamelWorks-$Version-navisworks.zip"
if (Test-Path $zipOut) { Remove-Item $zipOut -Force }
Compress-Archive -Path (Join-Path $staging "*") -DestinationPath $zipOut

Write-Host ""
Write-Host "Done. Installer: $(Join-Path $Out 'CamelWorksSetup.exe')" -ForegroundColor Green
Write-Host "      Bundle zip: $zipOut"
