#Requires -Version 5.1
<#
.SYNOPSIS
  One-command SmartNutrition development startup (API + LAN proxy + Expo).

.DESCRIPTION
  Detects the active LAN IPv4 address, starts the ASP.NET Core API on :5227 if needed,
  starts the Node proxy on :5228 if needed, writes .env with EXPO_PUBLIC_API_URL, verifies
  health, then starts Expo. Does not kill unrelated processes.

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1 -LanIp 192.168.10.45 -SkipExpo
#>
[CmdletBinding()]
param(
  [string]$LanIp,
  [switch]$SkipExpo,
  [switch]$SkipApiStart,
  [switch]$SkipProxyStart,
  [int]$ApiPort = 5227,
  [int]$ProxyPort = 5228
)

$ErrorActionPreference = 'Stop'
$Root = Resolve-Path (Join-Path $PSScriptRoot '..')
$StateDir = Join-Path $Root '.smartnutrition-dev'
$PidFile = Join-Path $StateDir 'pids.json'
$LogDir = Join-Path $StateDir 'logs'
$ApiOutLog = Join-Path $LogDir 'api.out.log'
$ApiErrLog = Join-Path $LogDir 'api.err.log'
$ProxyOutLog = Join-Path $LogDir 'proxy.out.log'
$ProxyErrLog = Join-Path $LogDir 'proxy.err.log'

New-Item -ItemType Directory -Force -Path $StateDir, $LogDir | Out-Null
Set-Location $Root

function Write-Step([string]$Message) {
  Write-Host ""
  Write-Host "==> $Message" -ForegroundColor Cyan
}

function Test-PortListen([int]$Port) {
  try {
    $connections = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue
    return $null -ne $connections
  } catch {
    return $false
  }
}

function Invoke-Health([string]$Url, [int]$TimeoutSec = 2) {
  try {
    $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec $TimeoutSec
    return [pscustomobject]@{
      Ok         = $response.StatusCode -ge 200 -and $response.StatusCode -lt 500
      StatusCode = [int]$response.StatusCode
      Body       = $response.Content
      Error      = $null
    }
  } catch {
    return [pscustomobject]@{
      Ok         = $false
      StatusCode = 0
      Body       = $null
      Error      = $_.Exception.Message
    }
  }
}

function Wait-HttpOk([string]$Url, [int]$Attempts = 90, [int]$DelayMs = 500, [Nullable[int]]$ProcessId = $null) {
  for ($i = 0; $i -lt $Attempts; $i++) {
    if ($ProcessId -and -not (Get-Process -Id $ProcessId -ErrorAction SilentlyContinue)) {
      return [pscustomobject]@{ Ok = $false; Error = "Process $ProcessId exited before $Url became healthy." }
    }
    $probe = Invoke-Health $Url
    if ($probe.Ok) { return $probe }
    Start-Sleep -Milliseconds $DelayMs
  }
  return [pscustomobject]@{ Ok = $false; Error = "Timed out waiting for $Url" }
}

function Get-LanCandidates {
  Get-NetIPAddress -AddressFamily IPv4 -ErrorAction SilentlyContinue |
    Where-Object {
      $_.AddressState -eq 'Preferred' -and
      $_.IPAddress -notmatch '^(127\.|169\.254\.)'
    } |
    ForEach-Object {
      [pscustomobject]@{
        ip             = $_.IPAddress
        interfaceAlias = $_.InterfaceAlias
      }
    }
}

