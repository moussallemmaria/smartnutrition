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

1. Keep the seven applied migrations as they are. Do not run `dotnet ef database update`.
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
