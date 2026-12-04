<#
.SYNOPSIS
    Build CamelWorks into the developer folder, for Navisworks to pick up without a restart.

.DESCRIPTION
    Navisworks loads an add-in once and keeps its files locked until it closes, so a new build
    normally means a restart. A local install made by tools\build-installer.ps1 carries a marker
    that makes it hand every ribbon press to the newest build in
    %LOCALAPPDATA%\CamelWorks\dev instead. This script compiles that build: every CamelWorks
    assembly is named after the build, so it loads beside the installed one, and current.txt is
    pointed at it.

    Run it with Navisworks open. Then close the CamelWorks window you are testing and press its
    ribbon button again: the window opens from the new build.

    Each build loaded stays in Navisworks' memory until it closes; restart now and then. The
    ribbon itself, its tooltips and what a button is enabled for still come from the installed
    build, so a change to those needs build-installer.ps1 and a restart. Markers drawn in the 3D
    view are drawn by the installed build and do not show what the developer build adds.

.PARAMETER Year
    The Navisworks version to build against. Defaults to 2024.

.PARAMETER Keep
    How many earlier developer builds to keep on disk. Older ones are deleted when Navisworks is
    not holding them. Defaults to 5.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tools\dev-reload.ps1
#>
param(
    [string]$Year = '2024',
    [int]$Keep = 5
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host "No .NET SDK is installed. Install the .NET 8 SDK (or newer) and run this again." -ForegroundColor Red
    exit 1
}

# The same SDK handling as build-installer.ps1: global.json pins SDK 8, and a PC with only a newer
# SDK builds with it, the pin set aside for the build and always put back.
$sdks     = @(& dotnet --list-sdks 2>$null)
$hasEight = [bool]($sdks | Where-Object { $_ -match '^8\.' })
$relax    = if ($hasEight) { @() } else { @('-p:TreatWarningsAsErrors=false', '-p:NuGetAudit=false') }

$pin   = Join-Path $root "global.json"
$aside = Join-Path $root "global.json.local-build"
$movedPin = $false

$stamp = "d" + (Get-Date -Format "yyMMddHHmmss")
$dev   = Join-Path $env:LOCALAPPDATA "CamelWorks\dev"
$out   = Join-Path $dev $stamp

try {
    if (-not $hasEight -and (Test-Path $pin)) {
        if (Test-Path $aside) { Remove-Item $pin -Force } else { Rename-Item $pin $aside }
        $movedPin = $true
    }

    New-Item -ItemType Directory -Force -Path $out | Out-Null

    Write-Host "Building $stamp for Navisworks $Year..." -ForegroundColor Cyan

    foreach ($project in 'CamelWorks.UI/CamelWorks.UI.csproj', 'CamelWorks.Nav.Clash/CamelWorks.Nav.Clash.csproj') {
        dotnet build $project -c Release --no-incremental -p:NavisworksYear=$Year -p:DevStamp=$stamp `
            "-p:OutDir=$out\" -v q --nologo @relax
        if ($LASTEXITCODE -ne 0) { throw "$project did not build" }
    }

    if (-not (Test-Path (Join-Path $out "CamelWorks.UI.$stamp.dll"))) {
        throw "The build finished without CamelWorks.UI.$stamp.dll in $out"
    }

    # Two lines: where the build is, and what its assemblies are named after.
    Set-Content -Path (Join-Path $dev "current.txt") -Value @($out, $stamp) -Encoding UTF8
}
catch {
    if (Test-Path $out) { Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue }
    throw
}
finally {
    if ($movedPin -and (Test-Path $aside)) {
        if (Test-Path $pin) { Remove-Item $pin -Force }
        Rename-Item $aside $pin
    }
}

# Older builds. One Navisworks still holds stays locked, and is left for next time.
Get-ChildItem $dev -Directory | Where-Object { $_.Name -ne $stamp } |
    Sort-Object Name -Descending | Select-Object -Skip $Keep |
    ForEach-Object { Remove-Item $_.FullName -Recurse -Force -ErrorAction SilentlyContinue }

$installed = Join-Path $env:APPDATA "Autodesk\ApplicationPlugins\CamelWorks.bundle\$Year\DevReload.on"
Write-Host ""
Write-Host "Built $stamp." -ForegroundColor Green
if (Test-Path $installed) {
    Write-Host "Close the CamelWorks window you are testing and press its ribbon button again."
} else {
    Write-Host "The installed CamelWorks does not take developer builds yet. Run tools\build-installer.ps1" -ForegroundColor Yellow
    Write-Host "once, restart Navisworks, and from then on this script is enough."
}
