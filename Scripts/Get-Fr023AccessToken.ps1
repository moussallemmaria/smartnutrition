# Sign in locally and print only how to set FR023_ACCESS_TOKEN for Verify-Fr023Live.ps1.
# Credentials stay in this window — do not paste them into Cursor chat.
# Usage: powershell -ExecutionPolicy Bypass -File Scripts\Get-Fr023AccessToken.ps1

$ErrorActionPreference = 'Stop'
$base = if ($env:FR023_BASE_URL) { $env:FR023_BASE_URL.TrimEnd('/') } else { 'http://127.0.0.1:5227' }

Write-Host "Sign in against $base/api/auth/signin"
$email = Read-Host 'Test account email'
$secure = Read-Host 'Password' -AsSecureString
$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
try {
    $password = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

$body = @{ email = $email; password = $password } | ConvertTo-Json -Compress
$password = $null
$response = Invoke-RestMethod -Method POST -Uri "$base/api/auth/signin" -ContentType 'application/json' -Body $body
$token = $response.accessToken
if ([string]::IsNullOrWhiteSpace($token)) {
    # Some payloads use camelCase variants already handled; try alternate shapes.
    $token = $response.access_token
}
if ([string]::IsNullOrWhiteSpace($token)) {
    throw 'Sign-in succeeded but no accessToken was returned. Check the auth response shape.'
}

$env:FR023_ACCESS_TOKEN = $token
Write-Host ''
Write-Host "Signed in. Token length=$($token.Length). FR023_ACCESS_TOKEN is set for THIS PowerShell window only."
Write-Host 'Next in the same window:'
Write-Host '  powershell -ExecutionPolicy Bypass -File Scripts\Verify-Fr023Live.ps1'
Write-Host 'Or for a second user cross-check, open another window, run this script again, then:'
Write-Host '  $env:FR023_OTHER_ACCESS_TOKEN = <that token>'
