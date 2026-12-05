#Requires -Version 5.1
<#
.SYNOPSIS
    Starts the RabbitRDP license server with the production signing key.

.DESCRIPTION
    Runs server/RabbitRDP.LicenseServer in the Production environment and sets
    every environment variable the server requires:

        ASPNETCORE_ENVIRONMENT / DOTNET_ENVIRONMENT   Production
        ASPNETCORE_URLS                               listen address
        LicenseServer__DatabasePath                   SQLite file
        LicenseServer__SigningKeyPath                 private ECDSA P-256 key (PEM)
        LicenseServer__SigningKeyId                   kid embedded in the client
        LicenseServer__PublicBaseUrl                   https://lic.rabbitrdp.ru
        SUPERRDP_SIGNING_KEY_PATH / SUPERRDP_SIGNING_KID
        SUPERRDP_ADMIN_TOKEN / SUPERRDP_WEBHOOK_SECRET

    Production has no development fallbacks, so a missing secret is a startup
    error. When a secret is neither passed nor present in the environment, the
    script falls back to the development value and prints a warning; a real
    deployment must set its own secrets.

    The script builds Release and runs the server without a launch profile so
    launchSettings.json cannot switch the environment back to Development.
    Previous environment values are restored when the server stops.

.PARAMETER SigningKeyPath
    Private signing key (PEM, P-256). Default: server/data/signing-key.pem.
    Relative paths are resolved against the repository root.

.PARAMETER SigningKeyId
    Key id that matches LicensePublicKeys in the client. Default: k2026a.

.PARAMETER DatabasePath
    SQLite database file. Default: server/data/license-server.db.

.PARAMETER Urls
    Listen address. Default: http://127.0.0.1:5180.

.PARAMETER PublicBaseUrl
    Public HTTPS API address behind the reverse proxy.
    Default: https://lic.rabbitrdp.ru.

.PARAMETER AdminToken
    Bearer token for /v1/admin and /admin. Default: SUPERRDP_ADMIN_TOKEN or the
    development value (with a warning).

.PARAMETER WebhookSecret
    HMAC secret for the payment webhook. Default: SUPERRDP_WEBHOOK_SECRET or the
    development value (with a warning).

.PARAMETER Configuration
    Build configuration: Release (default) or Debug.

.PARAMETER NoBuild
    Skip dotnet build and run the existing binaries.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File .\start-server.ps1

.EXAMPLE
    .\start-server.ps1 -Urls http://0.0.0.0:5180 -AdminToken 'change-me'

.EXAMPLE
    .\start-server.ps1 -SigningKeyPath .\signing-key.pem -NoBuild

.EXAMPLE
    .\start-server.ps1 -AdminToken $env:MY_ADMIN_TOKEN
#>
[CmdletBinding()]
param(
    [string]$SigningKeyPath = 'server\data\signing-key.pem',
    [string]$SigningKeyId = 'k2026a',
    [string]$DatabasePath = 'server\data\license-server.db',
    [string]$Urls = 'http://127.0.0.1:5180',
    [string]$PublicBaseUrl = 'https://lic.rabbitrdp.ru',
    [string]$AdminToken = $env:SUPERRDP_ADMIN_TOKEN,
    [string]$WebhookSecret = $env:SUPERRDP_WEBHOOK_SECRET,
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$NoBuild
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$serverDir = Join-Path $root 'server\RabbitRDP.LicenseServer'
$projectPath = Join-Path $serverDir 'RabbitRDP.LicenseServer.csproj'

function Resolve-FromRoot {
    param([Parameter(Mandatory = $true)][string]$Path)

    if ([System.IO.Path]::IsPathRooted($Path)) {
        return [System.IO.Path]::GetFullPath($Path)
    }

    return [System.IO.Path]::GetFullPath((Join-Path $root $Path))
}

$keyPath = Resolve-FromRoot $SigningKeyPath
$dbPath = Resolve-FromRoot $DatabasePath

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw 'dotnet was not found in PATH. Install the .NET 8 SDK/runtime first.'
}
if (-not (Test-Path -LiteralPath $projectPath -PathType Leaf)) {
    throw "License server project not found: $projectPath"
}
if (-not (Test-Path -LiteralPath $keyPath -PathType Leaf)) {
    throw "Signing key not found: $keyPath. Place the production key there or pass -SigningKeyPath."
}