function Resolve-LanIp {
  param([string]$Override)

  if ($Override) {
    if ($Override -notmatch '^(10\.|172\.(1[6-9]|2\d|3[0-1])\.|192\.168\.)') {
      throw "LanIp '$Override' is not a private LAN IPv4 address."
    }
    return [pscustomobject]@{ ok = $true; ip = $Override; interfaceAlias = 'manual' }
  }

  $candidates = @(Get-LanCandidates)
  $json = $candidates | ConvertTo-Json -Depth 4 -Compress
  if (-not $json) { $json = '[]' }
  if ($json -notmatch '^\[') { $json = "[$json]" }

  # Write to a temp file so spaces in interface names cannot break `node -e`.
  $temp = Join-Path $env:TEMP ("smartnutrition-lan-" + [guid]::NewGuid().ToString('N') + '.json')
  # UTF8 without BOM — Node JSON.parse rejects the PowerShell UTF8 BOM.
  [System.IO.File]::WriteAllText($temp, $json)
  try {
    $raw = & node -e "const { pickLanIpv4 } = require('./Scripts/api-env'); const fs = require('fs'); const candidates = JSON.parse(fs.readFileSync(process.argv[1], 'utf8')); process.stdout.write(JSON.stringify(pickLanIpv4(candidates)));" $temp
    return $raw | ConvertFrom-Json
  } finally {
    Remove-Item $temp -Force -ErrorAction SilentlyContinue
  }
}

function New-PidState {
  return [ordered]@{
    api     = $null
    proxy   = $null
    expo    = $null
    lanIp   = $null
    apiUrl  = $null
    owned   = [ordered]@{
      api   = $false
      proxy = $false
      expo  = $false
    }
  }
}

function Write-PidState($State) {
  ($State | ConvertTo-Json -Depth 5) | Set-Content -Path $PidFile -Encoding UTF8
}

function Get-ListenerPid([int]$Port) {
  try {
    $row = Get-NetTCPConnection -LocalPort $Port -State Listen -ErrorAction SilentlyContinue |
      Select-Object -First 1
    if ($row) { return [int]$row.OwningProcess }
  } catch { }
  return $null
}

function Resolve-NpxCmd {
  $fromPath = Get-Command npx.cmd -ErrorAction SilentlyContinue
  if ($fromPath -and $fromPath.Source) { return $fromPath.Source }
  $fallback = Join-Path $env:ProgramFiles 'nodejs\npx.cmd'
  if (Test-Path $fallback) { return $fallback }
  return $null
}

Write-Step "Resolving LAN address for iPhone development"
$lan = Resolve-LanIp -Override $LanIp
if (-not $lan.ok) {
  Write-Host $lan.reason -ForegroundColor Red
  if ($lan.candidates) {
    $lan.candidates | ForEach-Object {
      Write-Host ("  - {0} ({1})" -f $_.ip, $_.interfaceAlias)
    }
  }
  Write-Host "Re-run with: -LanIp <your-wifi-ipv4>" -ForegroundColor Yellow
  exit 1
}

$ApiUrlForPhone = "http://$($lan.ip):$ProxyPort"
$LanHealthUrl = "$ApiUrlForPhone/__health"
Write-Host "LAN IP: $($lan.ip) ($($lan.interfaceAlias))"
Write-Host "Phone API URL: $ApiUrlForPhone"

