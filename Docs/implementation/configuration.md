# Local configuration

Sensitive values stay in .NET User Secrets or the host environment. `appsettings.json` keeps `ConnectionStrings:DefaultConnection` empty. Do not add secrets there, in test fixtures, or in this file.

The project User Secrets id is `abe348d5-080e-414a-b333-8325bd67755a`. Development launch profiles set `ASPNETCORE_ENVIRONMENT=Development`, which loads those secrets. The design-time factory does not read them.

## Keys

| Key | Required to start the web app | Purpose |
| --- | --- | --- |
| `ConnectionStrings:DefaultConnection` | Yes | Owner connection. The tested login is `postgres`. Not for ordinary user data. |
| `Authentication:SupabaseJwt:Issuer` | Yes | Exact `iss` claim of the project's access tokens. |
| `Authentication:SupabaseJwt:Audience` | Yes | Expected audience. Confirm it in the Supabase project; it is often `authenticated`. |
| `Authentication:SupabaseJwt:Signing:Method` | Yes | `Hmac` or `Jwks`. There is no default. |
| `Authentication:SupabaseJwt:Signing:Algorithms` | Yes | JOSE names such as `HS256` or `RS256`. `none` is rejected. |
| `Authentication:SupabaseJwt:Signing:Key` | When method is `Hmac` | Shared HMAC secret. Minimum UTF-8 length is 32, 48, or 64 bytes for HS256, HS384, or HS512. |
| `Authentication:SupabaseJwt:Signing:JwksUri` | When method is `Jwks` | Absolute `https` URL. Fetched only when a bearer token is validated. |
| `Authentication:SupabaseJwt:ClockSkewSeconds` | No | Non-negative. Defaults to 60. |
| `Authentication:SupabaseAuth:PublishableKey` | No | Publishable (`sb_publishable_...`) or legacy anon key used by `POST /api/auth/signup` and `/api/auth/signin`. Without it those endpoints return 503. Secret and `service_role` keys stop startup. |
| `Authentication:SupabaseAuth:AllowedOAuthRedirectUris` | No | Exact redirect URIs allowed for OAuth exchange/link. Defaults to `smartnutrition://auth/callback`. |
| `Authentication:SupabaseAuth:OAuth:GoogleEnabled` | No | Unset (default) or `true`: Google sign-in follows the Auth project's live Google provider status. `false`: Google stays off on this API even if the provider is enabled. Production Google therefore follows the production project's Dashboard setting unless this is `false`. |
| `Authentication:SupabaseAuth:OAuth:ManualLinkingEnabled` | No | Set `true` only after Dashboard Manual Linking (beta) is enabled. Required before Profile link UI is available. Default `false`. Does **not** disable Supabase same-email automatic linking (no such Dashboard setting exists). See `appsettings.OAuth.example.json` and `Docs/implementation/oauth-authentication.md`. Apple Sign-In is out of scope and is not configured. |
| `OAuthLab:AuthOnly` | OAuthLab | When `true` (default in the OAuthLab template), the API uses a non-routable DB placeholder and skips the deletion worker. Authentication testing only — see `Docs/implementation/oauth-lab-environment.md`. |
| `ConnectionStrings:TrustedConnection` | No | Future password for `smartnutrition_trusted`. Leave it unset. |
| `Deletion:PermanentProcessingEnabled` | No | Defaults to false in `appsettings.json`. While false, the daily job claims nothing and deletes nothing. When true, due `Pending`/`Failed` requests are processed only if `ASPNETCORE_ENVIRONMENT=DeletionIsolated` and DB/JWT/project hosts match `Deletion:IsolatedProjectHost`. Keep this false on shared/default hosts. |
| `Deletion:IsolatedProjectHost` | When permanent processing is enabled | Exact isolated Supabase host (e.g. `abcd.supabase.co`). Required by `DeletionHostIdentity` before processing can run. |
| `Deletion:CompletionEmail:SmtpHost` | No | When set, registers SMTP completion mail. When missing, `UnconfiguredDeletionCompletionMailer` logs and returns not sent; processing still completes. Do not commit SMTP credentials. |
| `Deletion:CompletionEmail:SmtpPort` | No | Defaults to 587. |
| `Deletion:CompletionEmail:EnableSsl` | No | Defaults to true. |
| `Deletion:CompletionEmail:FromAddress` | When SMTP host is set | From address for completion notices. |
| `Deletion:CompletionEmail:Username` | No | SMTP username when the relay requires auth. |
| `Deletion:CompletionEmail:Password` | No | SMTP password. User Secrets / host env only. |
| `Deletion:CompletionEmail:TestRecipientOverride` | No | Optional controlled test mailbox. Prefer this over a personal address for verification. |
| `Deletion:Privileged:AuthAdminKey` | No | Server-only Auth/Storage admin key (`service_role` or equivalent). If it is missing, or it is a publishable key, cleanup stays unconfigured and processing fails at those steps. Put it in User Secrets. Do not put it in Expo or `appsettings.json`. |
| `Deletion:Privileged:ProjectUrl` | No | Absolute `https` project root. Optional when `Authentication:SupabaseJwt:Issuer` already points at the same project; the host is reused. Also used as the Supabase Storage project root for FR-006 body-photo uploads. |
| `NutritionAssistant:Endpoint` | No | OpenAI-compatible chat completions URL for FR-023 / FR-058. When missing (with ApiKey), `UnconfiguredNutritionAssistantProvider` is used; in-scope asks return 503. Never put this key in Expo. |
| `NutritionAssistant:ApiKey` | No | Server-only provider API key. User Secrets / host env only. Never send to the frontend. |
| `NutritionAssistant:Model` | No | Defaults to `gpt-4o-mini`. |
| `NutritionAssistant:TimeoutSeconds` | No | Defaults to 45. |

