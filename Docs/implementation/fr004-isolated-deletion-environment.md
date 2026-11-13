# FR-004 — Isolated permanent-deletion test environment

**Phase A (this repo):** templates, host-identity guards, automated tests, and this guide.  
**Phase B (blocked):** live setup against `SmartNutrition-Deletion-Lab` after Maria creates that project.

This document does **not** authorize shared-project migrations, enabling permanent deletion in Development/Production, or destructive tests on real accounts.

## Safety invariants

| Rule | Enforcement |
| --- | --- |
| Shared DB never targeted | Dedicated Supabase project; connection host must equal `Deletion:IsolatedProjectHost` |
| Shared Auth/Storage never admin-deleted | JWT issuer + `Deletion:Privileged:ProjectUrl` must match the same host |
| Development User Secrets not loaded | `ASPNETCORE_ENVIRONMENT=DeletionIsolated` (User Secrets load only for `Development`) |
| Permanent deletion off by default | `appsettings.json` and the committed example keep `PermanentProcessingEnabled: false` |
| Startup / gate refuse mismatched hosts | `DeletionHostIdentity.EnsureSafeToEnable` + `ConfigurationDeletionProcessingGate` |
| Secrets stay out of git | `appsettings.DeletionIsolated.json` is gitignored |
| Retention unchanged | `DeletionPolicy.WaitingDays = 30` (team-approved) |

---

## Who does what

### Maria (organization owner) — Supabase Dashboard

1. Create a **new** Supabase project named **`SmartNutrition-Deletion-Lab`** (not the shared SmartNutrition project).
2. From **Project Settings → API / Database**, provide the operator (offline, not in chat):
   - Project URL: `https://<ISOLATED-PROJECT-REF>.supabase.co`
   - Project ref / host: `<ISOLATED-PROJECT-REF>.supabase.co`
   - Database connection string (URI or Npgsql `Host=…` form)
   - JWT issuer (usually `https://<ISOLATED-PROJECT-REF>.supabase.co/auth/v1`)
   - Audience (often `authenticated`)
   - Signing method (JWKS URL or HMAC key — match the project)
   - Publishable / anon key
   - **`service_role` (or secret) key** — server-only; never put in Expo
3. Auth settings for disposable users: disable email confirmation **or** be ready to confirm users in Dashboard → Authentication → Users.
4. Confirm Storage is available (bucket `nutrition-photos` can be created in Dashboard or via SQL in Phase B).

### Operator (local machine) — after Maria’s project exists

Follow Phase B steps below. Do **not** paste secrets into git or chat.

---

## Phase A artifacts (already in repo)

| File | Role |
| --- | --- |
| `appsettings.DeletionIsolated.example.json` | Committed template (`PermanentProcessingEnabled: false`, empty secrets) |
| `appsettings.DeletionIsolated.json` | Local only (gitignored) |
| `Properties/launchSettings.json` → `DeletionIsolated` | Env `DeletionIsolated`, port **5237** |
| Shared Development profiles | Port **5227** |
| `Deletion/DeletionHostIdentity.cs` | Host / environment guard |
| `Docs/implementation/configuration.md` | Key reference |

---

## Operator Phase B procedure (start only after Maria confirms the project)

### 1. Create local isolated config

```powershell
Copy-Item appsettings.DeletionIsolated.example.json appsettings.DeletionIsolated.json
```

Edit **only** `appsettings.DeletionIsolated.json`:

- Fill `ConnectionStrings:DefaultConnection` with the **lab** database string.
- Fill JWT issuer / audience / JWKS (or HMAC) for the **lab** project.
- Set `Authentication:SupabaseAuth:PublishableKey` to the **lab** publishable key.
- Set `Deletion:IsolatedProjectHost` to `<ISOLATED-PROJECT-REF>.supabase.co` (host only, no `https://`).
- Set `Deletion:Privileged:ProjectUrl` to `https://<ISOLATED-PROJECT-REF>.supabase.co`.
- Set `Deletion:Privileged:AuthAdminKey` to the **lab** `service_role` / secret key.
- Leave `"PermanentProcessingEnabled": false` until section 4 passes.

### 2. Auth Admin credential (isolated project only)

```powershell
# Values go in appsettings.DeletionIsolated.json (gitignored), not User Secrets Development store.
# Obtain from: Supabase Dashboard (SmartNutrition-Deletion-Lab) → Project Settings → API → service_role
# Never commit or paste the real key into chat.
```

Required keys:

- `Deletion:Privileged:AuthAdminKey`
- `Deletion:Privileged:ProjectUrl`
- `Deletion:IsolatedProjectHost`

Backend uses `DELETE {ProjectUrl}/auth/v1/admin/users/{userId}` with the admin key. Publishable keys are rejected.

### 3. Storage bucket

On the **lab** project only (Dashboard or SQL):

- Private bucket `nutrition-photos` (`public = false`)
- Owner-folder policies as in `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`
- After migrations: `Scripts/ApplyBodyPhotoStorageCleanupsRls.sql` if cleanup rows are used