Write-Step "Writing Expo .env (EXPO_PUBLIC_API_URL + preserved Supabase public URLs)"
$envPath = Join-Path $Root '.env'
$existingEnv = if (Test-Path $envPath) { Get-Content $envPath -Raw } else { '' }
function Read-EnvKey([string]$text, [string]$key) {
  $m = [regex]::Match($text, "(?m)^\s*$([regex]::Escape($key))\s*=\s*(.*)\s*$")
  if (-not $m.Success) { return $null }
  return ($m.Groups[1].Value.Trim() -replace '^["'']|["'']$', '')
}
$supabaseUrl = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_URL'
$supabaseIssuer = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
# Prefer isolated/lab public project URL when present in sibling env templates.
if (-not $supabaseUrl) {
  foreach ($candidate in @('.env.fr060', '.env.oauthlab', '.env.fr060.example', '.env.oauthlab.example')) {
    $p = Join-Path $Root $candidate
    if (-not (Test-Path $p)) { continue }
    $supabaseUrl = Read-EnvKey (Get-Content $p -Raw) 'EXPO_PUBLIC_SUPABASE_URL'
    if (-not $supabaseIssuer) {
      $supabaseIssuer = Read-EnvKey (Get-Content $p -Raw) 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
    }
    if ($supabaseUrl) { break }
  }
}
if ($supabaseUrl -and -not $supabaseIssuer) {
  $supabaseIssuer = ($supabaseUrl.TrimEnd('/') + '/auth/v1')
}
$envLines = @(
  '# Generated by Scripts/start-smartnutrition-dev.ps1 — do not commit.',
  'EXPO_PUBLIC_API_ENV=development',
  "EXPO_PUBLIC_API_URL=$ApiUrlForPhone"
)
if ($supabaseUrl) { $envLines += "EXPO_PUBLIC_SUPABASE_URL=$supabaseUrl" }
if ($supabaseIssuer) { $envLines += "EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=$supabaseIssuer" }
$envLines += ''
Set-Content -Path $envPath -Value ($envLines -join "`n") -Encoding UTF8
$env:EXPO_PUBLIC_API_ENV = 'development'
$env:EXPO_PUBLIC_API_URL = $ApiUrlForPhone
if ($supabaseUrl) { $env:EXPO_PUBLIC_SUPABASE_URL = $supabaseUrl }
if ($supabaseIssuer) { $env:EXPO_PUBLIC_SUPABASE_AUTH_ISSUER = $supabaseIssuer }

# Ownership is for this run only: stop script must not kill reused API/proxy/Expo.
$state = New-PidState
$state.lanIp = $lan.ip
$state.apiUrl = $ApiUrlForPhone

Write-Step "ASP.NET Core API on port $ApiPort"
$startedApiPid = $null
if (Test-PortListen -Port $ApiPort) {
  $state.api = Get-ListenerPid -Port $ApiPort
  $state.owned.api = $false
  Write-Host "Already listening on $ApiPort — reusing existing process (pid $($state.api); not owned by this script)."
} elseif ($SkipApiStart) {
  throw "API is not listening on $ApiPort and -SkipApiStart was set."
} else {
  Write-Host "Building API (dotnet build) before listen..."
  & dotnet build (Join-Path $Root 'SmartNutrition.csproj') -c Debug --nologo
  if ($LASTEXITCODE -ne 0) {
    Write-Host "dotnet build failed." -ForegroundColor Red
    exit 1
  }
  # Avoid launchSettings launchBrowser=true (hangs headless redirected starts).
  Write-Host "Starting API (dotnet run --no-build --no-launch-profile on 0.0.0.0:$ApiPort)..."
  Remove-Item $ApiOutLog, $ApiErrLog -Force -ErrorAction SilentlyContinue
  $env:ASPNETCORE_ENVIRONMENT = 'Development'
  $env:ASPNETCORE_URLS = "http://0.0.0.0:$ApiPort"
  $apiProc = Start-Process -FilePath 'dotnet' `
    -ArgumentList @('run', '--no-build', '--no-launch-profile') `
    -WorkingDirectory $Root `
    -RedirectStandardOutput $ApiOutLog `
    -RedirectStandardError $ApiErrLog `
    -PassThru `
    -WindowStyle Hidden
  $state.api = $apiProc.Id
  $state.owned.api = $true
  $startedApiPid = $apiProc.Id
  Write-Host "API started (pid $($apiProc.Id)). Logs: $ApiOutLog / $ApiErrLog"
}

$apiProbe = Wait-HttpOk "http://127.0.0.1:$ApiPort/health" -Attempts 120 -DelayMs 500 -ProcessId $startedApiPid
if (-not $apiProbe.Ok) {
  Write-Host "API did not become healthy on http://127.0.0.1:$ApiPort/health" -ForegroundColor Red
  Write-Host $apiProbe.Error -ForegroundColor Yellow
  Write-Host "Inspect $ApiOutLog and $ApiErrLog" -ForegroundColor Yellow
  Write-PidState $state
  exit 1
}
Write-Host "API health OK ($($apiProbe.StatusCode))" -ForegroundColor Green

