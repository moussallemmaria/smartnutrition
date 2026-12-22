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

.EXAMPLE
  powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1 -AspNetEnvironment Fr060Isolated -IsolatedVerification
  FR-077 live verification: refuses unless the environment is Fr060Isolated, and never writes .env; the existing .env
  must already name this run's phone API URL and the isolated Supabase project, or nothing starts.
#>
[CmdletBinding()]
param(
  [string]$LanIp,
  # When omitted: Development (shared Auth via User Secrets). Pass Fr060Isolated for the isolated lab.
  [string]$AspNetEnvironment = '',
  [switch]$SkipExpo,
  [switch]$SkipApiStart,
  [switch]$SkipProxyStart,
  # FR-077 live verification: require Fr060Isolated and leave .env untouched (verified instead of written).
  [switch]$IsolatedVerification,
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
      # Treat 5xx as unhealthy so a proxy with a dead upstream (HTTP 503) is not reused.
      Ok         = $response.StatusCode -ge 200 -and $response.StatusCode -lt 400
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

# Default Development restores long-lived personal accounts on shared Auth (User Secrets).
# Isolated FR-060–063 lab work requires an explicit -AspNetEnvironment Fr060Isolated.
$isolatedRef = 'oyfkgluxjnflnppkijyb'
$sharedRef = 'punnhqbwgvprdjrvtwpf'
$hasFr060Isolated = Test-Path (Join-Path $Root 'appsettings.Fr060Isolated.json')
if ([string]::IsNullOrWhiteSpace($AspNetEnvironment)) {
  $AspNetEnvironment = 'Development'
}
Write-Step "ASP.NET environment: $AspNetEnvironment"
if ($IsolatedVerification -and $AspNetEnvironment -ne 'Fr060Isolated') {
  Write-Host "-IsolatedVerification requires -AspNetEnvironment Fr060Isolated (got '$AspNetEnvironment'); nothing started." -ForegroundColor Red
  exit 1
}
if ($AspNetEnvironment -eq 'Fr060Isolated' -and -not $hasFr060Isolated) {
  Write-Host "appsettings.Fr060Isolated.json is missing; cannot start Fr060Isolated." -ForegroundColor Red
  exit 1
}
if ($AspNetEnvironment -eq 'Development') {
  Write-Host "Development uses shared Auth project $sharedRef via User Secrets (personal test accounts)." -ForegroundColor Green
  if ($hasFr060Isolated) {
    Write-Host "Isolated lab remains available: -AspNetEnvironment Fr060Isolated (project $isolatedRef)." -ForegroundColor Yellow
  }
} elseif ($AspNetEnvironment -eq 'Fr060Isolated') {
  Write-Host "Fr060Isolated uses isolated Auth/DB project $isolatedRef (not shared)." -ForegroundColor Yellow
  Write-Host "Personal shared accounts will not authenticate in this mode." -ForegroundColor Yellow
}

Write-Step "Writing Expo .env (EXPO_PUBLIC_API_URL + preserved Supabase public URLs)"
$envPath = Join-Path $Root '.env'
$existingEnv = if (Test-Path $envPath) { Get-Content $envPath -Raw } else { '' }
function Read-EnvKey([string]$text, [string]$key) {
  $m = [regex]::Match($text, "(?m)^\s*$([regex]::Escape($key))\s*=\s*(.*)\s*$")
  if (-not $m.Success) { return $null }
  return ($m.Groups[1].Value.Trim() -replace '^["'']|["'']$', '')
}
function Project-RefFromUrl([string]$url) {
  if ([string]::IsNullOrWhiteSpace($url)) { return $null }
  try {
    $hostName = ([Uri]$url).Host.ToLowerInvariant()
    if ($hostName -match '^([a-z0-9]+)\.supabase\.co$') { return $Matches[1] }
  } catch { }
  return $null
}
$supabaseUrl = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_URL'
$supabaseIssuer = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
# Prefer isolated/lab public project URL from sibling env files.
$fr060EnvPath = Join-Path $Root '.env.fr060'
$oauthLabEnvPath = Join-Path $Root '.env.oauthlab'
$fr060Env = if (Test-Path $fr060EnvPath) { Get-Content $fr060EnvPath -Raw } else { '' }
$oauthLabEnv = if (Test-Path $oauthLabEnvPath) { Get-Content $oauthLabEnvPath -Raw } else { '' }
$existingRef = Project-RefFromUrl $supabaseUrl
if ($AspNetEnvironment -eq 'Fr060Isolated') {
  if (-not $supabaseUrl -or $existingRef -eq $sharedRef -or $existingRef -ne $isolatedRef) {
    $fromFr060 = Read-EnvKey $fr060Env 'EXPO_PUBLIC_SUPABASE_URL'
    if ($fromFr060) {
      $supabaseUrl = $fromFr060
      $supabaseIssuer = Read-EnvKey $fr060Env 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
    } elseif (-not $supabaseUrl) {
      foreach ($candidate in @('.env.oauthlab', '.env.fr060.example', '.env.oauthlab.example')) {
        $p = Join-Path $Root $candidate
        if (-not (Test-Path $p)) { continue }
        $supabaseUrl = Read-EnvKey (Get-Content $p -Raw) 'EXPO_PUBLIC_SUPABASE_URL'
        if ($supabaseUrl) {
          $supabaseIssuer = Read-EnvKey (Get-Content $p -Raw) 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
          break
        }
      }
    }
    if (-not $supabaseUrl) {
      $supabaseUrl = "https://$isolatedRef.supabase.co"
    }
  }
} elseif ($AspNetEnvironment -eq 'Development') {
  # Keep Expo on shared Auth — never leave a stale isolated URL from a prior Fr060Isolated run.
  if (-not $supabaseUrl -or $existingRef -ne $sharedRef) {
    $supabaseUrl = "https://$sharedRef.supabase.co"
    $supabaseIssuer = "https://$sharedRef.supabase.co/auth/v1"
  }
} elseif (-not $supabaseUrl) {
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
if ($IsolatedVerification) {
  # .env is never written in this mode: it must already match this run, or nothing starts.
  $existingApiUrl = Read-EnvKey $existingEnv 'EXPO_PUBLIC_API_URL'
  $existingSupabaseUrl = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_URL'
  $existingIssuer = Read-EnvKey $existingEnv 'EXPO_PUBLIC_SUPABASE_AUTH_ISSUER'
  $envProblems = @()
  if ($existingApiUrl -ne $ApiUrlForPhone) {
    $envProblems += "EXPO_PUBLIC_API_URL is '$existingApiUrl', expected '$ApiUrlForPhone' (pass -LanIp, or update .env yourself)"
  }
  if ((Project-RefFromUrl $existingSupabaseUrl) -ne $isolatedRef) {
    $envProblems += "EXPO_PUBLIC_SUPABASE_URL does not target $isolatedRef"
  }
  if ($existingIssuer -ne "https://$isolatedRef.supabase.co/auth/v1") {
    $envProblems += "EXPO_PUBLIC_SUPABASE_AUTH_ISSUER is not https://$isolatedRef.supabase.co/auth/v1"
  }
  if ($envProblems.Count -gt 0) {
    Write-Host ".env does not match this isolated verification run; it was not changed and nothing started:" -ForegroundColor Red
    $envProblems | ForEach-Object { Write-Host "  - $_" -ForegroundColor Red }
    exit 1
  }
  $supabaseUrl = $existingSupabaseUrl
  $supabaseIssuer = $existingIssuer
  Write-Host ".env left unchanged (verified: phone API URL and isolated Supabase project)." -ForegroundColor Green
} else {
  Set-Content -Path $envPath -Value ($envLines -join "`n") -Encoding UTF8
}
$env:EXPO_PUBLIC_API_ENV = 'development'
$env:EXPO_PUBLIC_API_URL = $ApiUrlForPhone
if ($supabaseUrl) { $env:EXPO_PUBLIC_SUPABASE_URL = $supabaseUrl }
if ($supabaseIssuer) { $env:EXPO_PUBLIC_SUPABASE_AUTH_ISSUER = $supabaseIssuer }
$writtenRef = Project-RefFromUrl $supabaseUrl
if ($writtenRef) {
  Write-Host "Expo Supabase project ref: $writtenRef"
}
if ($AspNetEnvironment -eq 'Fr060Isolated' -and $writtenRef -eq $sharedRef) {
  Write-Host "Refusing to write shared Supabase URLs while starting Fr060Isolated." -ForegroundColor Red
  exit 1
}
if ($AspNetEnvironment -eq 'Development' -and $writtenRef -eq $isolatedRef) {
  Write-Host "Refusing to write isolated Supabase URLs while starting Development (shared Auth)." -ForegroundColor Red
  exit 1
}

# Ownership is for this run only: stop script must not kill reused API/proxy/Expo.
$state = New-PidState
$state.lanIp = $lan.ip
$state.apiUrl = $ApiUrlForPhone

Write-Step "ASP.NET Core API on port $ApiPort ($AspNetEnvironment)"
$startedApiPid = $null
function Test-ApiAuthAlignment {
  param([string]$BaseUrl, [string]$ExpectedEnvironment)
  try {
    $ready = Invoke-WebRequest -Uri "$BaseUrl/api/auth/oauth/readiness" -UseBasicParsing -TimeoutSec 5
    $json = $ready.Content | ConvertFrom-Json
    $projectUrl = [string]($json.supabaseProjectUrl)
    $googleOn = [bool]($json.google.signInAvailable)
    $ref = Project-RefFromUrl $projectUrl
    return [pscustomobject]@{
      Ok = $true
      ProjectRef = $ref
      GoogleSignInAvailable = $googleOn
      GoogleProviderEnabled = $json.google.providerEnabled
      GoogleUnavailableReason = [string]($json.google.unavailableReason)
      ProjectUrlPresent = -not [string]::IsNullOrWhiteSpace($projectUrl)
    }
  } catch {
    return [pscustomobject]@{
      Ok = $false
      ProjectRef = $null
      GoogleSignInAvailable = $false
      ProjectUrlPresent = $false
      Error = $_.Exception.Message
    }
  }
}

# Google availability comes from the Auth project's live provider status (API readiness),
# not from a local flag, so the same message holds for every environment.
function Describe-GoogleStatus($Align) {
  switch ($Align.GoogleUnavailableReason) {
    'provider_disabled' { return "Google provider is NOT enabled in Supabase project $($Align.ProjectRef) (Dashboard > Authentication > Sign In / Providers > Google)" }
    'disabled_by_config' { return 'switched off on this API by Authentication:SupabaseAuth:OAuth:GoogleEnabled=false' }
    'provider_status_unknown' { return "could not read provider settings from Supabase project $($Align.ProjectRef); check connectivity" }
    'auth_not_configured' { return 'Supabase Auth settings (publishable key/issuer) are missing on this API' }
    default { if ($Align.GoogleSignInAvailable) { return 'available' } return 'unavailable (API did not report a reason; is it an older build?)' }
  }
}

# Lab leftovers often listen on 5257 while the phone proxy always targets :5227.
# Development must not leave that orphan running — it confuses Auth and leaves the proxy 503.
if ($AspNetEnvironment -eq 'Development') {
  $labPort = 5257
  if (Test-PortListen -Port $labPort) {
    $labPid = Get-ListenerPid -Port $labPort
    $labAlign = Test-ApiAuthAlignment -BaseUrl "http://127.0.0.1:$labPort" -ExpectedEnvironment 'Fr060Isolated'
    if ($labAlign.Ok -and $labAlign.ProjectRef -eq $isolatedRef) {
      Write-Host "Stopping leftover Fr060Isolated API on :$labPort (pid $labPid) so Development/:${ApiPort} owns the phone stack." -ForegroundColor Yellow
      if ($labPid) {
        & taskkill.exe /PID $labPid /T /F 2>$null | Out-Null
        Start-Sleep -Milliseconds 600
      }
    } elseif ($labPid) {
      Write-Host "Port $labPort is in use (pid $labPid) but is not the isolated Auth API — leaving it alone." -ForegroundColor Yellow
    }
  }
}

if (Test-PortListen -Port $ApiPort) {
  $state.api = Get-ListenerPid -Port $ApiPort
  $state.owned.api = $false
  Write-Host "Already listening on $ApiPort — checking Auth alignment (pid $($state.api))."
  $align = Test-ApiAuthAlignment -BaseUrl "http://127.0.0.1:$ApiPort" -ExpectedEnvironment $AspNetEnvironment
  if (-not $align.Ok) {
    Write-Host "Could not read /api/auth/oauth/readiness from the reused API." -ForegroundColor Red
    Write-Host "Stop it with Scripts/stop-smartnutrition-dev.ps1, then re-run this start script." -ForegroundColor Yellow
    exit 1
  }
  if ($AspNetEnvironment -eq 'Fr060Isolated') {
    if ($align.ProjectRef -eq $sharedRef) {
      Write-Host "Reused API authenticates against the SHARED Supabase project ($sharedRef)." -ForegroundColor Red
      Write-Host "Isolated test accounts and GoogleEnabled=true live under Fr060Isolated ($isolatedRef)." -ForegroundColor Yellow
      Write-Host "Stop the API (Scripts/stop-smartnutrition-dev.ps1) and re-run with -AspNetEnvironment Fr060Isolated." -ForegroundColor Yellow
      exit 1
    }
    if ($align.ProjectRef -ne $isolatedRef) {
      Write-Host "Reused API Auth project ref '$($align.ProjectRef)' does not match isolated '$isolatedRef'." -ForegroundColor Red
      Write-Host "Stop the API and re-run this start script." -ForegroundColor Yellow
      exit 1
    }
    if (-not $align.GoogleSignInAvailable) {
      Write-Host "Reused API reports Google sign-in unavailable ($(Describe-GoogleStatus $align))." -ForegroundColor Red
      Write-Host "Stop the API (Scripts/stop-smartnutrition-dev.ps1) and re-run with -AspNetEnvironment Fr060Isolated." -ForegroundColor Yellow
      exit 1
    }
  } elseif ($AspNetEnvironment -eq 'Development') {
    if ($align.ProjectRef -eq $isolatedRef) {
      Write-Host "Reused API authenticates against ISOLATED Auth ($isolatedRef)." -ForegroundColor Red
      Write-Host "Development (personal accounts on shared $sharedRef) needs a Development API process." -ForegroundColor Yellow
      Write-Host "Stop the API (Scripts/stop-smartnutrition-dev.ps1) and re-run the start script (default Development)." -ForegroundColor Yellow
      exit 1
    }
    if ($align.ProjectRef -and $align.ProjectRef -ne $sharedRef) {
      Write-Host "Reused API Auth project ref '$($align.ProjectRef)' does not match shared '$sharedRef'." -ForegroundColor Red
      Write-Host "Stop the API and re-run this start script." -ForegroundColor Yellow
      exit 1
    }
  }
  Write-Host "Reusing API (pid $($state.api); Auth ref=$($align.ProjectRef); Google sign-in: $(Describe-GoogleStatus $align))."
} elseif ($SkipApiStart) {
  throw "API is not listening on $ApiPort and -SkipApiStart was set."
} else {
  Write-Host "Building API (dotnet build) before listen..."
  & dotnet build (Join-Path $Root 'SmartNutrition.csproj') -c Debug --nologo
  if ($LASTEXITCODE -ne 0) {
    Write-Host "dotnet build failed." -ForegroundColor Red
    exit 1
  }
  # Prefer `dotnet exec` of the built DLL over `dotnet run --no-build`.
  # `dotnet run` can hang indefinitely under redirected Start-Process on Windows
  # (MSBuild/host lock), which left phones talking to a dead port and Auth mismatched.
  $apiDll = Join-Path $Root 'bin\Debug\net9.0\SmartNutrition.dll'
  if (-not (Test-Path $apiDll)) {
    Write-Host "Built API DLL missing at $apiDll" -ForegroundColor Red
    exit 1
  }
  Write-Host "Starting API (dotnet exec SmartNutrition.dll on 0.0.0.0:$ApiPort, env=$AspNetEnvironment)..."
  Remove-Item $ApiOutLog, $ApiErrLog -Force -ErrorAction SilentlyContinue
  $env:ASPNETCORE_ENVIRONMENT = $AspNetEnvironment
  $env:ASPNETCORE_URLS = "http://0.0.0.0:$ApiPort"
  $apiProc = Start-Process -FilePath 'dotnet' `
    -ArgumentList @('exec', $apiDll) `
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
$alignStarted = Test-ApiAuthAlignment -BaseUrl "http://127.0.0.1:$ApiPort" -ExpectedEnvironment $AspNetEnvironment
if ($alignStarted.Ok) {
  Write-Host "API Auth project ref: $($alignStarted.ProjectRef)"
  $googleColor = if ($alignStarted.GoogleSignInAvailable) { 'Green' } else { 'Yellow' }
  Write-Host "Google sign-in: $(Describe-GoogleStatus $alignStarted)" -ForegroundColor $googleColor
  if ($AspNetEnvironment -eq 'Fr060Isolated') {
    if ($alignStarted.ProjectRef -ne $isolatedRef) {
      Write-Host "Fr060Isolated API is not using isolated Auth project $isolatedRef (got $($alignStarted.ProjectRef))." -ForegroundColor Red
      Write-PidState $state
      exit 1
    }
    if (-not $alignStarted.GoogleSignInAvailable) {
      Write-Host "Fr060Isolated is the Google lab, but Google sign-in is unavailable: $(Describe-GoogleStatus $alignStarted)." -ForegroundColor Red
      Write-PidState $state
      exit 1
    }
  } elseif ($AspNetEnvironment -eq 'Development') {
    if ($alignStarted.ProjectRef -ne $sharedRef) {
      Write-Host "Development API is not using shared Auth project $sharedRef (got $($alignStarted.ProjectRef))." -ForegroundColor Red
      Write-PidState $state
      exit 1
    }
    if (-not $alignStarted.GoogleSignInAvailable) {
      Write-Host "Email/password sign-in works; the app shows this reason under the sign-in form instead of a Google button." -ForegroundColor Yellow
    }
  }
} else {
  Write-Host "Warning: could not verify /api/auth/oauth/readiness after start." -ForegroundColor Yellow
}

Write-Step "Node LAN proxy on port $ProxyPort"
$startedProxyPid = $null
function Start-DevApiProxy {
  Write-Host "Starting proxy (Scripts/dev-api-proxy.js) upstream http://127.0.0.1:$ApiPort ..."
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
  $script:startedProxyPid = $proxyProc.Id
  Write-Host "Proxy started (pid $($proxyProc.Id)). Logs: $ProxyOutLog / $ProxyErrLog"
}

if (Test-PortListen -Port $ProxyPort) {
  $existingProxyPid = Get-ListenerPid -Port $ProxyPort
  $existingProxyHealth = Invoke-Health "http://127.0.0.1:$ProxyPort/__health"
  $upstreamDead = -not $existingProxyHealth.Ok -or ($existingProxyHealth.Body -match '"upstreamReachable"\s*:\s*false')
  if ($upstreamDead) {
    Write-Host "Existing proxy on :$ProxyPort cannot reach API upstream — restarting it." -ForegroundColor Yellow
    if ($existingProxyPid) {
      & taskkill.exe /PID $existingProxyPid /T /F 2>$null | Out-Null
      Start-Sleep -Milliseconds 500
    }
    if ($SkipProxyStart) {
      throw "Proxy on $ProxyPort was unhealthy and -SkipProxyStart was set."
    }
    Start-DevApiProxy
  } else {
    $state.proxy = $existingProxyPid
    $state.owned.proxy = $false
    Write-Host "Already listening on $ProxyPort — reusing existing process (pid $existingProxyPid; not owned by this script)."
  }
} elseif ($SkipProxyStart) {
  throw "Proxy is not listening on $ProxyPort and -SkipProxyStart was set."
} else {
  Start-DevApiProxy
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
  Write-Host "Proxy is up but still reports upstreamReachable=false after restart." -ForegroundColor Red
  Write-Host "Confirm the API is healthy on http://127.0.0.1:$ApiPort/health" -ForegroundColor Yellow
  Write-PidState $state
  exit 1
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
Write-Host "Development endpoints ($AspNetEnvironment)" -ForegroundColor Green
Write-Host "  Local API:     http://127.0.0.1:$ApiPort/health"
Write-Host "  Proxy health:  http://127.0.0.1:$ProxyPort/__health"
Write-Host "  Phone URL:     $ApiUrlForPhone"
Write-Host "  Phone check:   open $LanHealthUrl in Safari on the iPhone"
Write-Host "  Auth project:  $(if ($writtenRef) { $writtenRef } else { '(set EXPO_PUBLIC_SUPABASE_URL)' })"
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
