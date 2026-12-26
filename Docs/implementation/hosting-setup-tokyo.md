# Hosting the API in India: setup steps

**Date:** 2026-12-25, updated 2026-12-26. **Status: the API runs in Azure and is measured. Steps 1–8 and 10 are done. The app was checked on a phone with this address for one start only; `.env` still has the old address (step 9).**

| | |
|---|---|
| Web app | `smartnutrition-api`, resource group `smartnutrition` |
| Address | `https://smartnutrition-api-awavahggefg7aaag.indiasouthcentral-01.azurewebsites.net` |
| Region and plan | India South Central, Linux, Basic B1, $13.14 a month from Maria's $100 student credit |
| Uploaded version | Commit `f846aa4` (2026-12-26, 23:45) |
| Next | Step 9, when the phone app should always use Azure |

## Why India

The app is slow because the API makes several trips to a database in Tokyo, and each takes about 0.25 s from Lebanon ([`performance-nfr002.md`](performance-nfr002.md), section 11). Maria chose the isolated project `oyfkgluxjnflnppkijyb` for the final version. It is in Tokyo (`ap-northeast-1`).

The first plan was to put the API in Tokyo too. Azure refused Japan East: the policy "Allowed resource deployment regions" allows this student account only Austria East, Denmark East, India South Central, Spain Central and Belgium Central. India is the closest of these to Tokyo. Fly.io has Tokyo but needs a bank card, which Maria cannot use. The database does not move.

**Measured on 2026-12-26:** about 99% of the measured read requests within 2 s, against 32–40% before. Details and limits: `performance-nfr002.md`, section 19.

## Before starting

- **Student account:** Azure for Students gives a $100 credit for 12 months without a bank card. It needs a full-time student aged 18 or older and a university email. Lebanon was not confirmed on the offer page.
- **Cost:** Azure showed $13.14 a month, so the credit lasts about 7 months. **Stopping the app does not stop the cost; deleting the plan does.**
- **This is a demo server.** Card, Whish and OMT payments are simulated there. Do not use real personal or medical data.

## Steps

### 1. Create the account (done)

Sign up at <https://azure.microsoft.com/free/students> with the university email.

### 2. Create the web app (done)

In <https://portal.azure.com>: **Create a resource → Web App**.

| Field | Value |
|---|---|
| Resource group | `smartnutrition` |
| Name | `smartnutrition-api` |
| Publish | Code |
| Runtime stack | .NET 10 (LTS). The package brings its own .NET 9, see "Notes" |
| Operating system | Linux |
| Region | **India South Central** |
| Pricing plan | **Basic B1** |
| Application Insights | No (billed separately) |

Check the price on the last page before choosing **Create**.

### 3. General settings (done)

**Settings → Configuration.** The startup command is under **Stack settings**, the other two under **General settings**:

| Setting | Value |
|---|---|
| Startup command | `chmod +x /home/site/wwwroot/SmartNutrition && cd /home/site/wwwroot && ./SmartNutrition` |
| Always On | **On**. Otherwise the app stops after 20 minutes without visitors, and its background jobs stop too |
| HTTPS Only | On |
| Monitoring → Health check | On, path `/health`, 10 minutes (since 2026-12-26, [`availability-nfr007.md`](availability-nfr007.md)). Saving it restarts the app |

### 4. Settings without secrets (done)

**Settings → Environment variables → App settings → Advanced edit.** These 20 entries are saved:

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

### 5. Secrets (done by Maria)

Four more **App settings**. Use **Add** for each, or **Advanced edit** for the whole list, then press **Apply** and **Confirm**; without these two nothing is saved. The values are in the local file `appsettings.Fr060Isolated.json`. **Never put them in chat, Git, a screenshot or this guide.**

| Name | Value |
|---|---|
| `Authentication__SupabaseAuth__PublishableKey` | The publishable key |
| `ConnectionStrings__DefaultConnection` | `DefaultConnection`, changed as below |
| `ConnectionStrings__UserConnection` | `UserConnection`, changed as below |
| `ConnectionStrings__TrustedConnection` | `TrustedConnection`, changed as below |

In each connection text, change `Port=5432` to **`Port=6543`** and add **`;No Reset On Close=true`** at the end. Without the second part, requests fail. Change only the Azure values, not the local file.

Optional: the AI and email settings (`NutritionAssistant__…`, `PaymentConfirmationEmail__…`). Without them those functions stay off or simulated. **AI settings can cost money and need approval first.**

### 6. Build the package (done)

