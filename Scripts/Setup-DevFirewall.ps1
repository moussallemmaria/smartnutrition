#Requires -Version 5.1
<#
.SYNOPSIS
  Narrow Windows Firewall rules for SmartNutrition device development.

.DESCRIPTION
  Allows inbound TCP 5228 (Node LAN proxy) and optionally 5227 (direct API) on the
  Private network profile only. Does not disable the firewall or open Public.

.EXAMPLE
  # Elevated PowerShell recommended:
  powershell -ExecutionPolicy Bypass -File .\Scripts\Setup-DevFirewall.ps1
#>
[CmdletBinding()]
param(
  [switch]$IncludeApiPort,
  [int]$ProxyPort = 5228,
  [int]$ApiPort = 5227
)

$ErrorActionPreference = 'Stop'

$identity = [Security.Principal.WindowsIdentity]::GetCurrent()
$principal = [Security.Principal.WindowsPrincipal]::new($identity)
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
  Write-Host "This script should run in an elevated PowerShell (Run as administrator)." -ForegroundColor Yellow
}

function Ensure-Rule([string]$Name, [int]$Port) {
  $existing = Get-NetFirewallRule -DisplayName $Name -ErrorAction SilentlyContinue
  if ($existing) {
    Write-Host "Firewall rule already present: $Name"
    return
  }
  New-NetFirewallRule `
    -DisplayName $Name `
    -Direction Inbound `
    -Action Allow `
    -Protocol TCP `
    -LocalPort $Port `
    -Profile Private `
    -Description "SmartNutrition local development only. Private profile." | Out-Null
  Write-Host "Created firewall rule: $Name (TCP $Port, Private)"
}

Ensure-Rule -Name "SmartNutrition Dev Proxy TCP $ProxyPort" -Port $ProxyPort
if ($IncludeApiPort) {
  Ensure-Rule -Name "SmartNutrition Dev API TCP $ApiPort" -Port $ApiPort
}

Write-Host ""
Write-Host "Verify from the iPhone Safari:"
Write-Host "  http://<pc-lan-ip>:$ProxyPort/__health"
Write-Host "A computer-side health check alone does not prove the phone can connect."
Write-Host "If health fails on the phone while the PC succeeds, check Wi-Fi client isolation / AP isolation."
