#Requires -Version 5.1
<#
.SYNOPSIS
  Stages native runtime files and packs RabbitRDP.Native into the local feed.

.DESCRIPTION
  1. optionally builds the native shim (native\build.ps1),
  2. copies the runtime DLLs to native\out\runtime\win-x64,
  3. packs RabbitRDP.Native.$(Version).nupkg into artifacts\packages,
  4. clears the local NuGet cache for that package version so a rebuilt
     package is picked up by the next restore.

.PARAMETER Version
  Package version. Defaults to RabbitRdpNativeVersion / Version from
  Directory.Build.props.

.PARAMETER SkipNative
  Reuse native\out\build\x64\Release instead of rebuilding it.

.PARAMETER NoCache
  Do not delete the package from the global NuGet cache.
#>
[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipNative,
    [switch]$NoCache
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$nativeSource = Join-Path $root 'native\out\build\x64\Release'
$runtimeRoot = Join-Path $root 'native\out\runtime\win-x64'
$feed = Join-Path $root 'artifacts\packages'

function Fail([string]$message) {
    Write-Host "ERROR: $message" -ForegroundColor Red
    exit 1
}

# NuGet.config points at this folder; create it before any restore/property query.
New-Item -ItemType Directory -Force -Path $feed | Out-Null

if ([string]::IsNullOrWhiteSpace($Version)) {
    # Let MSBuild evaluate RabbitRdpNativeVersion (it may inherit $(Version)).
    $Version = (& dotnet msbuild (Join-Path $root 'RabbitRDP.Native\RabbitRDP.Native.csproj') `
        -nologo -getProperty:RabbitRdpNativeVersion 2>$null | Select-Object -Last 1)
    if ([string]::IsNullOrWhiteSpace($Version)) {
        [xml]$props = Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw
        $node = $props.SelectSingleNode('//Version')
        if ($null -ne $node) { $Version = $node.InnerText.Trim() }
    }
    if ([string]::IsNullOrWhiteSpace($Version)) {
        Fail 'Version was not found in Directory.Build.props.'
    }
}

if (-not $SkipNative) {
    Write-Host 'Building native shim...' -ForegroundColor Cyan
    & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $root 'native\build.ps1')
    if ($LASTEXITCODE -ne 0) { Fail 'native\build.ps1 failed.' }
}

if (-not (Test-Path -LiteralPath $nativeSource)) {
    Fail "native output was not found: $nativeSource. Run native\build.ps1 first."
}
$shim = Join-Path $nativeSource 'superrdp_shim.dll'
if (-not (Test-Path -LiteralPath $shim)) {
    Fail "superrdp_shim.dll was not found in $nativeSource."
}

Write-Host "Staging native runtime -> $runtimeRoot" -ForegroundColor Cyan
if (Test-Path -LiteralPath $runtimeRoot) {
    Remove-Item -LiteralPath $runtimeRoot -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $runtimeRoot | Out-Null
Copy-Item -Path (Join-Path $nativeSource '*.dll') -Destination $runtimeRoot -Force

New-Item -ItemType Directory -Force -Path $feed | Out-Null

if (-not $NoCache) {
    $cacheRoot = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else {
        Join-Path $env:USERPROFILE '.nuget\packages'
    }
    $cache = Join-Path $cacheRoot "rabbitrdp.native\$Version"
    if (Test-Path -LiteralPath $cache) {
        Write-Host "Clearing NuGet cache: $cache" -ForegroundColor DarkGray
        Remove-Item -LiteralPath $cache -Recurse -Force
    }
}

Write-Host "Packing RabbitRDP.Native $Version..." -ForegroundColor Cyan
dotnet pack (Join-Path $root 'RabbitRDP.Native\RabbitRDP.Native.csproj') `
    -c Release -o $feed -nologo `
    -p:PackageVersion=$Version -p:Version=$Version
if ($LASTEXITCODE -ne 0) { Fail 'dotnet pack failed.' }

Write-Host "OK: $(Join-Path $feed "RabbitRDP.Native.$Version.nupkg")" -ForegroundColor Green
