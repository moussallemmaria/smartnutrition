# NFR-012: makes one encrypted backup of the ISOLATED project's database (public, auth, storage). Read-only there.
# Policy, procedure and record: Docs/implementation/backup-recovery-nfr012.md. Never for the shared project.
# Photo files are not included. The encryption password is typed here, is not shown and is not saved: without it
# the backup cannot be opened. Nothing old is deleted; backups past the retention limit are only listed.
param([string]$BackupFolder = (Join-Path $env:USERPROFILE 'SmartNutrition-backups'))

$ErrorActionPreference = 'Stop'
$IsolatedRef = 'oyfkgluxjnflnppkijyb'
$SharedRef = 'punnhqbwgvprdjrvtwpf'
$repo = Split-Path $PSScriptRoot -Parent
$bin = Join-Path $BackupFolder 'tools\pgsql\bin'
$gpg = Join-Path $env:ProgramFiles 'Git\usr\bin\gpg.exe'
$inventory = Join-Path $PSScriptRoot 'VerifyNfr012RestoreInventory.sql'
$OutputEncoding = New-Object Text.UTF8Encoding $false

function Assert-Exit([string]$step) { if ($LASTEXITCODE -ne 0) { throw "$step failed (exit $LASTEXITCODE). No backup was kept." } }
function ConvertTo-Plain([Security.SecureString]$value) { (New-Object Net.NetworkCredential('', $value)).Password }

foreach ($path in "$bin\pg_dump.exe", "$bin\psql.exe", "$bin\pg_restore.exe", $gpg, $inventory) {
    if (-not (Test-Path -LiteralPath $path)) { throw "Missing: $path" }
}
if ([IO.Path]::GetFullPath($BackupFolder).StartsWith([IO.Path]::GetFullPath($repo), 'OrdinalIgnoreCase')) { throw 'The backup folder must be outside the project.' }

# Target: read from the isolated settings file only, and refused unless every part is the isolated project.
$raw = (Get-Content -Raw -Encoding UTF8 (Join-Path $repo 'appsettings.Fr060Isolated.json') | ConvertFrom-Json).ConnectionStrings.DefaultConnection
$parts = New-Object Data.Common.DbConnectionStringBuilder
$parts.set_ConnectionString($raw)
$server = [string]$parts['Host']; $login = [string]$parts['Username']
if ($raw -match $SharedRef -or $login -cne "postgres.$IsolatedRef" -or $server -notlike '*.pooler.supabase.com' -or $parts['Database'] -ne 'postgres') {
    throw 'Refused: the target is not the isolated project.'
}
Write-Host "Target: isolated project $IsolatedRef (read-only)"

Write-Host 'Encryption password: at least 14 characters, plain letters, digits, spaces or symbols.'
$pass = ConvertTo-Plain (Read-Host 'Password' -AsSecureString)
if ($pass -cnotmatch '^[\x20-\x7E]{14,}$') { throw 'Use at least 14 plain characters. Nothing was done.' }
if ($pass -cne (ConvertTo-Plain (Read-Host 'Same password again' -AsSecureString))) { throw 'The two passwords differ. Nothing was done.' }

