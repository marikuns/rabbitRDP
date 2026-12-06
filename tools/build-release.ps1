#Requires -Version 5.1
<#
.SYNOPSIS
  Builds a release package for the WPF client and packs it into dist.

.DESCRIPTION
  - builds the native shim (unless -SkipNative)
  - publishes rabbitrdp (WPF) in Release into dist/RabbitRDP-<version>/
  - copies native DLLs, config.example.json, app.ico, AGPL/third-party licenses,
    SHA256SUMS and SOURCE.md
  - refuses to package a GPL/nonfree FFmpeg or extra FFmpeg DLLs
  - creates dist/RabbitRDP-<version>-win-x64.zip with the app files at the zip root

.PARAMETER Version
  Overrides the version from Directory.Build.props.

.PARAMETER SkipNative
  Reuses native\out\build\x64\Release\superrdp_shim.dll instead of rebuilding it.

.EXAMPLE
  powershell -File .\tools\build-release.ps1

.EXAMPLE
  powershell -File .\tools\build-release.ps1 -Version 1.2.3 -SkipNative
#>
[CmdletBinding()]
param(
    [string]$Version,
    [switch]$SkipNative
)

$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $PSScriptRoot
$dist = Join-Path $root 'dist'
$nativeDir = Join-Path $root 'native\out\build\x64\Release'
$shimPath = Join-Path $nativeDir 'superrdp_shim.dll'

function Fail([string]$message) {
    Write-Host "ERROR: $message" -ForegroundColor Red
    exit 1
}

function Run([string]$file, [string[]]$arguments) {
    & $file @arguments
    if ($LASTEXITCODE -ne 0) {
        Fail "$file failed with exit code $LASTEXITCODE"
    }
}

function Write-Utf8NoBom([string]$path, [string]$text) {
    [System.IO.File]::WriteAllText($path, $text, (New-Object System.Text.UTF8Encoding($false)))
}

function Assert-FFmpegIsLgplClean {
    $ffmpegRoot = Join-Path $root 'native\third_party\ffmpeg'
    $ffmpegExe = Join-Path $ffmpegRoot 'bin\ffmpeg.exe'
    if (-not (Test-Path -LiteralPath $ffmpegExe)) {
        Fail "FFmpeg was not found at $ffmpegRoot. Run: powershell -File native\fetch-ffmpeg.ps1"
    }

    $versionText = & $ffmpegExe -version 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        Fail "ffmpeg -version failed with exit code $LASTEXITCODE"
    }

    $forbidden = @('--enable-gpl', '--enable-nonfree', '--enable-libx264', '--enable-libx265')
    $bad = @()
    foreach ($flag in $forbidden) {
        if ($versionText -match "(?<!\S)$([regex]::Escape($flag))(?!\S)") {
            $bad += $flag
        }
    }
    if ($bad.Count -gt 0) {
        Fail "FFmpeg is not LGPL-clean (found: $($bad -join ', ')). Refusing to build a release."
    }
}

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Fail 'dotnet was not found. Install the .NET 8 SDK.'
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    $propsPath = Join-Path $root 'Directory.Build.props'
    if (-not (Test-Path -LiteralPath $propsPath)) {
        Fail 'Directory.Build.props was not found.'
    }
    [xml]$props = Get-Content -LiteralPath $propsPath -Raw
    $versionNode = $props.SelectSingleNode('//Version')
    if ($null -eq $versionNode -or [string]::IsNullOrWhiteSpace($versionNode.InnerText)) {
        Fail 'Version was not found in Directory.Build.props.'
    }
    $Version = $versionNode.InnerText.Trim()
}

$invalidChars = [System.IO.Path]::GetInvalidFileNameChars()
if ($Version.IndexOfAny($invalidChars) -ge 0) {
    Fail "Version '$Version' contains characters that are not allowed in file names."
}

if (-not $SkipNative) {
    Write-Host 'Building native shim...' -ForegroundColor Cyan
    Run 'powershell' @(
        '-NoProfile', '-ExecutionPolicy', 'Bypass',
        '-File', (Join-Path $root 'native\build.ps1')
    )
}

if (-not (Test-Path -LiteralPath $shimPath)) {
    Fail "superrdp_shim.dll was not found at $nativeDir. Run: powershell -File native\build.ps1"
}

Write-Host "Packing RabbitRDP.Native $Version..." -ForegroundColor Cyan
Run 'powershell' @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass',
    '-File', (Join-Path $root 'tools\pack-native.ps1'),
    '-SkipNative', '-Version', $Version
)

$packageName = "RabbitRDP-$Version"
$stage = Join-Path $dist $packageName
$zipPath = Join-Path $dist "$packageName-win-x64.zip"