Write-Step "Node LAN proxy on port $ProxyPort"
$startedProxyPid = $null
if (Test-PortListen -Port $ProxyPort) {
  $state.proxy = Get-ListenerPid -Port $ProxyPort
  $state.owned.proxy = $false
  Write-Host "Already listening on $ProxyPort — reusing existing process (pid $($state.proxy); not owned by this script)."
} elseif ($SkipProxyStart) {
  throw "Proxy is not listening on $ProxyPort and -SkipProxyStart was set."
} else {
  Write-Host "Starting proxy (Scripts/dev-api-proxy.js)..."
  Remove-Item $ProxyOutLog, $ProxyErrLog -Force -ErrorAction SilentlyContinue
  $env:SMARTNUTRITION_API_UPSTREAM = "http://127.0.0.1:$ApiPort"
  $env:SMARTNUTRITION_PROXY_PORT = "$ProxyPort"
  $env:SMARTNUTRITION_PROXY_HOST = '0.0.0.0'
  $proxyProc = Start-Process -FilePath 'node' `
    -ArgumentList @((Join-Path $Root 'Scripts\dev-api-proxy.js')) `
    -WorkingDirectory $Root `
    -RedirectStandardOutput $ProxyOutLog `
    -RedirectStandardError $ProxyErrLog `
    -PassThru `
    -WindowStyle Hidden
  $state.proxy = $proxyProc.Id
  $state.owned.proxy = $true
  $startedProxyPid = $proxyProc.Id
  Write-Host "Proxy started (pid $($proxyProc.Id)). Logs: $ProxyOutLog / $ProxyErrLog"
}

$proxyProbe = Wait-HttpOk "http://127.0.0.1:$ProxyPort/__health" -Attempts 40 -DelayMs 250 -ProcessId $startedProxyPid
if (-not $proxyProbe.Ok) {
  Write-Host "Proxy did not become healthy on http://127.0.0.1:$ProxyPort/__health" -ForegroundColor Red
  Write-Host $proxyProbe.Error -ForegroundColor Yellow
  Write-Host "Inspect $ProxyOutLog and $ProxyErrLog" -ForegroundColor Yellow
  Write-PidState $state
  exit 1
}
Write-Host "Proxy health OK via 127.0.0.1 ($($proxyProbe.StatusCode))" -ForegroundColor Green
if ($proxyProbe.Body -match '"upstreamReachable"\s*:\s*false') {
  Write-Host "Proxy is up but reports upstreamReachable=false." -ForegroundColor Yellow
}

$lanProxy = Invoke-Health $LanHealthUrl
if ($lanProxy.Ok) {
  Write-Host "LAN proxy health OK: $LanHealthUrl" -ForegroundColor Green
} else {
  Write-Host "Computer-side LAN bind check failed for $LanHealthUrl" -ForegroundColor Yellow
  Write-Host "  $($lanProxy.Error)" -ForegroundColor Yellow
  Write-Host "If the iPhone also fails, allow inbound TCP $ProxyPort for Node.js (Private profile)." -ForegroundColor Yellow
  Write-Host "Run: powershell -ExecutionPolicy Bypass -File .\Scripts\Setup-DevFirewall.ps1" -ForegroundColor Yellow
}

Write-PidState $state

Write-Host ""
Write-Host "Development endpoints" -ForegroundColor Green
Write-Host "  Local API:     http://127.0.0.1:$ApiPort/health"
Write-Host "  Proxy health:  http://127.0.0.1:$ProxyPort/__health"
Write-Host "  Phone URL:     $ApiUrlForPhone"
Write-Host "  Phone check:   open $LanHealthUrl in Safari on the iPhone"
Write-Host ""
Write-Host "Stop later with:" -ForegroundColor Green
Write-Host "  powershell -ExecutionPolicy Bypass -File .\Scripts\stop-smartnutrition-dev.ps1"
Write-Host ""

