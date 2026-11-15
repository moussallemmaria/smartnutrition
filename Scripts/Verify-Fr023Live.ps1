# FR-023 live API verification against a running Development host.
# Prerequisites:
#   1. NutritionAssistant Endpoint + ApiKey in User Secrets (Set-NutritionAssistantSecrets.ps1)
#   2. API listening on http://127.0.0.1:5227 (dotnet run --launch-profile http)
#   3. Env FR023_ACCESS_TOKEN = a real user JWT (sign in via the app or POST /api/auth/signin)
# Optional:
#   FR023_OTHER_ACCESS_TOKEN = second user's JWT for cross-user 404 check
#   FR023_BASE_URL = default http://127.0.0.1:5227
#
# Does not print tokens, API keys, or full AI answer bodies — only status and short metadata.

$ErrorActionPreference = 'Stop'
$base = if ($env:FR023_BASE_URL) { $env:FR023_BASE_URL.TrimEnd('/') } else { 'http://127.0.0.1:5227' }
$token = $env:FR023_ACCESS_TOKEN
$other = $env:FR023_OTHER_ACCESS_TOKEN

if ([string]::IsNullOrWhiteSpace($token)) {
    throw 'Set FR023_ACCESS_TOKEN to a signed-in user JWT before running this script.'
}

function Invoke-Api {
    param(
        [string]$Method,
        [string]$Path,
        [string]$Bearer,
        [object]$Body = $null
    )
    $headers = @{ Authorization = "Bearer $Bearer"; Accept = 'application/json' }
    $params = @{
        Method = $Method
        Uri = "$base$Path"
        Headers = $headers
        ContentType = 'application/json'
    }
    if ($null -ne $Body) {
        $params.Body = ($Body | ConvertTo-Json -Compress -Depth 6)
    }
    try {
        $response = Invoke-WebRequest @params -UseBasicParsing
        return @{
            Status = [int]$response.StatusCode
            Json = if ($response.Content) { $response.Content | ConvertFrom-Json } else { $null }
            Ok = $true
        }
    } catch {
        $resp = $_.Exception.Response
        if ($null -eq $resp) { throw }
        $reader = New-Object System.IO.StreamReader($resp.GetResponseStream())
        $text = $reader.ReadToEnd()
        $json = $null
        try { $json = $text | ConvertFrom-Json } catch { }
        return @{
            Status = [int]$resp.StatusCode
            Json = $json
            Ok = $false
            Raw = $text
        }
    }
}

Write-Host "FR-023 live verify against $base"
Write-Host ''

$access = Invoke-Api -Method GET -Path '/api/account/assistant/access' -Bearer $token
if ($access.Status -ne 200) { throw "GET access failed: HTTP $($access.Status)" }
$providerConfigured = [bool]$access.Json.providerConfigured
$canAsk = [bool]$access.Json.canAsk
$plan = [string]$access.Json.planCode
$isPremium = [bool]$access.Json.isPremium
Write-Host "Access: plan=$plan isPremium=$isPremium canAsk=$canAsk providerConfigured=$providerConfigured used=$($access.Json.usedCount) limit=$($access.Json.usageLimit)"

if (-not $providerConfigured) {
    Write-Host 'FAIL: NutritionAssistant is not configured on the running host. Set User Secrets and restart the API.'
    exit 2
}

# Off-topic: must succeed with Refused and must not require a live model answer.
$off = Invoke-Api -Method POST -Path '/api/account/assistant/messages' -Bearer $token -Body @{
    body = 'Write a Python sorting algorithm for me'
}
if ($off.Status -ne 200) { throw "Off-topic ask expected 200, got $($off.Status)" }
if ($off.Json.assistantMessage.outcome -ne 'Refused') {
    throw "Off-topic outcome was $($off.Json.assistantMessage.outcome), expected Refused"
}
if ($off.Json.providerIsLive -eq $true) {
    throw 'Off-topic refusal must not report providerIsLive=true'
}
$conversationId = [string]$off.Json.conversationId
Write-Host "Off-topic: HTTP 200 Refused conversation=$conversationId providerIsLive=$($off.Json.providerIsLive)"

# In-scope live ask
$ask = Invoke-Api -Method POST -Path '/api/account/assistant/messages' -Bearer $token -Body @{
    conversationId = $conversationId
    body = 'How much protein is in 100g of cooked chicken breast?'
}
if ($ask.Status -ne 200) {
    throw "Live nutrition ask failed: HTTP $($ask.Status) title=$($ask.Json.title)"
}
if ($ask.Json.assistantMessage.outcome -ne 'Answered') {
    throw "Live ask outcome was $($ask.Json.assistantMessage.outcome)"
}
if ($ask.Json.providerIsLive -ne $true) {
    throw 'Live ask did not set providerIsLive=true — not a genuine provider response.'
}
$answerLen = ([string]$ask.Json.assistantMessage.body).Length
Write-Host "Live ask: HTTP 200 Answered providerIsLive=true answerChars=$answerLen"

# History for same user
$hist = Invoke-Api -Method GET -Path "/api/account/assistant/conversations/$conversationId" -Bearer $token
if ($hist.Status -ne 200) { throw "History GET failed: HTTP $($hist.Status)" }
$msgCount = @($hist.Json.messages).Count
if ($msgCount -lt 4) { throw "Expected at least 4 messages in history, got $msgCount" }
Write-Host "History: HTTP 200 messages=$msgCount"

# Cross-user
if (-not [string]::IsNullOrWhiteSpace($other)) {
    $peek = Invoke-Api -Method GET -Path "/api/account/assistant/conversations/$conversationId" -Bearer $other
    if ($peek.Status -ne 404) {
        throw "Cross-user expected 404, got $($peek.Status)"
    }
    Write-Host 'Cross-user: HTTP 404 as expected'
} else {
    Write-Host 'Cross-user: skipped (set FR023_OTHER_ACCESS_TOKEN to verify)'
}

# Unauthenticated
try {
    $anon = Invoke-WebRequest -Method GET -Uri "$base/api/account/assistant/access" -UseBasicParsing
    throw "Anonymous access unexpectedly HTTP $([int]$anon.StatusCode)"
} catch {
    $code = [int]$_.Exception.Response.StatusCode
    if ($code -ne 401) { throw "Anonymous expected 401, got $code" }
    Write-Host 'Anonymous: HTTP 401 as expected'
}

Write-Host ''
Write-Host 'FR-023 live verification PASSED (genuine provider response confirmed).'
exit 0
