# Builds the native shim against the source-built FreeRDP in native\out\deps.
param(
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$outRoot = Join-Path $PSScriptRoot "out"
$buildDir = Join-Path $outRoot "build\x64\$Configuration"
$depsPrefix = Join-Path $outRoot "deps"
$ffmpegPrefix = Join-Path $PSScriptRoot "third_party\ffmpeg"

$cmake = "C:\Program Files\CMake\bin\cmake.exe"
if (-not (Test-Path $cmake)) { throw "cmake not found" }

$ninja = Get-Command ninja -ErrorAction SilentlyContinue
if ($ninja) { $ninja = $ninja.Source } else {
    $ninja = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" -Recurse -Filter ninja.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ninja -or -not (Test-Path $ninja)) { throw "ninja not found" }

$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
if (-not $vsPath) { $vsPath = "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools" }
$vsDevCmd = Join-Path $vsPath "Common7\Tools\VsDevCmd.bat"
if (-not (Test-Path $vsDevCmd)) { throw "VsDevCmd not found at $vsDevCmd" }

if (-not (Test-Path (Join-Path $depsPrefix "freerdp"))) {
    throw "FreeRDP is not built in $depsPrefix. Run: powershell -File native\deps.ps1; powershell -File native\freerdp2.ps1"
}

New-Item -ItemType Directory -Force -Path $buildDir | Out-Null

$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('@echo off') | Out-Null
$lines.Add("call `"$vsDevCmd`" -arch=amd64 -no_logo") | Out-Null
$lines.Add("`"$cmake`" -S `"$PSScriptRoot`" -B `"$buildDir`" -G Ninja ^") | Out-Null
$lines.Add("  -DCMAKE_MAKE_PROGRAM=`"$ninja`" ^") | Out-Null
$lines.Add("  -DCMAKE_C_COMPILER=cl.exe ^") | Out-Null
$lines.Add("  -DCMAKE_BUILD_TYPE=$Configuration ^") | Out-Null
$lines.Add("  -DCMAKE_PREFIX_PATH=`"$depsPrefix\freerdp;$depsPrefix\zlib;$depsPrefix\openssl`" ^") | Out-Null
$lines.Add("  -DSRDP_DEPS_DIR=`"$depsPrefix`" ^") | Out-Null
$lines.Add("  || exit /b 1") | Out-Null
$lines.Add("`"$cmake`" --build `"$buildDir`" --config $Configuration || exit /b 1") | Out-Null

# extra runtime dlls (openssl/zlib built outside cmake, not always in TARGET_RUNTIME_DLLS)
$lines.Add("copy /y `"$depsPrefix\openssl\bin\*.dll`" `"$buildDir`" >nul") | Out-Null
$lines.Add("copy /y `"$depsPrefix\zlib\*.dll`" `"$buildDir`" >nul") | Out-Null
$lines.Add("copy /y `"$depsPrefix\freerdp\bin\*.dll`" `"$buildDir`" >nul") | Out-Null
if (Test-Path (Join-Path $ffmpegPrefix "bin")) {
    # FreeRDP imports only these three libraries. Keep the build dir free of
    # avdevice/avfilter/avformat/swscale (they add ~130 MB for no benefit).
    $lines.Add("copy /y `"$ffmpegPrefix\bin\avcodec-*.dll`" `"$buildDir`" >nul") | Out-Null
    $lines.Add("copy /y `"$ffmpegPrefix\bin\avutil-*.dll`" `"$buildDir`" >nul") | Out-Null
    $lines.Add("copy /y `"$ffmpegPrefix\bin\swresample-*.dll`" `"$buildDir`" >nul") | Out-Null
}

$batch = Join-Path $buildDir "build-shim.cmd"
[System.IO.File]::WriteAllLines($batch, $lines)

Write-Host "Running: $batch"
cmd /c $batch
if ($LASTEXITCODE -ne 0) { throw "shim build failed (see output above)" }

# CMake may copy every FFmpeg runtime dependency it discovers. Keep only the
# libraries FreeRDP actually imports, and make sure all of them are present.
$ffmpegRuntime = @('avcodec-*.dll', 'avutil-*.dll', 'swresample-*.dll')
if (Test-Path (Join-Path $ffmpegPrefix "bin")) {
    foreach ($pattern in $ffmpegRuntime) {
        if (-not (Get-ChildItem -LiteralPath $buildDir -Filter $pattern -File -ErrorAction SilentlyContinue)) {
            throw "required FFmpeg DLL is missing from $buildDir`: $pattern"
        }
    }
}
foreach ($pattern in @('avdevice-*.dll', 'avfilter-*.dll', 'avformat-*.dll', 'swscale-*.dll')) {
    Get-ChildItem -LiteralPath $buildDir -Filter $pattern -File -ErrorAction SilentlyContinue |
        Remove-Item -Force
}

Write-Host "`nOK: $(Join-Path $buildDir 'superrdp_shim.dll')"