if ($SkipExpo) {
  Write-Host "Skipping Expo (-SkipExpo)."
  Write-PidState $state
  exit 0
}

Write-Step "Starting Expo"
$ExpoPort = 8081
if (Test-PortListen -Port $ExpoPort) {
  $state.expo = Get-ListenerPid -Port $ExpoPort
  $state.owned.expo = $false
  Write-PidState $state
  Write-Host "Expo/Metro already listening on $ExpoPort (pid $($state.expo)) — not launching a duplicate." -ForegroundColor Green
  Write-Host "Scan the QR code in the existing Expo terminal, or stop that Metro process and re-run this script."
  Write-Host "Phone API URL remains: $ApiUrlForPhone"
  exit 0
}

$npxCmd = Resolve-NpxCmd
if (-not $npxCmd) {
  Write-Host "Could not find npx.cmd. Install Node.js or ensure it is on PATH." -ForegroundColor Red
  Write-PidState $state
  exit 1
}

Write-Host "Scan the QR code with Expo Go on the same Wi-Fi."
Write-Host "If sign-in still fails, open $LanHealthUrl on the phone first."
Write-Host "Launching Expo in a new window via: $npxCmd expo start --clear --lan"

# Windows: npx is a .cmd shim — Start-Process cannot run it as a Win32 exe.
# Launch through cmd.exe in a visible window so the QR code is scannable.
$expoArgs = @(
  '/c',
  "title SmartNutrition Expo && `"$npxCmd`" expo start --clear --lan & set EXITCODE=%ERRORLEVEL% & echo. & echo Expo exited with code %EXITCODE%. & if not %EXITCODE%==0 pause & exit /b %EXITCODE%"
)

try {
  $expoProc = Start-Process -FilePath $env:ComSpec `
    -ArgumentList $expoArgs `
    -WorkingDirectory $Root `
    -PassThru `
    -WindowStyle Normal
} catch {
  Write-Host "Failed to start Expo: $($_.Exception.Message)" -ForegroundColor Red
  Write-PidState $state
  exit 1
}

if (-not $expoProc -or -not $expoProc.Id) {
  Write-Host "Expo process did not start (no process id returned)." -ForegroundColor Red
  Write-PidState $state
  exit 1
}

$state.expo = $expoProc.Id
$state.owned.expo = $true
Write-PidState $state
Write-Host "Expo window started (cmd pid $($expoProc.Id)). Waiting for Metro on port $ExpoPort..."

# expo start --clear can take well over a minute on a cold Metro cache.
$metroReady = $false
for ($i = 0; $i -lt 240; $i++) {
  if (-not (Get-Process -Id $expoProc.Id -ErrorAction SilentlyContinue)) {
    Write-Host "Expo window exited before Metro began listening on $ExpoPort." -ForegroundColor Red
    Write-Host "Check the Expo window for the actual error (Node/Expo/project path)." -ForegroundColor Yellow
    exit 1
  }
  if (Test-PortListen -Port $ExpoPort) {
    $metroReady = $true
    break
  }
  Start-Sleep -Milliseconds 500
}

if ($metroReady) {
  Write-Host "Metro is listening on $ExpoPort — scan the QR code in the Expo window." -ForegroundColor Green
} else {
  Write-Host "Timed out waiting for Metro on $ExpoPort. The Expo window may still show a useful error." -ForegroundColor Yellow
}

# Keep this script attached until the Expo window closes so Ctrl+C / stop script remain meaningful.
Wait-Process -Id $expoProc.Id -ErrorAction SilentlyContinue
Write-Host "Expo window closed."
