<#
.SYNOPSIS
  Creates Start Menu and Desktop shortcuts for RabbitRDP on Windows.

.DESCRIPTION
  Points the shortcuts at RabbitRDP.Avalonia.exe (default) or RabbitRDP.exe
  (-Wpf) and uses the executable icon. The app folder may be passed explicitly;
  otherwise the script looks in the current folder, dist\RabbitRDP-* and
  publish\avalonia-win.

.PARAMETER AppDir
  Folder that contains RabbitRDP.Avalonia.exe (or RabbitRDP.exe).

.PARAMETER Wpf
  Create shortcuts for the WPF client instead of Avalonia.

.PARAMETER Remove
  Remove previously created shortcuts.

.EXAMPLE
  powershell -File tools\install-shortcut.ps1 -AppDir .\dist\RabbitRDP-0.25.0

.EXAMPLE
  powershell -File tools\install-shortcut.ps1 -Wpf -Remove
#>
[CmdletBinding()]
param(
    [string]$AppDir,
    [switch]$Wpf,
    [switch]$Remove
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exeName = if ($Wpf) { 'RabbitRDP.exe' } else { 'RabbitRDP.Avalonia.exe' }

$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'RabbitRDP.lnk'
$desktop = Join-Path ([Environment]::GetFolderPath('Desktop')) 'RabbitRDP.lnk'

if ($Remove) {
    foreach ($path in @($startMenu, $desktop)) {
        if (Test-Path -LiteralPath $path) {
            Remove-Item -LiteralPath $path -Force
            Write-Host "removed $path"
        }
    }
    return
}

if ([string]::IsNullOrWhiteSpace($AppDir)) {
    $candidates = @($PWD.Path, (Join-Path $root 'publish\avalonia-win'))
    $candidates += Get-ChildItem -LiteralPath (Join-Path $root 'dist') -Directory -Filter 'RabbitRDP-*' `
        -ErrorAction SilentlyContinue | Sort-Object Name -Descending | Select-Object -ExpandProperty FullName
    foreach ($candidate in $candidates) {
        if ($candidate -and (Test-Path -LiteralPath (Join-Path $candidate $exeName))) {
            $AppDir = $candidate
            break
        }
    }
}

if ([string]::IsNullOrWhiteSpace($AppDir)) {
    throw "Pass -AppDir with the folder containing $exeName."
}

$AppDir = (Resolve-Path -LiteralPath $AppDir).Path
$target = Join-Path $AppDir $exeName
if (-not (Test-Path -LiteralPath $target)) {
    throw "$exeName was not found in $AppDir."
}

$shell = New-Object -ComObject WScript.Shell
foreach ($path in @($startMenu, $desktop)) {
    $shortcut = $shell.CreateShortcut($path)
    $shortcut.TargetPath = $target
    $shortcut.WorkingDirectory = $AppDir
    $icon = Join-Path $AppDir 'app.ico'
    $shortcut.IconLocation = if (Test-Path -LiteralPath $icon) { "$icon,0" } else { "$target,0" }
    $shortcut.Description = 'RabbitRDP — every remote monitor in its own window'
    $shortcut.Save()
    Write-Host "created $path"
}

$shell = $null
