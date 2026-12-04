<#
.SYNOPSIS
    Build CamelWorksSetup.exe on this PC, without GitHub Actions.

.DESCRIPTION
    The steps of .github/workflows/release.yml, minus publishing: build CamelWorks, stage the
    bundle and build the graphical installer, then install it. Nothing is uploaded anywhere.
    Dyncamelo and the IFC exporter are left out unless -Companions is given.

    Needs Windows, the .NET 8 SDK (https://dotnet.microsoft.com/download/dotnet/8.0) and Git.
    Navisworks does not have to be installed: the API comes from NuGet.

.PARAMETER Version
    The version stamped into the bundle and the installer, e.g. 0.18.1-local. Defaults to the
    current date and time, so two local builds are never confused.

.PARAMETER Years
    Which Navisworks versions to build for. Defaults to 2024 only, which is quicker; pass
    -Years 2024,2025,2026,2027 for the full set the release carries.

.PARAMETER Companions
    Also download the latest Dyncamelo and BIMCamel IFC exporter releases and fold them into the
    installer, as a release does. Off by default: a local build carries CamelWorks only, and an
    install from it leaves any Dyncamelo or IFC exporter already on the PC as it is.

.PARAMETER NoInstall
    Build without installing. By default the build is installed on this PC for the current user,
    through the installer's own silent mode, and Navisworks Manage loads it on its next start.

.PARAMETER Out
    Where CamelWorksSetup.exe and the zip are written. Defaults to .\out in the repository.

.EXAMPLE
    git pull
    powershell -ExecutionPolicy Bypass -File tools\build-installer.ps1
#>
param(
    [string]$Version = ("0.0.0-local" + (Get-Date -Format "yyyyMMddHHmm")),
    [string[]]$Years = @('2024'),
    [switch]$Companions,
    [switch]$NoInstall,
    [string]$Out
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not $Out) { $Out = Join-Path $root "out" }

# global.json pins the build to SDK 8 on purpose: it is what GitHub's release builds use, and
# that pin stays. On a PC with only a newer SDK, the pin is stepped aside for this build only:
# global.json is renamed while the build runs and always put back afterwards, even on failure.
if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "No .NET SDK is installed. Install the .NET 8 SDK (or newer) from" -ForegroundColor Red
    Write-Host "https://dotnet.microsoft.com/download/dotnet/8.0 and run this script again."
    exit 1
}

$sdks     = @(& dotnet --list-sdks 2>$null)
$hasEight = [bool]($sdks | Where-Object { $_ -match '^8\.' })
$newer    = $sdks | Where-Object { $_ -match '^(\d+)\.' -and [int]$Matches[1] -gt 8 } | Select-Object -First 1

$pin   = Join-Path $root "global.json"
$aside = Join-Path $root "global.json.local-build"

if (-not $hasEight) {
    if (-not $newer) {
        Write-Host "The .NET 8 SDK (or newer) is needed. Install it from" -ForegroundColor Red
        Write-Host "https://dotnet.microsoft.com/download/dotnet/8.0 and run this script again."
        exit 1
    }

    Write-Host "SDK 8 is not installed; building with $($newer.Split(' ')[0]) for this build only." -ForegroundColor Yellow
}

# A newer SDK reports warnings SDK 8 does not, such as package security notices, and the projects
# treat warnings as errors. For a local build on a newer SDK they are reported, not fatal.
$relax = if ($hasEight) { @() } else { @('-p:TreatWarningsAsErrors=false', '-p:NuGetAudit=false') }

$movedPin = $false

