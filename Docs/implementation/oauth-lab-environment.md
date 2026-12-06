# OAuthLab â€” Isolated Google OAuth test environment

**Scope of this scaffolding:** authentication-only configuration and launch path for lab Auth project `oyfkgluxjnflnppkijyb`.
**Not in scope:** full application testing against a migrated database, Apple Sign-In, production flags, or shared-project credentials.

This document does **not** authorize connecting OAuthLab to the shared SmartNutrition database (`punnhqbwgvprdjrvtwpf`) or running `migrate-database` against the lab.

Supported authentication methods in this lab: **Google** and **email/password**. Apple Sign-In has been removed from product scope.

## Safety invariants

| Rule | Enforcement |
| --- | --- |
| Shared Auth/DB never targeted | Issuer/JWKS/connection must not contain `punnhqbwgvprdjrvtwpf` |
| Lab Auth only | JWT issuer + JWKS must be `oyfkgluxjnflnppkijyb` |
| Development User Secrets not loaded | `ASPNETCORE_ENVIRONMENT=OAuthLab` (User Secrets load only for `Development`) |
| Auth-only by default | `OAuthLab:AuthOnly=true` â†’ non-routable DB placeholder; deletion worker off |
| No lab migrations from this profile | `migrate-database` refused when environment is `OAuthLab` |
| Secrets stay out of git | `appsettings.OAuthLab.json` is gitignored |
| Apple Sign-In removed | No `AppleEnabled` flag, Apple plugins, or Apple OAuth endpoints |
| Redirect URI explicit | `smartnutrition://auth/callback` |

## What each environment targets

| Environment | Supabase Auth / JWT | Application database |
| --- | --- | --- |
| **Development** | Shared project `punnhqbwgvprdjrvtwpf` via User Secrets | Shared project DB (unchanged) |
| **OAuthLab** | Lab project `oyfkgluxjnflnppkijyb` via gitignored `appsettings.OAuthLab.json` | AuthOnly placeholder by default â€” **not** full app data |
| **DeletionIsolated** | Isolated deletion lab (separate profile) | Isolated deletion lab only |
| **Production** | Unchanged â€” do not point OAuthLab here | Unchanged |

## Authentication-only vs full app testing

| Mode | When | What works | What does not |
| --- | --- | --- | --- |
| **Authentication-only** (default) | `OAuthLab:AuthOnly=true`, empty `DefaultConnection` | Health, JWT validation config, Auth HTTP to lab, OAuth readiness/exchange once Google + publishable key are set | Meal plans, profiles, deletions, and any endpoint that needs application tables |
| **Full app** | Not provided by this scaffolding | â€” | Requires a migrated lab (or other) database â€” **out of scope**; do not run migrations from OAuthLab |

## Artifacts

| File | Role |
| --- | --- |
| `appsettings.OAuthLab.example.json` | Committed template (`GoogleEnabled: true`, AuthOnly; no Apple keys) |
| `appsettings.OAuthLab.json` | Local only (gitignored) |
| `Properties/launchSettings.json` â†’ `OAuthLab` | Env `OAuthLab`, bind **`0.0.0.0:5247`** (LAN-reachable) |
| `.env.oauthlab.example` | Expo lab URL + API port template (copy to `.env`) |
| `Auth/OAuthLabEnvironment.cs` | Host / project-ref gate |
| Shared Development profiles | Port **5227** â€” leave unchanged |

## Operator setup (local)

### 1. Create local OAuthLab config

```powershell
Copy-Item appsettings.OAuthLab.example.json appsettings.OAuthLab.json
```

Edit **only** `appsettings.OAuthLab.json`:

- Set `Authentication:SupabaseAuth:PublishableKey` to the **lab** publishable (`sb_publishable_...`) or anon key.
- Leave JWT issuer / JWKS pointing at `oyfkgluxjnflnppkijyb`.
- Leave `OAuth:GoogleEnabled=true` and `ManualLinkingEnabled=true` for lab Auth testing.
- Leave `OAuthLab:AuthOnly=true` and `DefaultConnection` empty for authentication-only testing.
- Never paste shared-project connection strings or secret/service_role keys into Expo.

### 2. Dashboard / Google Cloud prerequisites (lab project only)

On Supabase project **oyfkgluxjnflnppkijyb**:

