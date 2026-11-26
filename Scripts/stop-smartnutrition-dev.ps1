#Requires -Version 5.1
<#
.SYNOPSIS
  Stops only the API / proxy / Expo processes started (owned) by start-smartnutrition-dev.ps1.

.DESCRIPTION
  Reused API/proxy/Expo listeners are left running. Expo is stopped via taskkill /T so the
  cmd.exe wrapper and child Node/Metro processes exit together. Unrelated Node processes
  are not targeted.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Scripts\stop-smartnutrition-dev.ps1
#>
[CmdletBinding()]
param(
  [switch]$AlsoClearEnv,
  [switch]$ForceAllTracked
)

$ErrorActionPreference = 'Continue'
$Root = Resolve-Path (Join-Path $PSScriptRoot '..')
$PidFile = Join-Path $Root '.smartnutrition-dev\pids.json'

function Test-Owned($OwnedFlag) {
  if ($ForceAllTracked) { return $true }
  if ($null -eq $OwnedFlag) { return $true }
  return [bool]$OwnedFlag
}

function Stop-TrackedTree([Nullable[int]]$ProcessId, [string]$Label, $OwnedFlag) {
  if (-not $ProcessId) {
    Write-Host ("{0}: no tracked pid" -f $Label)
    return
  }

  if (-not (Test-Owned $OwnedFlag)) {
    Write-Host ("{0}: pid {1} was reused / not owned by the startup script — left running." -f $Label, $ProcessId)
    return
  }

  try {
    $proc = Get-Process -Id $ProcessId -ErrorAction Stop
  } catch {
    Write-Host ("{0}: pid {1} already stopped" -f $Label, $ProcessId)
    return
  }

  Write-Host ("{0}: stopping process tree for pid {1} ({2})..." -f $Label, $ProcessId, $proc.ProcessName)
  # /T kills the process and its children (cmd → npx → node/metro) without a global node kill.
  & taskkill.exe /PID $ProcessId /T /F 2>$null | Out-Null
  Start-Sleep -Milliseconds 400
  if (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {
    try {
      Stop-Process -Id $ProcessId -Force -ErrorAction SilentlyContinue
    } catch { }
  }
  if (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue) {
    Write-Host ("{0}: warning — pid {1} is still running." -f $Label, $ProcessId) -ForegroundColor Yellow
  } else {
    Write-Host ("{0}: stopped." -f $Label)
  }
}

if (-not (Test-Path $PidFile)) {
  Write-Host "No .smartnutrition-dev/pids.json found. Nothing tracked to stop."
  Write-Host "If ports are still busy, close the matching terminal windows manually."
  exit 0
}

$state = Get-Content $PidFile -Raw | ConvertFrom-Json
$owned = $state.owned

# Expo first (user-facing window), then proxy, then API.
Stop-TrackedTree $state.expo 'Expo' $owned.expo
Stop-TrackedTree $state.proxy 'Proxy' $owned.proxy
Stop-TrackedTree $state.api 'API' $owned.api

if ($AlsoClearEnv) {
  $envPath = Join-Path $Root '.env'
  if (Test-Path $envPath) {
    Remove-Item $envPath -Force
    Write-Host "Removed .env"
  }
}

Remove-Item $PidFile -Force -ErrorAction SilentlyContinue
Write-Host "Done."
