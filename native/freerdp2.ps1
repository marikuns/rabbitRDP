# Builds FreeRDP 3.34.x from the vendored sources into native\out\deps\freerdp.
param(
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$thirdParty = Join-Path $PSScriptRoot "third_party"
$depsDir = Join-Path $PSScriptRoot "out\deps"
$freerdpSrc = Join-Path $thirdParty "freerdp"
$ffmpegPrefix = Join-Path $thirdParty "ffmpeg"
$freerdpBuild = Join-Path $depsDir "freerdp-build"
$freerdpInstall = Join-Path $depsDir "freerdp"
$zlibPrefix = Join-Path $depsDir "zlib"
$osslPrefix = Join-Path $depsDir "openssl"

if (-not (Test-Path (Join-Path $freerdpSrc "CMakeLists.txt"))) {
    throw "FreeRDP sources not found at $freerdpSrc (expected the vendored copy in native\third_party)"
}
if (-not (Test-Path (Join-Path $ffmpegPrefix "bin"))) {
    throw "FFmpeg not found at $ffmpegPrefix. Run: powershell -File native\fetch-ffmpeg.ps1"
}
if (-not (Test-Path (Join-Path $zlibPrefix "include"))) {
    throw "zlib is not built. Run: powershell -File native\deps.ps1"
}
if (-not (Test-Path (Join-Path $osslPrefix "include"))) {
    throw "OpenSSL is not built. Run: powershell -File native\deps.ps1"
}

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
if (-not $vsPath) { $vsPath = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools" }
$vsDevCmd = Join-Path $vsPath "Common7\Tools\VsDevCmd.bat"

$ninja = Get-Command ninja -ErrorAction SilentlyContinue
if ($ninja) { $ninja = $ninja.Source } else {
    $ninja = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" -Recurse -Filter ninja.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ninja -or -not (Test-Path $ninja)) { throw "ninja not found" }
$cmake = "C:\Program Files\CMake\bin\cmake.exe"
if (-not (Test-Path $cmake)) { throw "cmake not found" }

New-Item -ItemType Directory -Force -Path $freerdpBuild | Out-Null

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('@echo off') | Out-Null
$lines.Add("call `"$vsDevCmd`" -arch=amd64 -no_logo") | Out-Null
$lines.Add("set OPENSSL_ROOT_DIR=$osslPrefix") | Out-Null
$lines.Add("set ZLIB_ROOT=$zlibPrefix") | Out-Null
$lines.Add("`"$cmake`" -S `"$freerdpSrc`" -B `"$freerdpBuild`" -G Ninja ^") | Out-Null
$lines.Add("  -DCMAKE_MAKE_PROGRAM=`"$ninja`" ^") | Out-Null
$lines.Add("  -DCMAKE_C_COMPILER=cl.exe ^") | Out-Null
$lines.Add("  -DCMAKE_BUILD_TYPE=$Configuration ^") | Out-Null
$lines.Add("  -DCMAKE_INSTALL_PREFIX=`"$freerdpInstall`" ^") | Out-Null
$lines.Add("  -DCMAKE_PREFIX_PATH=`"$ffmpegPrefix`" ^") | Out-Null
$lines.Add("  -DZLIB_ROOT=`"$zlibPrefix`" ^") | Out-Null
$lines.Add("  -DOPENSSL_ROOT_DIR=`"$osslPrefix`" ^") | Out-Null
$lines.Add("  -DWITH_SERVER=OFF -DWITH_SHADOW=OFF -DWITH_PROXY=OFF -DWITH_SAMPLE=OFF -DWITH_TESTS=OFF ^") | Out-Null
$lines.Add("  -DWITH_MANPAGES=OFF -DWITH_FFMPEG=ON -DWITH_SWSCALE=OFF -DWITH_OPENH264=OFF ^") | Out-Null
$lines.Add("  -DWITH_SMARTCARD_EMULATE=OFF -DWITH_WEBVIEW=OFF -DCHANNEL_URBDRC=OFF ^") | Out-Null
$lines.Add("  -DWITH_CLIENT_WINDOWS=OFF -DWITH_CLIENT_COMMON=ON ^") | Out-Null
$lines.Add("  -DWITH_WINPR_TOOLS=OFF -DWITH_KRB5=OFF -DWITH_GSSAPI=OFF -DWITH_RDPEUDP=ON ^") | Out-Null
$lines.Add("  -DWITH_VERBOSE_WINPR_ASSERT=OFF -DWITH_CLIENT_SDL=OFF ^") | Out-Null
$lines.Add("  || exit /b 1") | Out-Null
$lines.Add("`"$cmake`" --build `"$freerdpBuild`" || exit /b 1") | Out-Null
$lines.Add("`"$cmake`" --install `"$freerdpBuild`" --config $Configuration || exit /b 1") | Out-Null

$batch = Join-Path $depsDir "build-freerdp.cmd"
[System.IO.File]::WriteAllLines($batch, $lines)

Write-Host "Running: $batch"
cmd /c $batch
if ($LASTEXITCODE -ne 0) { throw "freerdp 3.34 build failed" }

Write-Host "`nFreeRDP 3.34 OK: $freerdpInstall"
