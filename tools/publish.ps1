<#
.SYNOPSIS
    Native-AOT publish of SprueGoblin into publish/<rid>/ (without debug symbols).
.DESCRIPTION
    Native AOT cannot build for another operating system, so the default runtime is the system this
    script runs on. It needs that system's native toolchain: Visual Studio with "Desktop development
    with C++" on Windows, clang and the zlib headers on Linux, the Xcode command line tools on macOS.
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

if ($onWindows) {
    # The ILCompiler's MSVC lookup calls vswhere.exe via PATH, which a normal VS install doesn't set.
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    if ((Test-Path "$installer\vswhere.exe") -and -not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
        $env:PATH = "$installer;$env:PATH"
    }
}

$out = Join-Path $root "publish/$Runtime"
# Typed as an array: an if-expression unrolls a one-element array into a plain string, and
# splatting a string passes it to dotnet one character at a time.
[string[]]$versionArgument = if ($Version) { "-p:Version=$Version" } else { @() }
dotnet publish (Join-Path $root 'src/SprueGoblin.App') -c $Configuration -r $Runtime -o $out -p:DebugType=none -nologo @versionArgument
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed ($LASTEXITCODE)" }

# Debug symbols: .pdb on Windows, .dbg on Linux, a .dSYM folder on macOS.
Get-ChildItem $out -Include *.pdb, *.dbg -File -Recurse | Remove-Item
Get-ChildItem $out -Filter *.dSYM -Directory | Remove-Item -Recurse

Write-Host "Published to $out"
