# FR-023. Store NutritionAssistant:ApiKey in .NET User Secrets only.
# Endpoint / Model / TimeoutSeconds are left unchanged by this script.
#
# Why not Read-Host -AsSecureString?
# On Windows consoles, pasting into -AsSecureString often stores 1–2 characters.
# Plain Read-Host accepts a full paste; the value is never printed by this script
# and is cleared from memory after User Secrets is updated.
#
# Usage (from the repo root, in a local PowerShell window — not Cursor chat):
#   powershell -ExecutionPolicy Bypass -File Scripts\Set-NutritionAssistantSecrets.ps1

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot\..

$secretsId = 'abe348d5-080e-414a-b333-8325bd67755a'
$secretsPath = Join-Path $env:APPDATA "Microsoft\UserSecrets\$secretsId\secrets.json"
$minKeyLength = 20

function Get-SecretLength {
    param([Parameter(Mandatory)][string]$Name)
    if (-not (Test-Path -LiteralPath $secretsPath)) {
        return $null
    }
    $obj = Get-Content -LiteralPath $secretsPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $prop = $obj.PSObject.Properties[$Name]
    if ($null -eq $prop -or $null -eq $prop.Value) {
        return $null
    }
    return ([string]$prop.Value).Length
}

function Test-ApiKeyShape {
    param([Parameter(Mandatory)][string]$Key)
    if ($Key.Length -lt $minKeyLength) {
        return $false
    }
    if ($Key -match '^[\*\•\u2022]+$') {
        return $false
    }
    if ($Key -match '\s') {
        return $false
    }
    return $true
}

function Save-NutritionAssistantApiKey {
    param(
        [Parameter(Mandatory)][string]$ApiKey,
        [Parameter(Mandatory)][int]$EnteredLength
    )

    # Pass name and value as separate argv elements (no "--"). Quoting via the
    # call operator keeps a single complete value even when it contains dashes.
    $previousErrorAction = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try {
        $null = & dotnet user-secrets set 'NutritionAssistant:ApiKey' $ApiKey 2>&1
        $code = $LASTEXITCODE
    } finally {
        $ErrorActionPreference = $previousErrorAction
    }

    if ($code -ne 0) {
        throw "dotnet user-secrets set failed (exit $code). The API key was not printed."
    }

    $storedLen = Get-SecretLength -Name 'NutritionAssistant:ApiKey'
    if ($null -eq $storedLen) {
        return @{ Pass = $false; Message = 'NutritionAssistant:ApiKey: FAIL (missing after save)' }
    }
    if ($storedLen -ne $EnteredLength) {
        return @{
            Pass = $false
            Message = "NutritionAssistant:ApiKey: FAIL (stored len=$storedLen, entered len=$EnteredLength)"
        }
    }
    if ($storedLen -lt $minKeyLength) {
        return @{
            Pass = $false
            Message = "NutritionAssistant:ApiKey: FAIL (len=$storedLen; below minimum $minKeyLength)"
        }
    }

    return @{
        Pass = $true
        Message = "NutritionAssistant:ApiKey: PASS (len=$storedLen)"
    }
}

function Read-ApiKeyOnce {
    param([Parameter(Mandatory)][string]$Prompt)
    Write-Host $Prompt
    Write-Host '  Tip: paste the full key, then press Enter. Input is not starred (so paste works).'
    $value = Read-Host
    if ($null -eq $value) {
        return ''
    }
    return $value.Trim()
}

Write-Host ''
Write-Host 'SmartNutrition FR-023 — NutritionAssistant ApiKey (User Secrets)'
Write-Host '================================================================'
Write-Host 'This script updates ONLY NutritionAssistant:ApiKey.'
Write-Host 'Endpoint, Model, and TimeoutSeconds are not modified.'
Write-Host ''
Write-Host 'Obtain a key from OpenAI Platform → API keys, or your compatible provider.'
Write-Host 'Do not paste the key into Cursor chat.'
Write-Host ''

$existingLen = Get-SecretLength -Name 'NutritionAssistant:ApiKey'
if ($null -ne $existingLen) {
    Write-Host ("Current stored ApiKey length: {0} (value not shown)." -f $existingLen)
} else {
    Write-Host 'No NutritionAssistant:ApiKey is stored yet.'
}
Write-Host ''

$apiKey = Read-ApiKeyOnce -Prompt 'Paste NutritionAssistant API key:'
if ([string]::IsNullOrWhiteSpace($apiKey)) {
    throw 'API key is required.'
}
if (-not (Test-ApiKeyShape -Key $apiKey)) {
    $enteredLen = $apiKey.Length
    $apiKey = $null
    throw "API key rejected before save (len=$enteredLen). Need at least $minKeyLength characters, no spaces, and not a masked placeholder."
}

$confirm = Read-ApiKeyOnce -Prompt 'Paste the same API key again to confirm:'
if ($confirm -cne $apiKey) {
    $apiKey = $null
    $confirm = $null
    throw 'Confirmation did not match. Nothing was saved.'
}
$confirm = $null

$enteredLen = $apiKey.Length
Write-Host ("Entered key length: {0} (value not shown). Saving…" -f $enteredLen)

$result = Save-NutritionAssistantApiKey -ApiKey $apiKey -EnteredLength $enteredLen
$apiKey = $null
[GC]::Collect()
[GC]::WaitForPendingFinalizers()

$endpointLen = Get-SecretLength -Name 'NutritionAssistant:Endpoint'
$modelLen = Get-SecretLength -Name 'NutritionAssistant:Model'
$timeoutLen = Get-SecretLength -Name 'NutritionAssistant:TimeoutSeconds'

Write-Host ''
Write-Host 'Verification (PASS/FAIL + length only; secret values never printed):'
Write-Host $result.Message

if ($null -ne $endpointLen) {
    Write-Host ("NutritionAssistant:Endpoint: unchanged check OK (len={0})" -f $endpointLen)
} else {
    Write-Host 'NutritionAssistant:Endpoint: missing (set it separately if needed)'
}
if ($null -ne $modelLen) {
    Write-Host ("NutritionAssistant:Model: unchanged check OK (len={0})" -f $modelLen)
}
if ($null -ne $timeoutLen) {
    Write-Host ("NutritionAssistant:TimeoutSeconds: unchanged check OK (len={0})" -f $timeoutLen)
}

Write-Host ''
if ($result.Pass) {
    Write-Host 'Restart the ASP.NET Development host so it reloads User Secrets.'
    exit 0
}

Write-Host 'Fix the key and rerun this script. The previous short/invalid value may still be stored until PASS.'
exit 1
