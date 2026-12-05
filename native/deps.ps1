# Builds OpenSSL (no-asm) and zlib from the vendored sources into native\out\deps.
param(
    [string]$Configuration = "Release"
)
$ErrorActionPreference = "Stop"

$thirdParty = Join-Path $PSScriptRoot "third_party"
$outRoot = Join-Path $PSScriptRoot "out"
$depsDir = Join-Path $outRoot "deps"
New-Item -ItemType Directory -Force -Path $depsDir | Out-Null

# MSVC environment
$vswhere = "${env:ProgramFiles(x86)}\Microsoft Visual Studio\Installer\vswhere.exe"
if (-not (Test-Path $vswhere)) { throw "vswhere not found: install Visual Studio Build Tools" }
$vsPath = & $vswhere -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath | Select-Object -First 1
$vsDevCmd = Join-Path $vsPath "Common7\Tools\VsDevCmd.bat"
$envOut = cmd /c "`"$vsDevCmd`" -arch=amd64 -no_logo && set" 2>&1
foreach ($line in $envOut) {
    if ($line -match "^([^=]+)=(.*)$") {
        Set-Item -Path "Env:\$($Matches[1])" -Value $Matches[2] -ErrorAction SilentlyContinue
    }
}

# Perl (StrawberryPerl, needed by OpenSSL Configure)
$perl = Get-ChildItem "$env:ProgramFiles\Strawberry\perl\bin\perl.exe" -ErrorAction SilentlyContinue
if (-not $perl) { $perl = Get-ChildItem "C:\Strawberry\perl\bin\perl.exe" -ErrorAction SilentlyContinue }
if (-not $perl) { throw "perl not found (StrawberryPerl)" }
Write-Host "perl: $($perl.FullName)"

# ninja (winget installs need a fresh PATH)
$ninja = Get-Command ninja -ErrorAction SilentlyContinue
if (-not $ninja) {
    $ninja = Get-ChildItem "$env:LOCALAPPDATA\Microsoft\WinGet\Packages" -Recurse -Filter ninja.exe -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
}
if (-not $ninja) { throw "ninja not found" }
$cmake = "C:\Program Files\CMake\bin\cmake.exe"
if (-not (Test-Path $cmake)) { throw "cmake not found" }

# ------------------------------------------------------------------ zlib
$zlibSrc = Join-Path $thirdParty "zlib"
if (-not (Test-Path (Join-Path $zlibSrc "CMakeLists.txt"))) {
    throw "zlib sources not found at $zlibSrc (expected the vendored copy in native\third_party)"
}
$zlibBuild = Join-Path $depsDir "zlib"
New-Item -ItemType Directory -Force -Path $zlibBuild | Out-Null
& $cmake -S $zlibSrc -B $zlibBuild -G Ninja `
    "-DCMAKE_MAKE_PROGRAM=$ninja" "-DCMAKE_C_COMPILER=cl.exe" `
    "-DCMAKE_BUILD_TYPE=$Configuration" "-DCMAKE_INSTALL_PREFIX=$zlibBuild" "-DBUILD_SHARED_LIBS=ON"
& $cmake --build $zlibBuild --target install
if ($LASTEXITCODE -ne 0) { throw "zlib build failed" }
Write-Host "zlib OK"

# ------------------------------------------------------------------ OpenSSL
# OpenSSL's nmake build expects to run inside the source tree, so build in a
# copy under native\out\src and keep the vendored tree pristine.
$osslSrc = Join-Path $thirdParty "openssl"
if (-not (Test-Path (Join-Path $osslSrc "Configure"))) {
    throw "OpenSSL sources not found at $osslSrc (expected the vendored copy in native\third_party)"
}
$osslWork = Join-Path $outRoot "src\openssl"
$osslBuild = Join-Path $depsDir "openssl"
if (-not (Test-Path (Join-Path $osslWork "Configure"))) {
    Write-Host "copying OpenSSL sources to $osslWork"
    New-Item -ItemType Directory -Force -Path $osslWork | Out-Null
    Copy-Item (Join-Path $osslSrc "*") $osslWork -Recurse -Force
}
New-Item -ItemType Directory -Force -Path $osslBuild | Out-Null
Push-Location $osslWork
try {
    & $perl.FullName (Join-Path $osslWork "Configure") VC-WIN64A no-asm no-tests "--prefix=$osslBuild" "--openssldir=$osslBuild"
    if ($LASTEXITCODE -ne 0) { throw "openssl Configure failed" }
    & nmake
    if ($LASTEXITCODE -ne 0) { throw "openssl nmake failed" }
    & nmake install_sw install_ssldirs
    if ($LASTEXITCODE -ne 0) { throw "openssl install failed" }
} finally { Pop-Location }
Write-Host "OpenSSL OK"

Write-Host "`nDeps OK: $depsDir"