## FR-023 nutrition assistant provider

Without `NutritionAssistant:Endpoint` and `NutritionAssistant:ApiKey`, the API starts normally. Scope refusals (FR-059) still persist. Live nutrition answers need both values:

```powershell
dotnet user-secrets set "NutritionAssistant:Endpoint" "https://api.openai.com/v1/chat/completions"
dotnet user-secrets set "NutritionAssistant:ApiKey" "<PASTE_PROVIDER_KEY_HERE>"
# Optional:
dotnet user-secrets set "NutritionAssistant:Model" "gpt-4o-mini"
dotnet user-secrets set "NutritionAssistant:TimeoutSeconds" "45"
```

Do not commit provider keys. Do not add them to Expo or `appsettings.json`.

## FR-024 food photo vision provider

Food photo analysis uses OpenAI-compatible **vision** chat completions. It prefers `FoodPhotoAnalysis:Endpoint` / `ApiKey` / `Model` / `TimeoutSeconds`, and falls back to the same `NutritionAssistant:*` values when those are unset. Image requests send a `data:` URL content part; a text-only model without vision support will fail at the provider.

## FR-004 outstanding approvals and setup

- **Waiting period (approved):** `DeletionPolicy.WaitingDays = 30` (`ScheduleDeletion`). Team-approved: after a deletion request the account stays usable for **30 days**, and the user may cancel until permanent processing starts. Documented in the SRS (FR-004 + BR-029) and `Docs/implementation/remaining-work.md`.
- **Permanent processing:** keep `Deletion:PermanentProcessingEnabled=false` in `appsettings.json` and shared hosts. Enable only in an isolated disposable environment after Auth Admin is configured. Setup guide: `Docs/implementation/fr004-isolated-deletion-environment.md` (template: `appsettings.DeletionIsolated.example.json`; local file `appsettings.DeletionIsolated.json` is gitignored).
- **KnownApplicationUser:** registered but not applied to `AccountDeletionController` (or Profile/Sync/BodyAssessment). Applying it while `ConnectionStrings:UserConnection` is missing would reject every caller via `UnconfiguredApplicationRoleReader`. Regular-user-only deletion remains enforced in `DeletionService`.
- **Auth Admin secret (do not paste the value into chat):**

```powershell
# Obtain the service_role (or project secret) key from the Supabase Dashboard → Project Settings → API.
# Store it only in User Secrets. Never put it in Expo, git, or appsettings.json.
dotnet user-secrets set "Deletion:Privileged:AuthAdminKey" "<PASTE_SERVICE_ROLE_OR_SECRET_KEY_HERE>"
# Optional if issuer host is not enough:
dotnet user-secrets set "Deletion:Privileged:ProjectUrl" "https://<project-ref>.supabase.co"
```

- **Completion email secrets (controlled mailbox only):**

```powershell
dotnet user-secrets set "Deletion:CompletionEmail:SmtpHost" "<smtp-host>"
dotnet user-secrets set "Deletion:CompletionEmail:FromAddress" "<noreply@example.com>"
dotnet user-secrets set "Deletion:CompletionEmail:Username" "<smtp-user>"
dotnet user-secrets set "Deletion:CompletionEmail:Password" "<smtp-password>"
dotnet user-secrets set "Deletion:CompletionEmail:TestRecipientOverride" "<controlled-test-mailbox@example.com>"
```

## FR-006 body assessment photos