try {

if (-not $hasEight -and (Test-Path $pin)) {
    # A previous run that was killed may have left the pin aside; that copy is the real one.
    if (Test-Path $aside) { Remove-Item $pin -Force } else { Rename-Item $pin $aside }
    $movedPin = $true
}

$numeric = $Version.TrimStart('v')
$work    = Join-Path $root ".local-build"
$staging = Join-Path $work "staging"

# A fresh staging folder each time, so a file left over from an earlier build cannot ship.
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force -Path $staging, $Out | Out-Null

# When a build fails, the first errors say why and the rest follow from them: a project that got no
# references reports hundreds of "Predefined type 'System.Object' is not defined" lines that hide
# the one line about the cause. This prints the cause-like lines from the full log.
function Explain([string]$log) {
    if (-not (Test-Path $log)) { return }

    Write-Host ""
    Write-Host "First problems in the build log ($log):" -ForegroundColor Red

    $lines = Select-String -Path $log -Pattern 'error|warning (NU|MSB|NETSDK)' |
             Where-Object { $_.Line -notmatch 'CS0518|CS0246|CS8137|CS8179' } |
             Select-Object -First 15

    if (-not $lines) {
        $lines = Select-String -Path $log -Pattern 'error' | Select-Object -First 5
    }

    foreach ($line in $lines) { Write-Host ("  " + $line.Line.Trim()) }

    Write-Host ""
    Write-Host "SDK in use:" -ForegroundColor Red
    & dotnet --version
    Write-Host "Paste the lines above when reporting this."
}

# CamelWorks.Core targets netstandard2.0, whose reference assemblies come from the NETStandard.Library
# package. A copy in the NuGet cache that was only partly extracted passes restore and then fails
# every compile with "Predefined type 'System.Object' is not defined". Check the copy, and remove
# it when its reference assembly is missing so that the next restore downloads it again.
function Repair-NetStandard {
    $cache = (& dotnet nuget locals global-packages --list) -replace '^global-packages:\s*', ''
    $cache = $cache.Trim()
    if (-not $cache) { return $false }
    $package = Join-Path $cache 'netstandard.library'
    if (-not (Test-Path $package)) { return $false }
    $broken = $false
    foreach ($version in Get-ChildItem $package -Directory) {
        $ref = Join-Path $version.FullName 'build\netstandard2.0\ref\netstandard.dll'
        if (-not (Test-Path $ref)) {
            Write-Host "NETStandard.Library $($version.Name) in the NuGet cache is incomplete; removing it." -ForegroundColor Yellow
            Remove-Item $version.FullName -Recurse -Force
            $broken = $true
        }
    }
    return $broken
}

# ---- Build and stage the per-year bundle --------------------------------------------------------

$years = $Years
[void](Repair-NetStandard)
Write-Host "Building for Navisworks $($years -join ', ')." -ForegroundColor Cyan

foreach ($year in $years) {
    Write-Host "=== Building for Navisworks $year ===" -ForegroundColor Cyan

    # Packages first, as a step of its own with its own messages. A failed download otherwise
    # surfaces only as hundreds of "Predefined type 'System.Object' is not defined" errors.
    foreach ($project in 'CamelWorks.UI/CamelWorks.UI.csproj', 'CamelWorks.Nav.Clash/CamelWorks.Nav.Clash.csproj') {
        dotnet restore $project -p:NavisworksYear=$year --force --nologo @relax
        if ($LASTEXITCODE -ne 0) {
            Write-Host ""
            Write-Host "The packages could not be downloaded. The lines above starting with 'error NU'" -ForegroundColor Red
            Write-Host "say why: usually no internet access to api.nuget.org, or a proxy blocking it."
            throw "Package download failed for $project ($year)"
        }
    }

    # --no-incremental: the sources are the same for every year, so an up-to-date check would skip
    # the rebuild against the next year's API and ship one year's DLL four times.
    $log = Join-Path $work "build-$year.log"

    dotnet build CamelWorks.UI/CamelWorks.UI.csproj -c Release --no-incremental `
        -p:NavisworksYear=$year -p:Version=$numeric -v q --nologo @relax `
        "-flp:logfile=$log;verbosity=normal"
    if ($LASTEXITCODE -ne 0) { Explain $log; throw "CamelWorks.UI did not build for $year" }

    dotnet build CamelWorks.Nav.Clash/CamelWorks.Nav.Clash.csproj -c Release --no-incremental `
        -p:NavisworksYear=$year -p:Version=$numeric -v q --nologo @relax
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

    # A local install takes developer builds from tools\dev-reload.ps1 without a restart. The
    # release build never carries this file, so an installed release never looks for one.
    Set-Content -Path (Join-Path $yeardir "DevReload.on") -Value "Ribbon presses run the newest build in %LOCALAPPDATA%\CamelWorks\dev."
    Copy-Item "CamelWorks.UI/Resources/*.png" -Destination "$yeardir/Resources"
}

# Stamped through the XML DOM: a hand-edited manifest that Navisworks dislikes is ignored silently.
[xml]$doc = Get-Content "dist/CamelWorks.bundle/PackageContents.xml" -Raw
$doc.ApplicationPackage.Version = "$numeric.0"

# A local build is for Navisworks Manage, and only for the years it built: every other entry is
# taken out of the manifest, so Simulate and the years with no DLL in the bundle do not load it.
foreach ($component in @($doc.ApplicationPackage.Components)) {
    $platform = $component.RuntimeRequirements.Platform
    $module   = $component.ComponentEntry.ModuleName
    $built    = $years | Where-Object { $module -like ".\$_\*" }

    if ($platform -ne 'NAVMAN' -or -not $built) {
        [void]$doc.ApplicationPackage.RemoveChild($component)
    }
}
$doc.Save((Join-Path $staging "CamelWorks.bundle/PackageContents.xml"))

Copy-Item "dist/README.md" -Destination $staging
Copy-Item "LICENSE"        -Destination $staging
Copy-Item "NOTICE"         -Destination $staging

# ---- Dyncamelo and the IFC exporter -------------------------------------------------------------

if ($Companions) {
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
    -p:BundlePayload="$payload" -p:Version=$numeric --no-incremental -v q --nologo @relax `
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
Write-Host "Built. Installer: $(Join-Path $Out 'CamelWorksSetup.exe')" -ForegroundColor Green
Write-Host "      Bundle zip: $zipOut"

# ---- Install on this PC -------------------------------------------------------------------------

if (-not $NoInstall) {
    Write-Host ""
    Write-Host "=== Installing for Navisworks Manage ===" -ForegroundColor Cyan

    # Navisworks keeps the plug-in's files open while it runs, so the old version cannot be
    # replaced until it is closed.
    $takesReloads = $years | Where-Object {
        Test-Path (Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\CamelWorks.bundle\$_\DevReload.on")
    }

    if ((Get-Process -Name Roamer -ErrorAction SilentlyContinue) -and $takesReloads) {
        Write-Host "Navisworks is open, and the CamelWorks installed in it takes developer builds." -ForegroundColor Yellow
        Write-Host "To try a change without closing it, press Ctrl+C and run tools\dev-reload.ps1 instead."
        Write-Host "Install anyway only when the ribbon itself has changed."
    }

    while (Get-Process -Name Roamer -ErrorAction SilentlyContinue) {
        Write-Host "Navisworks is running. Close it, then press Enter (or Ctrl+C to stop)." -ForegroundColor Yellow
        [void](Read-Host)
    }

    $setup = Join-Path $Out "CamelWorksSetup.exe"
    $run = Start-Process -FilePath $setup -ArgumentList '/silent' -Wait -PassThru

    if ($run.ExitCode -ne 0) {
        throw "The installer reported a failure (exit code $($run.ExitCode)). Run $setup by hand to see why."
    }

    $plugins = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\CamelWorks.bundle"

    foreach ($year in $years) {
        if (-not (Test-Path (Join-Path $plugins "$year\CamelWorks.UI.dll"))) {
            throw "The installer finished, but the $year files are not in $plugins."
        }
    }

    [xml]$installed = Get-Content (Join-Path $plugins "PackageContents.xml") -Raw
    Write-Host "Installed CamelWorks $($installed.ApplicationPackage.Version) in $plugins" -ForegroundColor Green

    foreach ($year in $years) {
        $manage = Join-Path $env:ProgramFiles "Autodesk\Navisworks Manage $year\Roamer.exe"
        if (Test-Path $manage) {
            Write-Host "Navisworks Manage $year loads it the next time it starts."
        } else {
            Write-Host "Navisworks Manage $year was not found in $env:ProgramFiles\Autodesk." -ForegroundColor Yellow
        }
    }
}

}
finally {
    if ($movedPin -and (Test-Path $aside)) {
        if (Test-Path $pin) { Remove-Item $pin -Force }
        Rename-Item $aside $pin
    }
}
