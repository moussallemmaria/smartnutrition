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
| `ConnectionStrings:TrustedConnection` | No | Future password for `smartnutrition_trusted`. Leave it unset. |
| `Deletion:PermanentProcessingEnabled` | No | Defaults to false in `appsettings.json`. While false, the daily job claims nothing and deletes nothing. When true, due `Pending` requests are processed: eligible personal data is deleted; medical, billing, and care rows are anonymized; Auth and storage cleanup need the privileged key. Keep this false on the shared project until Supabase Auth resolves and an admin key is set. |
| `Deletion:CompletionEmail:SmtpHost` | No | Not read. No email provider is registered, so the completion call returns not sent. Do not commit SMTP credentials. |
| `Deletion:Privileged:AuthAdminKey` | No | Server-only Auth/Storage admin key. If it is missing, or it is a publishable key, cleanup stays unconfigured and processing fails at those steps. Put it in User Secrets. Do not put it in Expo or `appsettings.json`. |
| `Deletion:Privileged:ProjectUrl` | No | Absolute `https` project root. Optional when `Authentication:SupabaseJwt:Issuer` already points at the same project; the host is reused. Also used as the Supabase Storage project root for FR-006 body-photo uploads. |

## FR-006 body assessment photos

- Uploads go to the private `nutrition-photos` bucket under `{userId}/…` using the signed-in user’s JWT (Storage RLS).
- Allowed images: JPEG, PNG, WebP; maximum 5 MiB; Front / Side / Back only.
- Previews and reopen: `GET /api/account/body-assessments/latest` (and get-by-id) return short-lived **signed** preview URLs created with the same user JWT via Storage `object/sign`. Default expiry is **900 seconds**. The bucket stays private; Expo never receives a service-role or admin key.
- Remove / replace: `DELETE /api/account/body-assessments/{id}/photos/{view}` removes one view. Replacement uses the existing upload endpoint. The UI updates a view’s preview only after a successful response; failed replace keeps the previous preview and DB row.
- Remove consistency: DB remove and a durable `BodyPhotoStorageCleanups` row are committed together. Storage delete is then attempted with the user JWT + `MediaPathGuard`. **200** = Storage delete confirmed. **202** = assessment no longer shows the photo, but Storage cleanup is still `Pending` (retry via `POST …/photo-cleanups/{cleanupId}/retry`). The same durable queue is used when a **replacement** upload succeeds but deleting the previous Storage object fails (**202** with the new photo kept). Retries are idempotent (including already-deleted Storage objects) and owner-scoped. Migration `20261111170644_BodyPhotoStorageCleanups` and companion RLS `Scripts/ApplyBodyPhotoStorageCleanupsRls.sql` were applied on the shared database. `DatabaseMigrationRunner.TargetMigration` remains pinned to that migration id.
- The AI provider registered in Development is **simulated**: it does not inspect photos. Results are labeled simulated. Do not register a real body-analysis provider until a later approved task.
- If Supabase Storage is unreachable or the project URL cannot be resolved, uploads return 503 with a clear error. No local disk store and no fake success.
- Expo web uses a file input; Android/iOS use `expo-image-picker` against the media library. Client and server both enforce JPEG/PNG/WebP and the 5 MiB limit.
- Native devices reach the local API through the Metro host on port **5228** (`Scripts/dev-api-proxy.js`) unless `EXPO_PUBLIC_API_URL` is set. Web uses `http://localhost:5227` in development. Never put Auth admin or Storage privileged keys in Expo.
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
