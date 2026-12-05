#Requires -Version 5.1
<#
.SYNOPSIS
  Diagnoses "mstsc hangs at Please wait" after an RDP session.

.DESCRIPTION
  Read-only by default. Checks Winlogon notification events (6000/6003/6005/6006),
  the TrustedInstaller (Windows Modules Installer) service/process, RDP sessions
  (quser), recent servicing errors and prints remediation steps.

  Run on the RDP server. Use -RestartTrustedInstaller (as Administrator) to try
  restarting the Windows Modules Installer service.

.PARAMETER Hours
  How far back to look in the event logs (default: 24).

.PARAMETER RestartTrustedInstaller
  Stop/kill and start the Windows Modules Installer service. Can interrupt
  Windows Update/servicing operations.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\check-rdp-logon-hang.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\check-rdp-logon-hang.ps1 -RestartTrustedInstaller
#>
[CmdletBinding()]
param(
    [int]$Hours = 24,
    [switch]$RestartTrustedInstaller
)

$ErrorActionPreference = 'Continue'

function Section([string]$title) {
    Write-Host ""
    Write-Host "=== $title ===" -ForegroundColor Cyan
}
function Ok([string]$message) { Write-Host "  [OK] $message" -ForegroundColor Green }
function Warn([string]$message) { Write-Host "  [!]  $message" -ForegroundColor Yellow }
function Bad([string]$message) { Write-Host "  [X]  $message" -ForegroundColor Red }

$principal = [Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()
$isAdmin = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
$since = (Get-Date).AddHours(-[Math]::Abs($Hours))

Section "Winlogon notification events (last $Hours h)"
$winlogonEvents = @()
try {
    $winlogonEvents = Get-WinEvent -FilterHashtable @{
        LogName = 'Application'
        StartTime = $since
    } -MaxEvents 3000 -ErrorAction Stop |
        Where-Object { $_.ProviderName -match 'Winlogon' -and $_.Id -in 6000, 6003, 6005, 6006 }
}
catch {
    Warn "Could not read the Application log: $($_.Exception.Message)"
}

if ($winlogonEvents.Count -eq 0) {
    Ok "No Winlogon notification events in the selected window."
}
else {
    $winlogonEvents |
        Sort-Object TimeCreated -Descending |
        Select-Object -First 20 |
        ForEach-Object {
            "{0:yyyy-MM-dd HH:mm:ss}  Id={1}  {2}" -f $_.TimeCreated, $_.Id, ($_.Message -replace '\s+', ' ')
        }

    if ($winlogonEvents | Where-Object Id -eq 6003) {
        Bad "Found Event 6003: a critical Winlogon notification subscriber was unavailable."
        Warn "If the message names <TrustedInstaller>, the Windows Modules Installer is stuck."
    }
    if ($winlogonEvents | Where-Object { $_.Id -in 6005, 6006 }) {
        Warn "Events 6005/6006 show how long a subscriber held CreateSession/Logoff; long values explain 'Please wait'."
    }
}

Section "TrustedInstaller (Windows Modules Installer)"
$trustedInstaller = Get-Service -Name TrustedInstaller -ErrorAction SilentlyContinue
if (-not $trustedInstaller) {
    Bad "Service 'TrustedInstaller' was not found."
}
else {
    "  Status: $($trustedInstaller.Status); StartType: $($trustedInstaller.StartType)"
    $process = Get-Process -Name TrustedInstaller -ErrorAction SilentlyContinue
    if ($process) {
        $process |
            Select-Object Id, CPU, StartTime, @{ Name = 'WorkingSetMB'; Expression = { [Math]::Round($_.WorkingSet64 / 1MB, 1) } } |
            Format-Table -AutoSize |
            Out-String |
            Write-Host
        if ($trustedInstaller.Status -eq 'Running') {
            Warn "TrustedInstaller is running. If Event 6003 names it, it may be stuck and not answering Winlogon."
        }
    }
    else {
        Ok "TrustedInstaller process is not running."
    }
}

Section "RDP sessions (quser)"
$quser = & quser 2>&1
if ($LASTEXITCODE -ne 0) {
    Warn "quser failed: $($quser -join ' ')"
}
else {
    $quser | ForEach-Object { "  $_" }
}

Section "Recent servicing/update errors"
try {
    $servicing = Get-WinEvent -FilterHashtable @{
        LogName = 'System'
        StartTime = $since
    } -MaxEvents 1000 -ErrorAction Stop |
        Where-Object {
            $_.ProviderName -match 'Servicing|CBS|WindowsUpdate|TrustedInstaller' -and
            $_.LevelDisplayName -in 'Error', 'Warning'
        } |
        Select-Object -First 10

    if ($servicing) {
        $servicing | ForEach-Object {
            "{0:yyyy-MM-dd HH:mm:ss}  {1}  Id={2}  {3}" -f $_.TimeCreated, $_.ProviderName, $_.Id, ($_.Message -replace '\s+', ' ')
        }
    }
    else {
        Ok "No recent servicing errors in the System log."
    }
}
catch {
    Warn "Could not read the System log: $($_.Exception.Message)"
}

Section "Recommendations"
Write-Host @"
1. If Event 6003 names <TrustedInstaller>, restart the Windows Modules Installer
   (Administrator):
       Stop-Service TrustedInstaller -Force
       # if it does not stop:
       taskkill /IM TrustedInstaller.exe /F
       Start-Service TrustedInstaller
   Or run this script again with -RestartTrustedInstaller.

2. Check for pending Windows updates and reboot the server if required.

3. If the problem persists, run (Administrator):
       DISM /Online /Cleanup-Image /RestoreHealth
       sfc /scannow

4. Check sessions with: quser
   A stuck session can be ended with: logoff <id>   (this disconnects the user!)

5. Last resort - disable WDDM for RDP:
       Computer Configuration > Administrative Templates > Windows Components >
       Remote Desktop Services > Remote Desktop Session Host > Remote Session Environment >
       "Use WDDM graphics display driver for Remote Desktop Connections" = Disabled
   then reboot or restart TermService.

6. SuperRDP should leave the session in the 'Disc' state. Run quser after closing
   SuperRDP: the session should still be listed, so mstsc can reconnect to it.
"@

if ($RestartTrustedInstaller) {
    Section "Restart TrustedInstaller"
    if (-not $isAdmin) {
        Bad "Run PowerShell as Administrator to use -RestartTrustedInstaller."
        exit 1
    }

    Warn "This can interrupt Windows Update/servicing operations."
    Stop-Service -Name TrustedInstaller -Force -ErrorAction SilentlyContinue
    Start-Sleep -Seconds 2

    if (Get-Process -Name TrustedInstaller -ErrorAction SilentlyContinue) {
        taskkill /IM TrustedInstaller.exe /F 2>&1 | ForEach-Object { "  $_" }
        Start-Sleep -Seconds 2
    }

    try {
        Start-Service -Name TrustedInstaller -ErrorAction Stop
        Ok "TrustedInstaller restarted."
    }
    catch {
        Bad "Failed to start TrustedInstaller: $($_.Exception.Message)"
    }
}