$keyText = [System.IO.File]::ReadAllText($keyPath)
if ([string]::IsNullOrWhiteSpace($keyText) -or $keyText -notmatch 'PRIVATE KEY') {
    throw "File '$keyPath' is not a PEM private key."
}

$dbDirectory = [System.IO.Path]::GetDirectoryName($dbPath)
if (-not (Test-Path -LiteralPath $dbDirectory)) {
    New-Item -ItemType Directory -Path $dbDirectory -Force | Out-Null
}

$developmentAdminToken = 'superrdp-development-admin'
$developmentWebhookSecret = 'superrdp-development-webhook'

if ([string]::IsNullOrWhiteSpace($AdminToken)) {
    $AdminToken = $developmentAdminToken
    Write-Warning ('SUPERRDP_ADMIN_TOKEN is not set; using the well-known development token. ' +
        'Anyone on the network can open /admin until you set a real one.')
}
if ([string]::IsNullOrWhiteSpace($WebhookSecret)) {
    $WebhookSecret = $developmentWebhookSecret
    Write-Warning ('SUPERRDP_WEBHOOK_SECRET is not set; using the development secret. ' +
        'Payment webhook signatures will not be unique to this deployment.')
}

$environmentVariables = @(
    'ASPNETCORE_ENVIRONMENT',
    'DOTNET_ENVIRONMENT',
    'ASPNETCORE_URLS',
    'LicenseServer__DatabasePath',
    'LicenseServer__SigningKeyPath',
    'LicenseServer__SigningKeyId',
    'LicenseServer__PublicBaseUrl',
    'SUPERRDP_SIGNING_KEY_PATH',
    'SUPERRDP_SIGNING_KID',
    'SUPERRDP_ADMIN_TOKEN',
    'SUPERRDP_WEBHOOK_SECRET'
)

$previousValues = @{}
foreach ($name in $environmentVariables) {
    $previousValues[$name] = [Environment]::GetEnvironmentVariable($name, 'Process')
}

$newValues = @{
    'ASPNETCORE_ENVIRONMENT'       = 'Production'
    'DOTNET_ENVIRONMENT'           = 'Production'
    'ASPNETCORE_URLS'              = $Urls
    'LicenseServer__DatabasePath'  = $dbPath
    'LicenseServer__SigningKeyPath' = $keyPath
    'LicenseServer__SigningKeyId'  = $SigningKeyId
    'LicenseServer__PublicBaseUrl' = $PublicBaseUrl
    'SUPERRDP_SIGNING_KEY_PATH'    = $keyPath
    'SUPERRDP_SIGNING_KID'         = $SigningKeyId
    'SUPERRDP_ADMIN_TOKEN'         = $AdminToken
    'SUPERRDP_WEBHOOK_SECRET'      = $WebhookSecret
}

foreach ($name in $newValues.Keys) {
    [Environment]::SetEnvironmentVariable($name, $newValues[$name], 'Process')
}

$baseUrl = ($Urls -split ';')[0].Trim().TrimEnd('/')

Write-Host 'RabbitRDP license server'
Write-Host "  Environment : Production"
Write-Host "  Key          : $keyPath (kid=$SigningKeyId)"
Write-Host "  Database     : $dbPath"
Write-Host "  Listen       : $Urls"
Write-Host "  Public API   : $PublicBaseUrl"
Write-Host "  Health       : $PublicBaseUrl/health (local: $baseUrl/health)"
Write-Host "  Admin panel  : $PublicBaseUrl/admin (local: $baseUrl/admin)"
Write-Host "  Admin token  : $AdminToken"
Write-Host ''

$exitCode = 0
Push-Location -LiteralPath $serverDir
try {
    if (-not $NoBuild) {
        Write-Host "Building $projectPath ($Configuration)..."
        & dotnet build $projectPath -c $Configuration
        if ($LASTEXITCODE -ne 0) {
            throw "dotnet build failed with exit code $LASTEXITCODE."
        }
    }

    Write-Host 'Starting license server (Ctrl+C to stop)...'
    & dotnet run --project $projectPath -c $Configuration --no-build --no-launch-profile
    $exitCode = $LASTEXITCODE
}
finally {
    Pop-Location
    foreach ($name in $environmentVariables) {
        [Environment]::SetEnvironmentVariable($name, $previousValues[$name], 'Process')
    }
}

if ($exitCode -ne 0) {
    exit $exitCode
}
