# SmartNutrition â€” Google OAuth & Email Authentication

Supported sign-in methods:

- Email + password
- Google (Authorization Code + PKCE)

**Apple Sign-In is out of product scope and has been removed.** Do not re-enable Apple providers, native Apple plugins, or `AppleEnabled` flags.

## Flow summary

| Method | Mechanism |
|--------|-----------|
| Email/password | `POST /api/auth/signup`, `POST /api/auth/signin` |
| Google sign-in (browser) | Authorization Code + PKCE â†’ `GET /auth/v1/authorize` â†’ `POST /api/auth/oauth/exchange` |
| Google link (authenticated) | `POST /api/auth/oauth/link/start` â†’ Supabase `GET /user/identities/authorize` â†’ exchange |

Redirect scheme: `smartnutrition://auth/callback`

## Same-email automatic linking (platform limitation)

Supabase **automatically links** a Google identity to an existing user when the Google email matches a **verified** account email.

- Accept this during Google **sign-in** as documented Supabase behavior.
- There is **no** Dashboard toggle to disable automatic same-email linking.
- Manual Linking (beta) is separate: it enables **different-email** identity link via Profile after sign-in.
- SmartNutrition **never** merges two SmartNutrition user IDs or moves meal plans between users.

## Configuration keys

| Key | Meaning |
|-----|---------|
| `Authentication:SupabaseAuth:PublishableKey` | Lab/dev publishable or anon key (never secret/service_role) |
| `Authentication:SupabaseAuth:AllowedOAuthRedirectUris` | Exact redirect URIs allowed for OAuth exchange/link. Defaults to `smartnutrition://auth/callback` |
| `Authentication:SupabaseAuth:OAuth:GoogleEnabled` | Optional. Unset or `true`: follow the Auth project's live Google provider status (`GET /auth/v1/settings`, cached 60 s). `false`: keep Google off on this API. Google is never offered while the Auth project reports the provider disabled. |
| `Authentication:SupabaseAuth:OAuth:ManualLinkingEnabled` | Operator certifies Dashboard Manual Linking (beta) is on |

Expo (public only):

- `EXPO_PUBLIC_SUPABASE_URL` / `EXPO_PUBLIC_SUPABASE_AUTH_ISSUER` â€” project URL for authorize
- `EXPO_PUBLIC_API_URL` â€” SmartNutrition API
- `EXPO_PUBLIC_OAUTH_GOOGLE_ENABLED` â€” set `false` to force-hide Google in a build; **cannot** certify Google as on

## Google setup (external)

1. Google Cloud Console â†’ create/select project â†’ OAuth consent screen.
2. Create OAuth client (Web application for Supabase).
3. Authorized redirect URI (Google Cloud): `https://<project-ref>.supabase.co/auth/v1/callback`
   For OAuthLab this is exactly `https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/callback`.
   A `redirect_uri_mismatch` from Google almost always means this URI is missing or mistyped in the Web client.
4. Supabase Dashboard â†’ Authentication â†’ Providers â†’ Google â†’ enable; paste Client ID + Client Secret (server-side only).
5. Supabase Redirect URLs include the **app** deep link `smartnutrition://auth/callback` (this is `redirect_to`, not Googleâ€™s `redirect_uri`).
6. No API flag is needed: `/api/auth/oauth/readiness` reads the provider status from the Auth project, and the start script prints it (`Google sign-in: …`). Set `OAuth:GoogleEnabled=false` only to keep Google off on a specific API host.

Readiness reports `google.providerEnabled` and, when unavailable, `google.unavailableReason`: `provider_disabled` (turn on Google in the Dashboard for that project), `disabled_by_config`, `provider_status_unknown` (Supabase settings unreadable), or `auth_not_configured`. The sign-in screen shows the matching explanation instead of a Google button.

**Shared Development (`punnhqbwgvprdjrvtwpf`), 2026-12-10:** the Google provider is not enabled on this project (`/auth/v1/authorize?provider=google` → `Unsupported provider: provider is not enabled`). Google has only ever worked against the isolated project `oyfkgluxjnflnppkijyb` (OAuthLab / Fr060Isolated). Enabling it for shared accounts requires steps 1–5 for the shared project.
7. App env: `EXPO_PUBLIC_SUPABASE_URL=https://<project-ref>.supabase.co`

Flow: app â†’ Supabase `/auth/v1/authorize?redirect_to=smartnutrition://auth/callback` â†’ Google (`redirect_uri` = Supabase `/auth/v1/callback`) â†’ Supabase â†’ app deep link.

Never put Google client secrets in the mobile app.

## Client flow (high level)

1. Refresh server OAuth readiness.
2. Create PKCE pair + local state; store pending material (single-use).
3. Open Google via Supabase authorize in the system browser.
4. On return: validate callback (code required; state validated when present).
5. Exchange code via API; save session.
6. For link mode: refuse if Supabase user id changes (no merge).

## Manual linking & unlink

1. Authenticated user â†’ Profile â†’ Sign-in methods.
2. `POST /api/auth/oauth/link/start` with Bearer â†’ Supabase `user/identities/authorize` (Google only).
3. After exchange, user id must be unchanged; else revoke foreign session and keep original.
4. Unlink via Profile when another usable method remains (email/google).

## Environments

### Local development

1. API user-secrets / `appsettings.Development.json`: publishable key + JWT issuer (existing shared project).
2. Keep OAuth flags `false` in Development until explicitly approved for that host.
3. Copy `appsettings.OAuth.example.json` patterns into local secrets only when needed.

### OAuthLab (authentication-only)

Isolated launch profile for Google readiness against Auth project `oyfkgluxjnflnppkijyb`.
Does **not** load Development User Secrets and does **not** migrate the lab database.

See **`Docs/implementation/oauth-lab-environment.md`**.

```powershell
dotnet run --launch-profile OAuthLab
```

### Production

1. Requires explicit authorization before Google flags or Dashboard Google enablement.
2. Do not commit secrets.

## Manual testing checklist

### Automated-covered (no real providers)

- PKCE/state/callback validation
- Readiness gating (Google)
- Link start path uses identities/authorize
- Unlink last-method guard
- Logout Bearer + remoteRevoked
- Redirect allowlist / identity conflict mapping

### Requires real credentials + devices

**iPhone:** Google sign-in/up; session after restart; link/unlink Google; logout; email/password.
**Android:** Google sign-in/up; session; link; logout; email/password.
**Scenarios:** new/existing Google; password + matching verified Google email (auto-link); password + different Google email (manual link); identity already elsewhere; logout then login.

## Known limitations

- Same-email auto-link cannot be disabled in Supabase.
- Unlink concurrency guard is process-local.
- Production Google flags stay off until approved.
- Apple Sign-In is not supported.

## Key files

| Area | Path |
|------|------|
| Settings / readiness | `Auth/SupabaseAuthSettings.cs` |
| Auth service | `Auth/SupabaseAuthService.cs` |
| API | `Controllers/AuthController.cs` |
| Session | `src/session.js` |
| OAuth client | `src/lib/oauthClient.js` |
| Buttons | `src/components/AuthOAuthButtons.js` |
| Callback | `src/app/auth/callback.js` |
| Example config | `appsettings.OAuth.example.json` |
| OAuthLab env | `Docs/implementation/oauth-lab-environment.md`, `appsettings.OAuthLab.example.json` |
