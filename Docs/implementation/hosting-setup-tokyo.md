# Hosting the API in Tokyo: setup steps

**Date:** 2026-12-25. **Status: not deployed. Azure for Students refused Japan East.**

> **Result of the first attempt (2026-12-25).** Maria's student account is active ($100 credit). Creating the web app in Japan East was refused by the policy "Allowed resource deployment regions". It allows only Austria East, Denmark East, India South Central, Spain Central and Belgium Central. None is near Tokyo, so the Azure steps below cannot be used with the database in Tokyo.
>
> **Proposed instead: Fly.io, which has Tokyo.** A 512 MB server there costs about $4.83 a month if it runs all the time ($3.69 × 1.31 for Tokyo). The Free plan covers $5 of usage a month but needs a bank card. If usage passes $5, the whole month is billed. Not checked: whether 512 MB is enough. The settings in steps 4 and 5 stay the same; the other steps need a Fly.io version. Sources: [prices](https://fly.io/docs/about/pricing/), [Free plan](https://fly.io/docs/about/free-trial/).

## Why Tokyo

The app is slow because the API makes several trips to a database in Tokyo, and each takes about 0.25 s ([`performance-nfr002.md`](performance-nfr002.md), section 11). Maria chose the isolated project `oyfkgluxjnflnppkijyb` for the final version. It is in Tokyo (`ap-northeast-1`), so the API goes there too and the database does not move.

**Expected, not measured:** about 0.3–0.6 s for most requests.

## Before starting

- **Student account:** Azure for Students gives a $100 credit for 12 months without a bank card. It needs a full-time student aged 18 or older and a university email. Lebanon was not confirmed on the offer page.
- **Region:** student accounts may use only some regions. If Japan East is refused, stop at step 2; Fly.io also has Tokyo.
- **Cost:** a Linux B1 plan in Japan East is $0.019 per hour, about $14 a month, so the credit lasts about 7 months. **Stopping the app does not stop the cost; deleting the plan does.**
- **This is a demo server.** Card, Whish and OMT payments are simulated there. Do not use real personal or medical data.

## Steps

### 1. Create the account (Maria)

Sign up at <https://azure.microsoft.com/free/students> with the university email.

### 2. Create the web app (Maria)

In <https://portal.azure.com>: **Create a resource → Web App**.

| Field | Value |
|---|---|
| Resource group | New: `smartnutrition` |
| Name | Free choice; it becomes part of the address |
| Publish | Code |
| Runtime stack | .NET 10 (LTS). The package brings its own .NET 9, see "Notes" |
| Operating system | Linux |
| Region | **Japan East** |
| Pricing plan | **Basic B1** |

Check the price on the last page before choosing **Create**.

### 3. General settings (Maria)

**Settings → Configuration → General settings** (names can differ a little):

| Setting | Value |
|---|---|
| Startup command | `chmod +x /home/site/wwwroot/SmartNutrition && cd /home/site/wwwroot && ./SmartNutrition` |
| Always On | **On**. Otherwise the app stops after 20 minutes without visitors, and its background jobs stop too |
| HTTPS Only | On |

### 4. Settings without secrets (Maria)

**Settings → Environment variables → App settings → Advanced edit.** Add these entries to the list and keep any that are already there:

```json
[
  { "name": "ASPNETCORE_ENVIRONMENT", "value": "Fr060Isolated", "slotSetting": false },
  { "name": "ASPNETCORE_URLS", "value": "http://+:8080", "slotSetting": false },
  { "name": "WEBSITES_PORT", "value": "8080", "slotSetting": false },
  { "name": "ASPNETCORE_FORWARDEDHEADERS_ENABLED", "value": "true", "slotSetting": false },
  { "name": "SCM_DO_BUILD_DURING_DEPLOYMENT", "value": "false", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__Issuer", "value": "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__Audience", "value": "authenticated", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__ClockSkewSeconds", "value": "60", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__Signing__Method", "value": "Jwks", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__Signing__Algorithms__0", "value": "ES256", "slotSetting": false },
  { "name": "Authentication__SupabaseJwt__Signing__JwksUri", "value": "https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1/.well-known/jwks.json", "slotSetting": false },
  { "name": "Authentication__SupabaseAuth__AllowedOAuthRedirectUris__0", "value": "smartnutrition://auth/callback", "slotSetting": false },
  { "name": "Authentication__SupabaseAuth__OAuth__GoogleEnabled", "value": "true", "slotSetting": false },
  { "name": "Authentication__SupabaseAuth__OAuth__ManualLinkingEnabled", "value": "true", "slotSetting": false },
  { "name": "Deletion__PermanentProcessingEnabled", "value": "false", "slotSetting": false },
  { "name": "DevelopmentPremium__Enabled", "value": "false", "slotSetting": false },
  { "name": "AppointmentBooking__IsolatedTestDepositsEnabled", "value": "true", "slotSetting": false },
  { "name": "Payments__Methods__Card", "value": "Simulated", "slotSetting": false },
  { "name": "Payments__Methods__Whish", "value": "Simulated", "slotSetting": false },
  { "name": "Payments__Methods__OMT", "value": "Simulated", "slotSetting": false }
]
```

### 5. Secrets (Maria only)

Add four more **App settings** one by one. The values are in the local file `appsettings.Fr060Isolated.json`. **Never put them in chat, Git, a screenshot or this guide.**

| Name | Value |
|---|---|
| `Authentication__SupabaseAuth__PublishableKey` | The publishable key |
| `ConnectionStrings__DefaultConnection` | `DefaultConnection`, changed as below |
| `ConnectionStrings__UserConnection` | `UserConnection`, changed as below |
| `ConnectionStrings__TrustedConnection` | `TrustedConnection`, changed as below |

In each connection text, change `Port=5432` to **`Port=6543`** and add **`;No Reset On Close=true`** at the end. Without the second part, requests fail. Change only the Azure values, not the local file.

Optional: the AI and email settings (`NutritionAssistant__…`, `PaymentConfirmationEmail__…`). Without them those functions stay off or simulated. **AI settings can cost money and need approval first.**

### 6. Build the package (Claude)

From a clean Git copy, never from the working folder: a normal publish there would include `appsettings.Fr060Isolated.json` with the passwords.

1. `git archive HEAD` into a new empty folder.
2. `dotnet publish SmartNutrition.csproj -c Release -r linux-x64 --self-contained true` in that folder.
3. Pack the content with `tar -a -cf app.zip *` (Windows `tar`).
4. Check that the ZIP has no `appsettings.Fr060Isolated.json` and no `.env`.

### 7. Upload (Maria)

In the Azure portal open **Cloud Shell** (Bash), upload `app.zip`, then run with the chosen name:

```bash
az webapp deploy --resource-group smartnutrition --name YOUR-APP-NAME --src-path app.zip --type zip
```

### 8. Check

1. Stop the API on the computer, so that two servers do not run the same background jobs.
2. Open the app's address with `/health` at the end. Expected: `{"status":"ok","service":"SmartNutrition"}`.
3. If it does not answer, open **Log stream** in Azure. The app stops with a clear message when a setting is missing.
4. `/health` does not test the database. Sign in with a demo account to test it.

### 9. Point the app to the new address (Maria)

In the local `.env` (not in Git), with the real address and no `/` at the end:

```
EXPO_PUBLIC_API_ENV=presentation
EXPO_PUBLIC_API_URL=https://YOUR-APP-ADDRESS
EXPO_PUBLIC_SUPABASE_URL=https://oyfkgluxjnflnppkijyb.supabase.co
EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1
```

Then run `npm run start:expo-only`. Plain `npm start` writes the development address back into `.env`.

### 10. Measure again

`Scripts/measure-nfr002.js` accepts only an API on the same computer. It needs a small change before it can measure the hosted address.

## Undo

Put the old `.env` values back. To stop the cost, delete the `smartnutrition` resource group. The database is not affected.

## Notes

- **.NET 9 support ended on 10 November 2026.** Azure removes unsupported versions from its create page, so the package carries its own .NET 9. It gets no more security fixes. Moving to .NET 10 affects the whole project and needs its own decision.
- `Fr060Isolated` is used on purpose: at start it refuses every project except the isolated one, and it allows simulated payments.
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED` lets the API see each visitor's address. Without it, the sign-in limit would count all visitors as one.

## Checked on 2026-12-25

- The Linux package builds, and its ZIP has no local settings file and no `.env`.
- That package started on Linux (Ubuntu 24.04 on Maria's computer) with the settings of step 4, the start command of step 3 (in a test folder) and fake keys and database addresses: `/health` 200, home page 200, protected request without sign-in 401. It did not contact Supabase.

**Not checked:** anything in Azure, including its own handling of the port; the package with the real database; the app on a phone with a hosted address.

## Sources

[Student offer](https://azure.microsoft.com/en-us/pricing/offers/ms-azr-0170p) · [Azure prices](https://prices.azure.com/api/retail/prices) · [.NET on App Service](https://learn.microsoft.com/en-us/azure/app-service/configure-language-dotnetcore) · [Always On](https://learn.microsoft.com/en-us/azure/app-service/configure-common) · [ZIP upload](https://learn.microsoft.com/en-us/azure/app-service/deploy-zip) · [.NET support end](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)
