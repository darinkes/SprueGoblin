<#
.SYNOPSIS
    Publishes SprueGoblin as one self-contained executable into publish/<rid>/.
.DESCRIPTION
    Self-contained and single-file, with the native libraries (Skia, HarfBuzz, ANGLE) packed into the
    executable, and not trimmed: trimming removes what the Anthropic SDK's reflection-based JSON needs.
    ReadyToRun precompiles the assemblies, which halves the start-up time (measured on Windows: window
    after 0.5 s instead of 0.9 s, for 140 MB instead of 97 MB). Single-file compression would bring
    the size down to 61 MB but cost a quarter of a second at every start; downloads are zipped anyway.
    Unlike Native AOT, this needs no native toolchain, so any system can publish for any other.
#>
[CmdletBinding()]
param(
    # Runtime identifier such as win-x64, linux-x64 or osx-arm64. Default: this system.
    [string]$Runtime,
    [string]$Configuration = 'Release',
    # Overrides <Version> from Directory.Build.props, e.g. from a release tag.
    [string]$Version
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$onWindows = $IsWindows -or $env:OS -eq 'Windows_NT'

if (-not $Runtime) {
    $system = if ($onWindows) { 'win' } elseif ($IsMacOS) { 'osx' } else { 'linux' }
    $architecture = [System.Runtime.InteropServices.RuntimeInformation]::OSArchitecture.ToString().ToLowerInvariant()
    $Runtime = "$system-$architecture"
}

$out = Join-Path $root "publish/$Runtime"
# Start empty, so no file from an earlier publish is shipped by mistake.
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# Typed as an array: an if-expression unrolls a one-element array into a plain string, and
# splatting a string passes it to dotnet one character at a time.
[string[]]$versionArgument = if ($Version) { "-p:Version=$Version" } else { @() }
dotnet publish (Join-Path $root 'src/SprueGoblin.App') -c $Configuration -r $Runtime -o $out -nologo `
    --self-contained `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:PublishReadyToRun=true `
    -p:DebugType=none `
    @versionArgument
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# DebugType=none covers our own assemblies; the SkiaSharp and HarfBuzz packages bring their own symbols.
Get-ChildItem $out -Include *.pdb, *.dbg -File -Recurse | Remove-Item

Write-Host "Published to $out"
