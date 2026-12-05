#Requires -Version 5.1
<#
.SYNOPSIS
    Fails when the public RabbitRDP surfaces name the third-party RDP engine.

.DESCRIPTION
    Scans app, site and documentation sources for the engine name. Legal
    attribution and unavoidable build/API identifiers are allowlisted.
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot

$roots = @('rabbitrdp', 'Licensing', 'server', 'tests', 'tools', 'web', 'web2')
$extensions = @('*.cs', '*.xaml', '*.md', '*.json', '*.ts', '*.tsx', '*.mjs', '*.html', '*.ps1')

$exclude = @(
    '\\bin\\', '\\obj\\', '\\dist\\', '\\node_modules\\', '\\.git\\',
    '\\native\\third_party\\', '\\native\\out\\', '\\openspec\\',
    '\\tools\\build-release\.ps1$', '\\tools\\check-branding\.ps1$'
)

$files = foreach ($dir in $roots) {
    $path = Join-Path $root $dir
    if (-not (Test-Path -LiteralPath $path)) { continue }
    Get-ChildItem -LiteralPath $path -Recurse -File -Include $extensions
}

$hits = $files |
    Where-Object {
        $relative = $_.FullName.Substring($root.Length + 1)
        if ($_.Name -in @('build-release.ps1', 'check-branding.ps1')) { return $false }
        $blocked = $false
        foreach ($pattern in $exclude) {
            if ($relative -match $pattern) { $blocked = $true; break }
        }
        -not $blocked
    } |
    Select-String -Pattern 'FreeRDP|freerdp' -CaseSensitive:$false |
    Where-Object {
        $_.Line -notmatch 'freerdp2\.ps1' -and
        $_.Line -notmatch 'native[\\/]third_party' -and
        $_.Line -notmatch 'native\\out\\deps\\freerdp'
    }

if ($hits) {
    $hits | ForEach-Object {
        Write-Host ("{0}:{1}: {2}" -f $_.Path.Substring($root.Length + 1), $_.LineNumber, $_.Line.Trim()) -ForegroundColor Red
    }
    throw "Engine branding was found in public sources ($($hits.Count) hit(s))."
}

Write-Host 'No engine branding in public RabbitRDP sources.' -ForegroundColor Green