From a clean Git copy, never from the working folder: a normal publish there would include `appsettings.Fr060Isolated.json` with the passwords.

1. `git archive HEAD` into a new empty folder.
2. `dotnet publish SmartNutrition.csproj -c Release -r linux-x64 --self-contained true -p:PublishReadyToRun=true` in that folder. The last option makes the first requests faster.
3. Pack the content with `tar -a -cf app.zip *` (Windows `tar`).
4. Check that the ZIP has no `appsettings.Fr060Isolated.json` and no `.env`.

### 7. Upload (done)

1. Open the web app's Kudu page: its address with `.scm` after the first part, then `/quickdeploy`.
2. **Browse Files** and choose `app.zip`.
3. Tick **Skip Server-Side Build (Pre Built App)**, then press **Deploy**.

### 8. Check

1. Stop the API on the computer, so that two servers do not run the same background jobs.
2. Open the app's address with `/health` at the end. Expected: `{"status":"ok","service":"SmartNutrition"}`.
3. If it does not answer, open **Log stream** in Azure. The app stops with a clear message when a setting is missing.
4. `/health` does not test the database. Sign in with a demo account to test it.

### 9. Point the app to the new address (Maria)

In the local `.env` (not in Git), with no `/` at the end:

```
EXPO_PUBLIC_API_ENV=presentation
EXPO_PUBLIC_API_URL=https://smartnutrition-api-awavahggefg7aaag.indiasouthcentral-01.azurewebsites.net
EXPO_PUBLIC_SUPABASE_URL=https://oyfkgluxjnflnppkijyb.supabase.co
EXPO_PUBLIC_SUPABASE_AUTH_ISSUER=https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1
```

Then run `npm run start:expo-only`. Plain `npm start` writes the development address back into `.env`.

### 10. Measure again

`node Scripts/measure-nfr002.js --group user --hosted --run` measures the Azure address. The script accepts only that address or an API on the same computer, and only GET requests. It needs the access token of a demo account in `NFR002_ACCESS_TOKEN`.

## Undo

Put the old `.env` values back. To stop the cost, delete the `smartnutrition` resource group. The refused first attempt also left an empty group, `DefaultResourceGroup-EJP`. The database is not affected.

## Notes

- **.NET 9 support ended on 10 November 2026.** Azure removes unsupported versions from its create page, so the package carries its own .NET 9. It gets no more security fixes. Moving to .NET 10 affects the whole project and needs its own decision.
- `Fr060Isolated` is used on purpose: at start it refuses every project except the isolated one, and it allows simulated payments.
- `ASPNETCORE_FORWARDEDHEADERS_ENABLED` lets the API see each visitor's address. Without it, the sign-in limit would count all visitors as one.

## Checked on 2026-12-25

- The Linux package builds, and its ZIP has no local settings file and no `.env`.
- That package started on Linux (Ubuntu 24.04 on Maria's computer) with the settings of step 4, the start command of step 3 (in a test folder) and fake keys and database addresses: `/health` 200, home page 200, protected request without sign-in 401. It did not contact Supabase.
- In Azure, the new web app answered with its default page (200) before the settings were added, about 0.17 s to connect from Lebanon.
- 2026-12-26: the uploaded API answered `/health` with 200 in Azure.
- 2026-12-26: demo accounts signed in and read data from the database through Azure.

- 2026-12-26: Maria checked the app on a phone with the Azure address, given as environment variables for one start: "All worked".
- 2026-12-26, 22:04: fourth version uploaded (NFR-008 server fixes). It listened 35 s after the restart was requested, its start-up steps reached the database without a failure, and requests without sign-in were refused with 401.
- 2026-12-26, 23:45: fifth version uploaded (faster Home, commit `f846aa4`). The new container started at 23:45:53 and listened at 23:46:18; its start-up steps reached the database without a failure, and requests without sign-in were refused with 401. While its files were replaced, the old version logged `BadImageFormatException` in a background payment check; the new version did not.

## Sources

[Student offer](https://azure.microsoft.com/en-us/pricing/offers/ms-azr-0170p) · [Azure prices](https://prices.azure.com/api/retail/prices) · [.NET on App Service](https://learn.microsoft.com/en-us/azure/app-service/configure-language-dotnetcore) · [Always On](https://learn.microsoft.com/en-us/azure/app-service/configure-common) · [ZIP upload](https://learn.microsoft.com/en-us/azure/app-service/deploy-zip) · [.NET support end](https://devblogs.microsoft.com/dotnet/dotnet-8-9-end-of-support/)