- Uploads go to the private `nutrition-photos` bucket under `{userId}/…` using the signed-in user’s JWT (Storage RLS).
- Allowed images: JPEG, PNG, WebP; maximum 5 MiB; Front / Side / Back only.
- Previews and reopen: `GET /api/account/body-assessments/latest` (and get-by-id) return short-lived **signed** preview URLs created with the same user JWT via Storage `object/sign`. Default expiry is **900 seconds**. The bucket stays private; Expo never receives a service-role or admin key.
- Remove / replace: `DELETE /api/account/body-assessments/{id}/photos/{view}` removes one view. Replacement uses the existing upload endpoint. The UI updates a view’s preview only after a successful response; failed replace keeps the previous preview and DB row.
- Remove consistency: DB remove and a durable `BodyPhotoStorageCleanups` row are committed together. Storage delete is then attempted with the user JWT + `MediaPathGuard`. **200** = Storage delete confirmed. **202** = assessment no longer shows the photo, but Storage cleanup is still `Pending` (retry via `POST …/photo-cleanups/{cleanupId}/retry`). The same durable queue is used when a **replacement** upload succeeds but deleting the previous Storage object fails (**202** with the new photo kept). Retries are idempotent (including already-deleted Storage objects) and owner-scoped. Migration `20261111170644_BodyPhotoStorageCleanups` and companion RLS `Scripts/ApplyBodyPhotoStorageCleanupsRls.sql` were applied on the shared database. `DatabaseMigrationRunner.TargetMigration` is pinned to `20261113193000_BodyAssessmentPhotoRetentionDecision` (FR-007 `PhotoRetentionDecidedAt`). Apply that migration to shared Supabase only after team approval; see `Docs/implementation/body-photo-retention-fr007.md`.
- The AI provider registered in Development is **simulated**: it does not inspect photos. Results are labeled simulated. Do not register a real body-analysis provider until a later approved task.
- If Supabase Storage is unreachable or the project URL cannot be resolved, uploads return 503 with a clear error. No local disk store and no fake success.
- Expo web uses a file input; Android/iOS use `expo-image-picker` against the media library. Client and server both enforce JPEG/PNG/WebP and the 5 MiB limit.
- **Device API connectivity:** use one-command startup `Scripts/start-smartnutrition-dev.ps1` (detects LAN IP, starts API `:5227` + proxy `:5228`, writes `.env`, starts Expo). Full guide: [api-connectivity-and-presentation-setup.md](api-connectivity-and-presentation-setup.md). Native devices use `EXPO_PUBLIC_API_URL=http://<lan-ip>:5228`. Web uses `http://localhost:5227` in development. Never put Auth admin or Storage privileged keys in Expo.
- Privacy verification: confirm in the Supabase dashboard that `nutrition-photos` is private and matches `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`. **2026-11-11 (later):** project host is Healthy/reachable again; assigned-dietitian Storage SELECT remains intentional per team. Live RLS proof still requires a signed-in upload against the private bucket (automated suite uses in-memory fakes, not live Storage).

The Supabase project URL is not a separate app setting. The issuer and JWKS URL identify the Auth project, and the sign-up and sign-in endpoints call Supabase Auth at the issuer URL. Do not store the service-role key.

## Check that a value is present

`dotnet user-secrets list` prints secret values. Do not use it that way. From the project directory:

```powershell
$secrets = dotnet user-secrets list --json | ConvertFrom-Json
$secrets.PSObject.Properties | ForEach-Object {
  '{0}: {1}' -f $_.Name, $(if ([string]::IsNullOrWhiteSpace([string]$_.Value)) { 'missing' } else { 'present' })
}
```

Startup also names a missing key without printing its value. A missing `DefaultConnection` throws before the site listens. A missing JWT setting throws from `SupabaseJwtSettings` with the key name.

## Auth and database setup that stays manual

1. `migrate-database` applies through `20261031210000_RetentionLinkAnonymization`. That adds cancellation columns and leaves an existing deletion request `Unreviewed`, with no schedule. It does not delete accounts or enable permanent deletion. Do not use `dotnet ef database update`; the design-time factory refuses to open a connection.
2. Create `smartnutrition_trusted` only when applying `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`. See `security-sql-review.md`.
3. Set that role's password with `psql` `\password`, not with SQL in the editor or a command line.
4. Store that password later under `ConnectionStrings:TrustedConnection` only.
5. Do not point `DefaultConnection` at `smartnutrition_trusted` or at a user-scoped role.

## Local validation

These commands do not connect to Supabase:

```powershell
dotnet build SmartNutrition.sln --nologo
dotnet test SmartNutrition.Tests\SmartNutrition.Tests.csproj --nologo
dotnet ef migrations has-pending-model-changes --context ApplicationDbContext --no-build
```

The migration command uses the offline factory. If it tries to open a connection, the factory throws. `migrate-database` is a separate explicit command and is not part of validation.

Tests under `SmartNutrition.Tests` are local. They use fake signing material and do not open a database. They do not show that live row-level security isolates users.
