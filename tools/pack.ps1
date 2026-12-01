<#
.SYNOPSIS
    Packages a Native AOT publish of SprueGoblin with Velopack: Setup.exe (per-user install with a Start menu
    entry, uninstaller and updates), a portable zip and the release files for GitHub.
.DESCRIPTION
    Runs tools/publish.ps1 first unless -SkipPublish is given. Output goes to releases/ (git-ignored).
    Uploading is left to the release workflow; this script never touches GitHub.
.EXAMPLE
    ./tools/pack.ps1 -Version 0.1.0
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidatePattern('^\d+\.\d+\.\d+(-[0-9A-Za-z.]+)?$')]
    [string]$Version,
    [string]$Runtime = 'win-x64',
    [switch]$SkipPublish
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publishDir = Join-Path $root "publish/$Runtime"
$releaseDir = Join-Path $root 'releases'

if (-not $SkipPublish) {
    & (Join-Path $PSScriptRoot 'publish.ps1') -Runtime $Runtime -Version $Version
}

if (-not (Get-Command vpk -ErrorAction SilentlyContinue)) {
    throw 'vpk not found. Install it once with: dotnet tool install -g vpk --version 1.2.161'
}

# Velopack installs into %LOCALAPPDATA%\<packId> and deletes that folder on uninstall, so the ID must differ
# from the app's data folder %LOCALAPPDATA%\SprueGoblin. Never change it after the first release: installed
# copies find their updates by this ID.
vpk pack `
    --packId SprueGoblin.App `
    --packVersion $Version `
    --packTitle SprueGoblin `
    --packAuthors 'SprueGoblin contributors' `
    --packDir $publishDir `
    --mainExe SprueGoblin.exe `
    --icon (Join-Path $root 'src/SprueGoblin.App/Assets/SprueGoblin.ico') `
    --outputDir $releaseDir
if ($LASTEXITCODE -ne 0) { throw "vpk pack failed ($LASTEXITCODE)" }

Write-Host "Packed SprueGoblin $Version into $releaseDir"
