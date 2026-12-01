<#
.SYNOPSIS
    Publishes SprueGoblin with Native AOT into publish/<rid>/.
.DESCRIPTION
    One native executable (PublishAot is set in the project file) next to the native libraries it loads:
    SQLite, Skia, HarfBuzz and, on Windows, ANGLE. Measured on Windows: 51 MB in all (31 MB of it the
    executable) and the window after 0.38 s, against 140 MB and 0.68 s for the single-file ReadyToRun
    build used while the plan included the Anthropic SDK.
    Native AOT needs the platform's own toolchain, so each system publishes for itself: on Windows
    Visual Studio with "Desktop development with C++", on Linux clang and the zlib headers, on macOS
    the Xcode command line tools.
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

# The ILCompiler looks for the MSVC linker through vswhere.exe on PATH, which a normal Visual Studio
# installation doesn't put there.
if ($onWindows) {
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if ((Test-Path (Join-Path $installer 'vswhere.exe')) -and -not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
        $env:PATH = "$installer;$env:PATH"
    }
}

$out = Join-Path $root "publish/$Runtime"
# Start empty, so no file from an earlier publish is shipped by mistake.
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# Typed as an array: an if-expression unrolls a one-element array into a plain string, and
# splatting a string passes it to dotnet one character at a time.
[string[]]$versionArgument = if ($Version) { "-p:Version=$Version" } else { @() }
dotnet publish (Join-Path $root 'src/SprueGoblin.App') -c $Configuration -r $Runtime -o $out -nologo `
    -p:DebugType=none `
    @versionArgument
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# DebugType=none covers our own code; the SkiaSharp and HarfBuzz packages bring their own symbols (100 MB).
Get-ChildItem $out -Include *.pdb, *.dbg -File -Recurse | Remove-Item

Write-Host "Published to $out"
