# Downloads the FFmpeg shared build required by the RDP engine into native\third_party\ffmpeg.
#
# The build must be LGPL-only: the RDP engine is distributed with RabbitRDP under a
# proprietary license, so GPL/nonfree code (x264, x265, etc.) must never enter
# the package. This script verifies both the license text and the build flags.
param(
    [string]$Url = 'https://github.com/FFmpeg-Builds/FFmpeg-Builds/releases/download/latest/ffmpeg-n9.1-latest-win64-lgpl-shared-9.1.zip',
    [string]$Sha256 = '50F54CB70DE449EA16C1FEB38667D5936481902A54D0CAD509A127EC60E80CAF',
    [switch]$Force
)
$ErrorActionPreference = "Stop"

$dest = Join-Path $PSScriptRoot "third_party\ffmpeg"
$forbiddenFlags = @(
    '--enable-gpl',
    '--enable-nonfree',
    '--enable-libx264',
    '--enable-libx265'
)

function Test-FFmpegDistribution([string]$root) {
    $licensePath = Join-Path $root 'LICENSE.txt'
    if (-not (Test-Path -LiteralPath $licensePath)) {
        throw "LICENSE.txt is missing from $root"
    }

    $license = Get-Content -LiteralPath $licensePath -Raw
    if ($license -notmatch 'GNU LESSER GENERAL PUBLIC LICENSE') {
        throw "FFmpeg LICENSE.txt does not contain the GNU Lesser General Public License"
    }

    $ffmpeg = Join-Path $root 'bin\ffmpeg.exe'
    if (-not (Test-Path -LiteralPath $ffmpeg)) {
        throw "ffmpeg.exe is missing from $root\bin"
    }

    $versionText = & $ffmpeg -version 2>&1 | Out-String
    if ($LASTEXITCODE -ne 0) {
        throw "ffmpeg -version failed with exit code $LASTEXITCODE"
    }

    $bad = @()
    foreach ($flag in $forbiddenFlags) {
        if ($versionText -match "(?<!\S)$([regex]::Escape($flag))(?!\S)") {
            $bad += $flag
        }
    }
    if ($bad.Count -gt 0) {
        throw "FFmpeg build is not LGPL-clean (found: $($bad -join ', '))"
    }
}

if (Test-Path -LiteralPath $dest) {
    if (-not $Force) {
        try {
            Test-FFmpegDistribution $dest
        }
        catch {
            throw "existing FFmpeg at $dest is not usable: $($_.Exception.Message). Re-run with -Force to replace it."
        }
        Write-Host "FFmpeg already present: $dest"
        return
    }
}

$zip = Join-Path $env:TEMP 'ffmpeg-n9.1-lgpl-shared.zip'
Write-Host "Downloading $Url"
Invoke-WebRequest -Uri $Url -OutFile $zip -UseBasicParsing

$hash = (Get-FileHash $zip -Algorithm SHA256).Hash
if ($hash -ne $Sha256.ToUpperInvariant()) {
    Remove-Item $zip -Force
    throw "SHA-256 mismatch: got $hash, expected $Sha256"
}

$staging = Join-Path $env:TEMP "ffmpeg-unpack-$([guid]::NewGuid().ToString('N'))"
Expand-Archive -LiteralPath $zip -DestinationPath $staging -Force
$inner = Get-ChildItem $staging -Directory | Select-Object -First 1
if (-not $inner) { throw "unexpected archive layout in $zip" }

try {
    Test-FFmpegDistribution $inner.FullName
}
catch {
    Remove-Item $staging -Recurse -Force -ErrorAction SilentlyContinue
    Remove-Item $zip -Force -ErrorAction SilentlyContinue
    throw
}

# Replace the destination without ever recursing into a junction/symlink target.
if (Test-Path -LiteralPath $dest) {
    $existing = Get-Item -LiteralPath $dest -Force
    if ($existing.LinkType) {
        [System.IO.Directory]::Delete($dest, $false)
    }
    else {
        Remove-Item -LiteralPath $dest -Recurse -Force
    }
}
New-Item -ItemType Directory -Force (Split-Path $dest) | Out-Null
Move-Item $inner.FullName $dest

Remove-Item $staging -Recurse -Force
Remove-Item $zip -Force
Write-Host "FFmpeg OK: $dest"