New-Item -ItemType Directory -Force -Path $dist | Out-Null
if (Test-Path -LiteralPath $stage) {
    Remove-Item -LiteralPath $stage -Recurse -Force
}
if (Test-Path -LiteralPath $zipPath) {
    Remove-Item -LiteralPath $zipPath -Force
}
New-Item -ItemType Directory -Force -Path $stage | Out-Null

Write-Host "Publishing rabbitrdp (WPF) $Version..." -ForegroundColor Cyan
Run 'dotnet' @(
    'publish', (Join-Path $root 'rabbitrdp\RabbitRDP.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-o', $stage, "-p:Version=$Version", '-nologo'
)

Write-Host "Publishing RabbitRDP.Avalonia $Version..." -ForegroundColor Cyan
Run 'dotnet' @(
    'publish', (Join-Path $root 'RabbitRDP.Avalonia\RabbitRDP.Avalonia.csproj'),
    '-c', 'Release', '-r', 'win-x64', '--self-contained', 'true',
    '-p:PublishSingleFile=false',
    '-o', $stage, "-p:Version=$Version", '-nologo'
)

foreach ($exe in @('RabbitRDP.exe', 'RabbitRDP.Avalonia.exe')) {
    if (-not (Test-Path -LiteralPath (Join-Path $stage $exe))) {
        Fail "expected client executable is missing from the package: $exe"
    }
}

# Native runtime DLLs arrive through the RabbitRDP.Native NuGet package.
# Self-contained publish flattens native assets to the publish root; a
# framework-dependent build keeps them under runtimes\win-x64\native.
$runtimeStage = $stage
if (-not (Test-Path -LiteralPath (Join-Path $runtimeStage 'superrdp_shim.dll'))) {
    $runtimeStage = Join-Path $stage 'runtimes\win-x64\native'
}
if (-not (Test-Path -LiteralPath (Join-Path $runtimeStage 'superrdp_shim.dll'))) {
    Fail "superrdp_shim.dll is missing from the publish output: $stage"
}

# --- Third-party licensing and FFmpeg LGPL compliance -----------------------
Write-Host 'Checking FFmpeg license compliance...' -ForegroundColor Cyan
Assert-FFmpegIsLgplClean

$requiredFfmpeg = @('avcodec-*.dll', 'avutil-*.dll', 'swresample-*.dll')
$ffmpegBin = Join-Path $root 'native\third_party\ffmpeg\bin'
foreach ($pattern in $requiredFfmpeg) {
    $staged = Get-ChildItem -LiteralPath $runtimeStage -Filter $pattern -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if (-not $staged) {
        Fail "required FFmpeg DLL is missing from the package: $pattern"
    }

    $source = Get-ChildItem -LiteralPath $ffmpegBin -Filter $pattern -File -ErrorAction SilentlyContinue |
        Select-Object -First 1
    if (-not $source) {
        Fail "verified FFmpeg DLL is missing from $ffmpegBin`: $pattern"
    }
    if ((Get-FileHash -LiteralPath $staged.FullName -Algorithm SHA256).Hash -ne
        (Get-FileHash -LiteralPath $source.FullName -Algorithm SHA256).Hash) {
        Fail "FFmpeg DLL in the package does not match the verified LGPL distribution: $($staged.Name)"
    }
}

$ffmpegLike = Get-ChildItem -LiteralPath $runtimeStage -File |
    Where-Object { $_.Name -match '^(avcodec|avutil|swresample|avdevice|avfilter|avformat|swscale)-.*\.dll$' }
$unexpected = $ffmpegLike |
    Where-Object { $_.Name -notmatch '^(avcodec|avutil|swresample)-\d+\.dll$' }
if ($unexpected) {
    Fail "unexpected FFmpeg DLLs in the package: $($unexpected.Name -join ', '). Only avcodec, avutil and swresample may ship."
}
$ffmpegTools = Get-ChildItem -LiteralPath $runtimeStage -File |
    Where-Object { $_.Name -in @('ffmpeg.exe', 'ffplay.exe', 'ffprobe.exe') }
if ($ffmpegTools) {
    Fail "FFmpeg command-line tools must not be shipped: $($ffmpegTools.Name -join ', ')"
}

Write-Host 'Adding third-party license bundle...' -ForegroundColor Cyan
$licensesDir = Join-Path $stage 'LICENSES'
New-Item -ItemType Directory -Force -Path $licensesDir | Out-Null

$licenseFiles = @(
    @{ Source = Join-Path $root 'LICENSE';                                Name = 'AGPL-3.0.txt' },
    @{ Source = Join-Path $root 'native\third_party\freerdp\LICENSE';    Name = 'FreeRDP-LICENSE.txt' },
    @{ Source = Join-Path $root 'native\third_party\openssl\LICENSE.txt'; Name = 'OpenSSL-LICENSE.txt' },
    @{ Source = Join-Path $root 'native\third_party\zlib\LICENSE';        Name = 'zlib-LICENSE.txt' },
    @{ Source = Join-Path $root 'native\third_party\ffmpeg\LICENSE.txt';  Name = 'FFmpeg-LICENSE.txt' }
)
foreach ($license in $licenseFiles) {
    if (-not (Test-Path -LiteralPath $license.Source)) {
        Fail "Third-party license file was not found: $($license.Source)"
    }
    Copy-Item -LiteralPath $license.Source -Destination (Join-Path $licensesDir $license.Name) -Force
}

$thirdPartyNotices = @'
RabbitRDP third-party notices
=============================

RabbitRDP includes the following third-party components. Full license texts
are in the LICENSES directory next to this file.

FreeRDP 3.34.1
  Copyright (C) FreeRDP contributors
  License: Apache License 2.0
  Source: https://github.com/FreeRDP/FreeRDP
  File: FreeRDP-LICENSE.txt

OpenSSL 3.5.4
  Copyright (C) The OpenSSL Project Authors
  License: Apache License 2.0
  Source: https://github.com/openssl/openssl
  File: OpenSSL-LICENSE.txt

zlib 1.3.x
  Copyright (C) Jean-loup Gailly and Mark Adler
  License: zlib License
  Source: https://github.com/madler/zlib
  File: zlib-LICENSE.txt

FFmpeg 9.1 (n9.1-7-gb19b76de55)
  Copyright (C) FFmpeg developers
  License: GNU Lesser General Public License v3 (LGPL-3.0)
  Source: https://github.com/FFmpeg/FFmpeg
  File: FFmpeg-LICENSE.txt
  FFmpeg is linked as shared libraries (avcodec, avutil, swresample).
  See FFmpeg-SOURCE.txt for the corresponding source offer.

Microsoft Visual C++ Runtime
  The package includes Microsoft Visual C++ runtime DLLs (msvcp140*.dll,
  vcruntime140*.dll, concrt140.dll). Their use is governed by the Microsoft
  Visual Studio redistributable license.

Notes
-----
The LGPL license for FFmpeg covers copyright permissions only. It does not
grant patent licenses for codecs such as H.264/AVC. Patent licensing for
H.264/AVC is a separate matter and may require a license from the relevant
patent holders depending on the jurisdiction and use.
'@
Write-Utf8NoBom (Join-Path $licensesDir 'THIRD-PARTY-NOTICES.txt') $thirdPartyNotices

$ffmpegSource = @'
FFmpeg corresponding source code
================================

This package includes the following FFmpeg shared libraries:

  avcodec-63.dll
  avutil-61.dll
  swresample-7.dll

They were built from FFmpeg source revision
b19b76de5528db185d0887a931957afbb16d3194 (version string:
n9.1-7-gb19b76de55) with the FFmpeg-Builds win64-lgpl-shared configuration.

Source code
-----------
The complete corresponding source code for FFmpeg is available from:

  https://github.com/FFmpeg/FFmpeg/commit/b19b76de5528db185d0887a931957afbb16d3194
  https://github.com/FFmpeg/FFmpeg/archive/b19b76de5528db185d0887a931957afbb16d3194.tar.gz

The build scripts and configuration used for this binary distribution are
available from:

  https://github.com/FFmpeg-Builds/FFmpeg-Builds
  (release asset: ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip)

No changes were made to the FFmpeg source code.

Written offer
-------------
For at least three years from the date this package was distributed, the
distributor will provide, on request, the complete corresponding source code
for the LGPL-covered FFmpeg components, including the exact source revision
and the scripts needed to reproduce the binaries. Requests may be sent to
sales@marikun.ru

FFmpeg is licensed under the GNU Lesser General Public License, version 3.
The full license text is in FFmpeg-LICENSE.txt.
'@
Write-Utf8NoBom (Join-Path $licensesDir 'FFmpeg-SOURCE.txt') $ffmpegSource

# AGPL source offer and third-party notices live next to the app.
foreach ($doc in @('LICENSE', 'THIRD_PARTY_LICENSES.md', 'SOURCE.md')) {
    $source = Join-Path $root $doc
    if (-not (Test-Path -LiteralPath $source)) {
        Fail "Required license/source document is missing: $doc"
    }
    if ($doc -eq 'LICENSE') {
        Copy-Item -LiteralPath $source -Destination (Join-Path $stage 'LICENSE') -Force
    } else {
        Copy-Item -LiteralPath $source -Destination (Join-Path $stage $doc) -Force
    }
}

# Guarantee the template and tray icon are present.
$configExample = Join-Path $root 'rabbitrdp\config.example.json'
$wpfIcon = Join-Path $root 'rabbitrdp\app.ico'
foreach ($file in @($configExample, $wpfIcon)) {
    if (-not (Test-Path -LiteralPath $file)) {
        Fail "Required file was not found: $file"
    }
}

Copy-Item -LiteralPath $configExample `
          -Destination (Join-Path $stage 'config.example.json') -Force
Copy-Item -LiteralPath $wpfIcon -Destination (Join-Path $stage 'app.ico') -Force

# Never ship real credentials.
$config = Join-Path $stage 'config.json'
if (Test-Path -LiteralPath $config) {
    Remove-Item -LiteralPath $config -Force
}

# PDBs are build-only and are not part of the release package.
Remove-Item -Path (Join-Path $stage '*.pdb') -Force -ErrorAction SilentlyContinue

# Never ship credentials, agent instructions, logs or private keys.
Write-Host 'Checking the package for secrets...' -ForegroundColor Cyan
$forbidden = @('config.json', '*.log', '.env', 'AGENTS*.md', '*.pem', '*.pfx', '*.snk')
$leaks = Get-ChildItem -LiteralPath $stage -Recurse -File |
    Where-Object {
        $name = $_.Name
        $forbidden | Where-Object { $name -like $_ } | Select-Object -First 1
    }
if ($leaks) {
    Fail "forbidden files in the package: $($leaks.Name -join ', ')"
}

# Informational download checksum. The app does not verify it at startup.
Write-Host 'Writing SHA256SUMS...' -ForegroundColor Cyan
$sums = Get-ChildItem -LiteralPath $stage -File -Recurse |
    Where-Object { $_.Name -ne 'SHA256SUMS' } |
    Sort-Object FullName |
    ForEach-Object {
        $relative = $_.FullName.Substring($stage.Length + 1).Replace('\', '/')
        $hash = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        "$hash  $relative"
    }
Write-Utf8NoBom (Join-Path $stage 'SHA256SUMS') (($sums -join "`n") + "`n")

Write-Host 'Creating zip...' -ForegroundColor Cyan
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory(
    $stage,
    $zipPath,
    [System.IO.Compression.CompressionLevel]::Optimal,
    $false
)

# AGPL corresponding source: exactly the tracked files. Local configs, agent
# instructions, IDE files, build outputs and the fetched third-party trees are
# untracked and therefore never leak into the archive; third-party source links
# are in THIRD_PARTY_LICENSES.md and SOURCE.md.
Write-Host 'Creating source archive...' -ForegroundColor Cyan
$sourceStage = Join-Path $env:TEMP "rabbitrdp-src-$([guid]::NewGuid().ToString('N'))"
$sourceZip = Join-Path $dist "$packageName-source.zip"
if (Test-Path -LiteralPath $sourceZip) {
    Remove-Item -LiteralPath $sourceZip -Force
}
New-Item -ItemType Directory -Force -Path $sourceStage | Out-Null

$tracked = @(git -C $root ls-files)
if ($LASTEXITCODE -ne 0) {
    Fail 'git ls-files failed; the source archive must be built from a git work tree.'
}
foreach ($relative in $tracked) {
    $source = Join-Path $root $relative
    if (-not (Test-Path -LiteralPath $source)) { continue }
    $destination = Join-Path $sourceStage $relative
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $destination) | Out-Null
    Copy-Item -LiteralPath $source -Destination $destination -Force
}

# Make the source archive itself contain the license bundle.
$sourceLicenses = Join-Path $sourceStage 'LICENSES'
New-Item -ItemType Directory -Force -Path $sourceLicenses | Out-Null
Copy-Item -LiteralPath (Join-Path $root 'LICENSE') -Destination (Join-Path $sourceLicenses 'AGPL-3.0.txt') -Force

Compress-Archive -Path (Join-Path $sourceStage '*') -DestinationPath $sourceZip -CompressionLevel Optimal
Remove-Item -LiteralPath $sourceStage -Recurse -Force -ErrorAction SilentlyContinue

$sizeMb = [Math]::Round((Get-Item -LiteralPath $zipPath).Length / 1MB, 1)
$sourceSizeMb = [Math]::Round((Get-Item -LiteralPath $sourceZip).Length / 1MB, 1)
Write-Host ''
Write-Host "Release package: $zipPath" -ForegroundColor Green
Write-Host "Source archive:  $sourceZip" -ForegroundColor Green
Write-Host "Version: $Version, binary: $sizeMb MB, source: $sourceSizeMb MB" -ForegroundColor Green