1. Enable **Google** provider; paste the Google Cloud **Web** client ID + secret (server-side only).
2. In Supabase Auth URL configuration, allow the app deep link `smartnutrition://auth/callback`.
3. Enable **Manual Linking (beta)** if testing Profile link flows.
4. Leave the Apple provider disabled in the Dashboard (unused by the app).

In **Google Cloud Console â†’ Google Auth Platform â†’ Clients â†’ (SmartNutrition Supabase OAuth Web client) â†’ Authorized redirect URIs**, add exactly:

`https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/callback`

That is what Google receives as `redirect_uri` (set by Supabase). Do **not** put `smartnutrition://auth/callback` in Google Cloud Authorized redirect URIs â€” that deep link is only Supabaseâ€™s `redirect_to` / final app return.

### 3. Launch the API

```powershell
dotnet run --launch-profile OAuthLab
```

API listens on **`http://0.0.0.0:5247`** (reachable on the PC LAN IP).
Development User Secrets are **not** loaded.

Smoke-check (no secrets printed):

```powershell
Invoke-RestMethod http://127.0.0.1:5247/health
Invoke-RestMethod http://127.0.0.1:5247/api/auth/oauth/readiness
# From iPhone Safari (after firewall allow â€” see below):
# http://<pc-lan-ip>:5247/health
```

With a valid lab publishable key configured, readiness should report Google sign-in available. There is no Apple readiness field.

### 4. Point Expo at OAuthLab

```powershell
Copy-Item .env.oauthlab.example .env
```

Set `EXPO_PUBLIC_API_URL=http://<pc-lan-ip>:5247` for a physical device. Restart Metro with **`npm run start:expo-only`** (do not use `npm start`, which rewrites `.env` for Development).

`app.config.js` exposes `extra.supabaseUrl` / `extra.supabaseAuthIssuer` from those public env vars so OAuth authorize URLs use the lab project.

### 5. iPhone LAN firewall (approval required â€” do not apply silently)

Narrow Private-profile rule only (same pattern as `Scripts/Setup-DevFirewall.ps1`):

```powershell
# Elevated PowerShell â€” review before running
New-NetFirewallRule `
  -DisplayName "SmartNutrition OAuthLab API TCP 5247" `
  -Direction Inbound `
  -Action Allow `
  -Protocol TCP `
  -LocalPort 5247 `
  -Profile Private `
  -Description "SmartNutrition OAuthLab local Wi-Fi testing only. Private profile. Not for Public."
```

Scope: inbound TCP **5247**, **Private** profile only. Does not open Public, does not disable the firewall, does not touch 5227/5228 Development rules.

### 6. iOS HTTPS / ATS (inspection)

Preferred: a trusted **HTTPS** local endpoint (mkcert/LAN cert installed on the phone, or an approved HTTPS tunnel). Not provisioned in this scaffolding.

Narrowest development-only alternative if HTTPS is unavailable: iOS `NSAllowsLocalNetworking` (local network cleartext only â€” **not** `NSAllowsArbitraryLoads`). Not applied yet; requires explicit approval because it touches the iOS Info.plist used by native builds. Production must not ship broad ATS weakening.

Google OAuth redirect remains `smartnutrition://auth/callback` (custom scheme; needs a development build, not Expo Go).

## Explicit non-goals

- Do not run `dotnet run -- migrate-database` under OAuthLab (refused).
- Do not copy Development User Secrets into OAuthLab.
- Do not claim the entire mobile/API application is ready for end-to-end product testing in this environment.
- Do not re-introduce Apple Sign-In.

## Remaining blockers for a real iPhone Google sign-in test

1. Approve/apply the Private-profile firewall rule for TCP **5247** (section 5).
2. Confirm iPhone Safari can open `http://<pc-lan-ip>:5247/health`.
3. Resolve ATS/HTTPS for the custom development build (section 6) if cleartext LAN calls fail.
4. Install a **SmartNutrition iOS development build** (`eas.json` profile `development`) â€” Expo Go cannot own `smartnutrition://`.
5. An **Apple Developer Program** membership may still be required by Apple for EAS device installs / provisioning (platform requirement for iOS builds â€” unrelated to Sign in with Apple).
6. Lab Dashboard Google provider + redirect `smartnutrition://auth/callback` (operator-side).

Auth-only: meal-plan / profile DB features remain out of scope without lab migrations.