$name = 'sn-isolated-' + (Get-Date -Format 'yyyy-MM-dd-HHmm')
$work = Join-Path $BackupFolder "work-$name"
$dump = Join-Path $work "$name.dump"
$final = Join-Path $BackupFolder "$name.dump.gpg"
$finalInventory = Join-Path $BackupFolder "$name.inventory.txt.gpg"
if (Test-Path $final) { throw 'A backup with this name exists. Wait a minute and try again.' }
$gpgArgs = '--batch', '--quiet', '--no-symkey-cache', '--pinentry-mode', 'loopback', '--passphrase-fd', '0'
$kept = $false
New-Item -ItemType Directory $work | Out-Null
try {
    $env:PGPASSWORD = [string]$parts['Password']; $env:PGSSLMODE = 'require'; $env:PGCONNECT_TIMEOUT = '20'; $env:PGCLIENTENCODING = 'UTF8'
    $connect = '-w', '-h', $server, '-U', $login, '-d', 'postgres'

    Write-Host '1/4 Listing the data...'
    & "$bin\psql.exe" -X -q -At @connect -p 6543 -f $inventory -o "$work\before.txt"; Assert-Exit 'Inventory'
    Write-Host '2/4 Copying the database (about 2 minutes)...'
    # Port 5432 is the owner-approved exception for this backup only.
    & "$bin\pg_dump.exe" @connect -p 5432 --format=custom --no-owner --lock-wait-timeout=5000 --schema=public --schema=auth --schema=storage "--file=$dump"; Assert-Exit 'Dump'
    & "$bin\psql.exe" -X -q -At @connect -p 6543 -f $inventory -o "$work\after.txt"; Assert-Exit 'Inventory'
    if ((Get-FileHash "$work\before.txt").Hash -ne (Get-FileHash "$work\after.txt").Hash) { throw 'The data changed during the copy. Stop the API and try again. No backup was kept.' }

    Write-Host '3/4 Encrypting...'
    $pass | & $gpg @gpgArgs --symmetric --cipher-algo AES256 --s2k-digest-algo SHA512 --s2k-count 65011712 --output $final.Replace('\', '/') $dump.Replace('\', '/'); Assert-Exit 'Encryption'
    $pass | & $gpg @gpgArgs --symmetric --cipher-algo AES256 --s2k-digest-algo SHA512 --s2k-count 65011712 --output $finalInventory.Replace('\', '/') "$work\before.txt".Replace('\', '/'); Assert-Exit 'Encryption'

    Write-Host '4/4 Opening the encrypted file again to check it...'
    $check = Join-Path $work 'check.dump'
    $pass | & $gpg @gpgArgs --output $check.Replace('\', '/') --decrypt $final.Replace('\', '/'); Assert-Exit 'Decryption check'
    if ((Get-FileHash $check).Hash -ne (Get-FileHash $dump).Hash) { throw 'The decrypted file differs. No backup was kept.' }
    $entries = @(& "$bin\pg_restore.exe" --list $check | Where-Object { $_ -notmatch '^;' }).Count; Assert-Exit 'Reading the backup'

    $rows = @(Get-Content "$work\before.txt" | Where-Object { $_ -like 'rows|*' })
    $record = [pscustomobject]@{
        Date = Get-Date -Format 'yyyy-MM-dd HH:mm'; File = "$name.dump.gpg"; Bytes = (Get-Item $final).Length
        Tables = $rows.Count; Rows = ($rows | ForEach-Object { [long](($_ -split '\|')[-1] -split ' ')[0] } | Measure-Object -Sum).Sum
        Entries = $entries; Sha256 = (Get-FileHash $final).Hash.ToLowerInvariant()
    }
    $record | Export-Csv -Append -NoTypeInformation -Encoding UTF8 (Join-Path $BackupFolder 'backup-log.csv')
    $kept = $true
    $record | Format-List
}
finally {
    $env:PGPASSWORD = $null; $pass = $null
    Remove-Item -Recurse -Force $work -ErrorAction SilentlyContinue
    if (-not $kept) { Remove-Item -Force $final, $finalInventory -ErrorAction SilentlyContinue }
    if (Test-Path $work) { Write-Warning "Delete this folder by hand, it holds unencrypted data: $work" }
}

$all = @(Get-ChildItem $BackupFolder -Filter 'sn-isolated-*.dump.gpg' | Sort-Object Name -Descending)
$old = @($all | Select-Object -Skip 4) + @($all | Where-Object { $_.LastWriteTime -lt (Get-Date).AddDays(-30) }) | Sort-Object Name -Unique
if ($old) { Write-Host 'Past the limit (last 4, at most 30 days). Delete these and their inventory files:'; $old | ForEach-Object { Write-Host "  $($_.Name)" } }
Write-Host 'BACKUP DONE' -ForegroundColor Green