### 4. SMTP + controlled test mailbox

```powershell
# In appsettings.DeletionIsolated.json — controlled mailbox only
# Deletion:CompletionEmail:SmtpHost / SmtpPort / EnableSsl / FromAddress / Username / Password
# Deletion:CompletionEmail:TestRecipientOverride = <controlled-test-mailbox@example.com>
```

Do not send test mail to a personal production address without explicit permission.

### 5. Host identity checks (required before migrate or enable)

```powershell
$env:ASPNETCORE_ENVIRONMENT = "DeletionIsolated"
$cfg = Get-Content .\appsettings.DeletionIsolated.json -Raw | ConvertFrom-Json
function Get-Host([string]$s) {
  if ([string]::IsNullOrWhiteSpace($s)) { return "<missing>" }
  try { return ([Uri]$s).Host } catch { return "<unparseable>" }
}
function Get-ConnHost([string]$cs) {
  if ([string]::IsNullOrWhiteSpace($cs)) { return "<missing>" }
  if ($cs -match '(?i)(?:Host|Server)\s*=\s*([^;]+)') { return $Matches[1].Trim() }
  return "<unknown>"
}
$dbHost = Get-ConnHost $cfg.ConnectionStrings.DefaultConnection
$issuerHost = Get-Host $cfg.Authentication.SupabaseJwt.Issuer
$projectHost = Get-Host $cfg.Deletion.Privileged.ProjectUrl
$expected = [string]$cfg.Deletion.IsolatedProjectHost
"Expected:   $expected"
"DB host:    $dbHost"
"Issuer:     $issuerHost"
"Project:    $projectHost"
"Flag:       $($cfg.Deletion.PermanentProcessingEnabled)"
# All three hosts must equal Expected, and must NOT be the shared project host.
# Flag must still be false here.
```

Also confirm:

- Launch profile is `DeletionIsolated` (port **5237**), not Development (**5227**).
- Committed `appsettings.json` still has `"PermanentProcessingEnabled": false`.

### 6. Apply migrations **only** to the lab database

```powershell
$env:ASPNETCORE_ENVIRONMENT = "DeletionIsolated"
dotnet run --no-launch-profile -- migrate-database
```

Uses `ConnectionStrings:DefaultConnection` from the isolated config. Target migration: `20261111170644_BodyPhotoStorageCleanups`.  
**Never** run this while Development secrets still point at the shared project.

### 7. Disposable test user

1. Create `delete-lab-<random>@…` in lab Auth (Dashboard or `POST /api/auth/signup` against port 5237).
2. Ensure `public."Users"` has `Role = 'User'`.
3. Optional: tiny profile + one `nutrition-photos/{userId}/` object for Storage proof.
4. Never use a real shared-project / iCloud account.

### 8. Enable permanent processing **only** in the local isolated file

After section 5–7:

```json
"PermanentProcessingEnabled": true
```

in **local** `appsettings.DeletionIsolated.json` only.

```powershell
dotnet run --launch-profile DeletionIsolated
```

If hosts do not match, startup throws and the processing gate stays off.

### 9. Controlled lifecycle checks

1. Request deletion (recent sign-in) → `Pending`, schedule ≈ +30 days.  
2. Cancel → account stays active.  
3. Request again.  
4. On **lab DB only**, set that request’s `ScheduledDeletionAt` to the past (do not wait 30 days; do not touch shared DB).  
5. Let the worker/processor run; verify delete/anonymize order, Storage cleanup, Auth user gone, completion email to controlled mailbox.  
6. Retry partial failures; confirm idempotency.  
7. Set `"PermanentProcessingEnabled": false` again (or delete the local file).

### 10. Commands to run after Maria confirms

```powershell
Copy-Item appsettings.DeletionIsolated.example.json appsettings.DeletionIsolated.json
# Edit lab values; keep PermanentProcessingEnabled false
# Run host checks (section 5)
$env:ASPNETCORE_ENVIRONMENT = "DeletionIsolated"
dotnet run --no-launch-profile -- migrate-database
# Create disposable user; optional seed data
# Set PermanentProcessingEnabled true in local file only
dotnet run --launch-profile DeletionIsolated
# Execute checklist; then set PermanentProcessingEnabled false
```

---

## What Phase A intentionally leaves for Phase B

- Creating `SmartNutrition-Deletion-Lab`
- Live DB migrate on that project
- Live Auth Admin / Storage / SMTP verification
- Full permanent-deletion lifecycle on a disposable lab account

## Related code

- Waiting period: `DeletionPolicy.WaitingDays = 30`
- Steps: `PersonalData` → `Storage` → `RetainedRecords` → `AuthAccount` → `Finalize`
- Inventory: `DeletionInventory` / `DeletionRetention.Production`
- Auth Admin: `SupabaseAuthUserDeleter` / `PrivilegedDeletionKey`
- Email: `DeletionCompletionEmail` (failure does not block `Completed`)
