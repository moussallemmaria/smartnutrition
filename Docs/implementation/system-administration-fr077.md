# FR-077 System Administration

**Status: CV (complete and verified), isolated prototype scope.** Moved IT → CV on 2026-12-21.
- **Implementation:** all 14 roadmap parts are implemented and covered by automated tests.
- **Database:** all six FR-077 database scripts are applied to the isolated project. Scripts 1–3 were already there, and 4–6 were applied with owner approval on 2026-12-21 (see "Database scripts on the isolated project").
- **Live verification:** the owner tested every admin area on a phone (Expo Go), signed in as the System Administrator against the isolated API (see "Live verification (completed 2026-12-21)").
- **Scope and exceptions:** the scope decision and three verification exceptions were accepted by the owner (see "Approved scope decision" and "Known limitations and accepted exceptions").
- **Not committed:** nothing is committed yet; that needs owner approval.

**SRS (FR-077):** "The system shall provide authorized administrators with management functions for users, dietitians,
clinics, food/recipe data, restaurant data, AI-related settings, payments, reports, notifications, accounts, and
platform activity." Acceptance: "An authorized system administrator can access and manage the permitted platform-level
resources."

Business rules: BR-106 to BR-116. BR-115/BR-116 are written in
[`business-rules-fr077-catalog.md`](../requirements/business-rules-fr077-catalog.md); BR-107 to BR-114 are cited in the
code (suspension BR-108–BR-110, audit log BR-114) but not yet written in a requirements document.

## Roadmap and what each part delivered

| Part | Feature | Status | Main files |
|---|---|---|---|
| 1–8 | Admin overview, user directory, account suspension and reactivation (with safeguards), suspended-account enforcement, permanent admin audit log, clinic directory, creation and manager assignment | Implemented and tested in earlier sessions; the per-part evidence is not repeated here | `Controllers/AdminOverviewController.cs`, `AdminUsersController.cs`, `AdminAccountStatusController.cs`, `AdminClinicsController.cs`; `Admin/AdminAuditService.cs`, `AdminAccountSuspensionService.cs`; `src/app/admin/overview.js`, `users.js`, `clinics.js` |
| 9A–9D | Catalog retirement, food and meal catalog backend (BR-115, BR-116), retired items kept out of recommendations | Implemented and tested | `Admin/AdminFoodCatalogService.cs`, `AdminMealCatalogService.cs`; `Scripts/ApplyCatalogRetirement.sql` |
| 9E / 11 | Restaurants and dishes, backend and frontend | Implemented and tested | `src/app/admin/restaurants.js`, `dishes.js` |
| 10 | Foods and Meals/Recipes frontend | Implemented 2026-12-21 | `src/app/admin/foods.js`, `meals.js`, `src/components/AdminCatalogScreen.js`, `src/lib/adminCatalogUi.js`, `src/api/adminCatalog.js` |
| 12 | AI settings backend, database write protection and frontend | Implemented 2026-12-21 | `Admin/AdminAiSettingsService.cs`, `Controllers/AdminAiSettingsController.cs`, `src/app/admin/ai-settings.js` |
| 13 | Read-only audit log viewer, backend and frontend | Implemented 2026-12-21 | `Admin/AdminAuditLogQueryService.cs`, `Controllers/AdminAuditLogController.cs`, `src/app/admin/audit-log.js` |
| 14 | Final integration, regression and this document | Done 2026-12-21 | this file |

Related admin work from other FRs reached from the same System Admin home: dietitian applications (FR-076, CV) and
platform clinic fees (FR-075, CV).

### Approved scope decision (owner-approved 2026-12-21, confirmed at closure)

The SRS lists payments, reports, notifications and platform activity among the managed resources, and its acceptance
criterion speaks of the *permitted* platform-level resources. At closure the owner confirmed that the current
implementation is sufficient for these four areas:
- **Reports:** the overview statistics and count breakdowns are enough. No detailed period report or export is required.
- **Payments:** payment status counts plus platform fee management (FR-075) are enough. No separate list of individual payments is required.
- **Notifications:** monitoring sent and unsent notifications in the admin overview is enough. Delivering notifications to users, and the remaining notification types, belong to FR-079. No separate admin notification-management or broadcast screen is required.
- **Platform activity:** read-only oversight through the overview and the audit log.

How each area is met:

| SRS area | FR-077 scope | Implemented by |
|---|---|---|
| Payments | Read-only overview and fee management | Overview payment counts by status; platform clinic fee schedule and waiver (FR-075) |
| Reports | Overview statistics | Overview counts: users, dietitians, pending applications, clinics, appointments, payments, clinic fees, notifications |
| Notifications | Read-only status; managing notifications belongs to FR-079 | Overview counts of notifications sent and not sent |
| Platform activity | Read-only oversight | Overview and the read-only audit log (Part 13) |

### Part 10: Foods and Meals/Recipes

- **Shared behaviour:** search by name, an All/Active/Retired filter and paging.
  - Create and edit active items; retire and reactivate after a confirmation. There is no delete.
  - One change at a time, never retried.
  - Every state is handled: loading, validation, access denied, session ended, unavailable, not found, conflict (the server's reason is shown) and server error.
- **Foods:** name, nutrients per 100 g and allergens. A new food must declare its allergens (possibly none); an edit sends them only when they change.
- **Meals:**
  - Fields: meal type, nutrients, serving size, instructions, dietary preferences and cuisines.
  - Ingredients are picked from a search of active foods.
  - **BR-115:** a meal used in a plan or food log offers only Retire, with an explanation.
  - **BR-116:** a new meal needs an ingredient.
  - New or changed ingredients must be active foods; an unchanged retired ingredient may stay.
  - Lists left unchanged on edit are not sent, so the server keeps them.

### Part 12: AI settings

- **Endpoints:**
  - `GET api/admin/ai-settings`.
  - `PUT api/admin/ai-settings/{assistant|food-photo}` with exactly `{ enabled, model, timeoutSeconds }`, where null means the configuration default.
- **Allowed values come from configuration only:** models must exactly match the configured allowlist, and the timeout is 5–60 s.
- **Never exposed:** no API key or provider credential is stored or returned.
- **Audited:** every change is saved in one transaction with its audit entry.
- **Availability:** a disabled feature reports itself unavailable to users.
- **Frontend:** one card per feature, with an on/off switch, model chips (the configuration default plus the server's list), a timeout choice (default or custom), and a "provider credentials configured" indicator.

### Part 13: audit log viewer

- **Endpoint:** `GET api/admin/audit-log`.
  - Only for an active System Administrator, checked before the filters.
  - GET only; nothing writes, updates or deletes.
- **Filters:** exact action, resource type (the 7 database types), exact resource id, administrator, and UTC days `from`/`to` (inclusive, up to 366 days).
- **Order and paging:** newest first, with the entry id as tie-breaker; paged at 25 by default, up to 100.
- **Returned fields:** entry id, time, action, resource type and id, the administrator's id and name, and the names of the recorded fields.
- **Never returned:** the stored before/after values and the administrator's email. Field names that look like credentials or personal/medical data are dropped.
- **No database script needed:** `smartnutrition_trusted` already has SELECT and BYPASSRLS.
- **Frontend:** filters, one-tap "same action / this administrator / this item's history", paging, and every error state.

## Verification (2026-12-21)

| Check | Result |
|---|---|
| Integration review | Every System Admin tile (11 admin routes + Profile) has a route file; every frontend admin API path has a controller route; all 12 admin controllers are `[Authorize]`, none `[AllowAnonymous]`, none has a DELETE endpoint; no client-side route list needs updating. No integration defect found |
| Backend, 27 named classes | **623 / 623** (the FR-077 Admin* classes, AI settings, AI assistant and food-photo services, catalog retirement, suspension, dietitian applications, platform fees and script tests) |
| Backend build | 0 warnings, 0 errors |
| Frontend admin Node tests | 111 / 111 |
| Frontend `npm test` | **803 / 803** |
| Expo web export | Succeeded, 1,713 modules; one bundle for each of the 11 admin routes; export output deleted afterwards |
| Audit-log SQL on PostgreSQL | **Translation only.** EF Core with the real Npgsql provider (offline context, never opened) produces parameterised equality and range predicates, `ORDER BY "OccurredAt" DESC, "AuditEntryID" DESC`, `LIMIT`/`OFFSET`, no `LIKE` (`AdminAuditLogQueryTests`) |
| AI settings on PostgreSQL | Earlier disposable PostgreSQL 17.12 rehearsals (2026-12-21) of the write path, transactional audit, RLS write protection and the TRUNCATE revoke, including rollback and idempotency. Evidence files were kept only in the session scratchpad |

Excluded on purpose:
- `FoodPhotoConfirmConcurrencyPostgresTests` and `PaymentConfirmationEmailUserSecretsTests` use production User Secrets.
- Also not run: `AdminAuditServicePostgresTests`, `AdminOverviewTests`, `AdminUserDirectoryTests` and `SuspendedAccountEnforcementPostgresTests`.

The production-database guard was not bypassed.

**Superseded by the live test:** Part 14 could not run the audit-log query against a real PostgreSQL database, because
the disposable rehearsal setup had been removed. The live phone test then ran the audit log through the API against the
isolated PostgreSQL 17 database: records, filters, item history and the one-tap filters all worked (see "Live
verification").

**Later automated checks (2026-12-21, safety preflight before the live test):**

| Check | Result |
|---|---|
| Startup guard extended to `TrustedConnection`, plus the `-IsolatedVerification` startup switch | `Fr060IsolatedEnvironmentTests` 18/18 |
| Focused regression on 7 named classes (Fr060IsolatedEnvironment, Fr075DisposableTestMode, DepositPaymentService, PaymentRecordLoss, SimulatedPaymentProvider, CheckoutStaticAssets, AppointmentBookingService) | **298 / 298** |
| Frontend `authSignIn.test.js` | 8 / 8 |
| Build | No warnings in the changed files; earlier warnings in unrelated files are still there (for example CS8601 in `AdminClinicCreationService`, xUnit analyzers) |

The same exclusions applied, and the production-database guard was not bypassed. The full suites were not re-run after
the preflight changes.

## Database scripts on the isolated project

All six scripts are applied to the isolated project `oyfkgluxjnflnppkijyb`, and none may be applied to the
shared/production project `punnhqbwgvprdjrvtwpf`. Scripts 1–3 were found already applied by a read-only check on
2026-12-21. Scripts 4–6 were applied on 2026-12-21 with explicit owner approval, once each, in the order 4 → 5 → 6.

| # | Script | Apply SHA-256 | Rollback SHA-256 | Purpose | Isolated project |
|---|---|---|---|---|---|
| 1 | `ApplyAdminAuditLog.sql` | `7d8b9f0842bddde030161c0261b8c86846efdce27757a9c8a81b55a4578c9b7a` | `d6fc2cc34d22908443aa687aae6f735e4e61d2908c22cdc3f281dee9d2711cf6` | Permanent `AdminAuditLog` (BR-114) | **Applied** (found applied). Both triggers ENABLE ALWAYS; only `smartnutrition_trusted` holds SELECT and INSERT |
| 2 | `ApplyUserAccountSuspension.sql` | `dcd131204bc5296aae36bd1b9a8b015087a288b68a6a4bc6981d23fc4ee32ba1` | `a1e860f00c21d86e247cf68cdee528fc1878c46aa1b9a79a32fadcd30330917f` | Account status and suspension schema | **Applied** (found applied). `users_protect_account_status` ENABLE ALWAYS; every account Active |
| 3 | `ApplyAdminSuspensionSafeguards.sql` | `a7cff3c41ff3e6674537c50bc4c7857b09f1654e7ae1753504082d77aeddd976` | `92f67384925dfc12127693b127d21b4fb2f7ec490425dbdf0b97f6fece36ef96` | Self-suspension and last-active-Admin protection | **Applied** (found applied) |
| 4 | `ApplyCatalogRetirement.sql` | `ea7dc11220051d3dd7e7527619531118ac26bb944cf2c57cb0dfedff6e20c2d8` | `9c713c8e090a0b2ba96cc6b6b7a99978bc1c657eef474728d6e907ce4c6fdd4a` | `CatalogStatus`/`RetiredAt`, no deletion, no new references to retired items | **Applied 2026-12-21** (1st of 3) |
| 5 | `ApplyAiSettingsWriteProtection.sql` | `6eee8780e2ea7c087e768e1792b615744dbb0565dbb8bb0b2e8575940bfd7ea2` | `8fdbcd47c792461cca6791451f3509db2981340f2885dde1ea93deabdbc62c9b` | Blocks direct client writes to AI setting keys | **Applied 2026-12-21** (2nd of 3) |
| 6 | `ApplyPlatformSettingsTruncateRevoke.sql` | `f2b95bb1ffb1d50dca523c1d98f5707b04ffb86ba3eaa31f7f7241251859f597` | `d8e1b87830eeba4170f7168823c156d7a6f50298fd5d39f5d943fd8cc21792df` | Revokes `TRUNCATE` on `PlatformSettings` from `authenticated` | **Applied 2026-12-21** (3rd of 3) |

**How scripts 4–6 were applied (2026-12-21)**
- **Target:** PostgreSQL 17 on the isolated project, through its Supabase pooler in session mode, as the owner `postgres`. The connection came only from `appsettings.Fr060Isolated.json` (never User Secrets), through a guarded runner that refuses any other project and any file whose SHA-256 is not the approved value.
- **Migration state:** 13 EF migrations, latest `20261114105432_AddMealCatalogSeed`, equal to the pinned target. No migration was run.
- **Before:** the hashes matched; scripts 1–3 were applied and 4–6 were not; no API or worker process was running; 0 `smartnutrition_trusted`/`smartnutrition_api` sessions before each script; every precondition was met.
- **Execution:** `psql -X -v ON_ERROR_STOP=1 -f <script>`, each script in its own transaction. All three committed, and each script's built-in verification passed.
- **Script 4 result:**
  - 8 columns added (`CatalogStatus` NOT NULL default 'Active', `RetiredAt` nullable), 8 validated check constraints and 4 `IX_*_CatalogStatus` indexes.
  - 5 functions: SECURITY DEFINER with a fixed search_path, not executable by any client role.
  - 19 triggers, all ENABLE ALWAYS; 0 records not Active.
- **Script 5 result:**
  - `settings_admin` is unchanged, and the three RESTRICTIVE policies on PUBLIC exist with the exact AI-key expressions.
  - RLS is enabled and not forced; `platform_settings_ai_no_truncate` is BEFORE TRUNCATE and ENABLE ALWAYS, and its function is not executable by client roles.
  - `smartnutrition_trusted` keeps BYPASSRLS and SELECT/INSERT/UPDATE/DELETE, while `authenticated` and `anon` do not bypass RLS.
  - Checked from the definitions only. No client write was attempted (see the AI client-write probe below).
- **Script 6 result:** `authenticated` lost only TRUNCATE (`arwdDxtm` → `arwdxtm`) and keeps SELECT/INSERT/UPDATE/DELETE. Every other grantee, and every other table's grants, are unchanged.
- **Existing data unchanged.** The before and after hashes are identical for:
  - catalog rows, excluding the new columns: 65 foods, 69 meals, 0 restaurants, 0 dishes;
  - plan, log and allergen rows: 100 meal options, 0 dish options, 40 meal slots, 306 meal ingredients, 0 food log items, 0 grocery items;
  - PlatformSettings (0 rows), AdminAuditLog (0 rows) and Users (8 rows).

  The only differences are the installed objects, plus a schema-wide ACL hash that changed because the 4 new indexes are new relations. The table-only ACL hash is unchanged.
- **Not done:** no rollback was run, no row was created or modified, and no production/shared project was contacted.
- **Applied versions of 1–3:** whether they are byte-identical to the current files is not recorded in the database. Each script is safe to re-run and verifies its own result.

## Feature gates still disabled

- **Account suspension:** `AdminAccountSuspensionGate(Enabled: false)` in `Program.cs` and `ACCOUNT_ACTIONS_ENABLED = false` in `src/lib/adminAccountActions.js` (Part 6B). Do not turn them on without approval, and do not suspend any real user or administrator.

## Live verification (completed 2026-12-21)

The plan below was carried out on 2026-12-21. Results:
- **AI client-write probe:** run once with owner approval; every expected result was met (details below).
- **Startup checks:** all passed (details below).
- **Phone checks:** carried out by the owner and owner-confirmed.

FR-077 closed as CV after these, together with the accepted exceptions in "Known limitations and accepted exceptions".

### Results

- **Startup** (the safe command below, 2026-12-21):
  - The guard passed, and `.env` was left unchanged: its SHA-256 was identical before and after.
  - The API was listening on 0.0.0.0:5227 (`Fr060Isolated`, auth on the isolated project) and the proxy on :5228; `/health` was 200 on both.
  - All 11 `api/admin/*` GET routes answered 401 to an anonymous call and to a malformed token, both directly and through the proxy.
  - The API error log was empty, and the only database sessions were on the isolated project.
- **AI client-write probe:** run once on the isolated project with owner approval (probe SHA-256 `8aaadb7eaddc645ab4157762604f583c40f1497a27ad03a552da2e17c175e3d4`).
  - As the active Admin: inserting `ai.food_photo.*` was refused, and so was inserting `AI.Assistant.*`. Updating and deleting an AI key each affected 0 rows. TRUNCATE got "permission denied". Inserting a non-AI key succeeded (the control).
  - As a non-admin User: the insert was refused, and the read returned 0 rows.
  - As the owner: TRUNCATE with an AI key present was refused by the trigger.
  - The transaction ended in its deliberate error, so nothing committed. The read-only state afterwards was identical to the state before: PlatformSettings 0 rows, AdminAuditLog 0 rows, Users 8, and the same policies, triggers, RLS, grants and functions.
- **Phone, owner-confirmed** (System Administrator on the isolated API):
  - **Admin access and navigation:** every admin tile opens.
  - **Role-based access restrictions.**
  - **Foods:** create, edit, validation, retirement, reactivation, and a retired food excluded as a new ingredient.
  - **Meals:** create, edit, the no-ingredient validation (BR-116), retirement, reactivation and BR-115 protection.
  - **Restaurants and dishes:** create, edit, retirement and the parent-retirement protection.
  - **AI settings:** the on/off switches, custom timeouts, restoring the defaults, and the provider credential status.
  - **Audit log:** the records; the action, type, administrator and date filters; an item's history; the "Same action" and "This administrator" shortcuts; and a check that no sensitive data is shown. 23 entries in total.
  - **Suspension controls:** hidden, as intended, because both feature gates stay off.
- **Interruption during testing (not a defect):**
  - **What happened:** the API and proxy stopped when the background task that started them ended under low memory on the computer. The Meals screen then showed "lists could not be loaded" until the stack was restarted.
  - **Diagnosis:** read-only. Both endpoints, `GET api/profile/options` and `GET api/admin/meals`, had answered 200 until the stop, and the database was intact.
  - **Short errors before the stop:** a few 503s and one database read timeout. They cleared on retry.

## Live verification plan (as prepared)

### API configuration (checked 2026-12-21, no values shown)

- **Connections:** in `appsettings.Fr060Isolated.json`, `DefaultConnection` (postgres), `UserConnection` (`smartnutrition_api`) and `TrustedConnection` (`smartnutrition_trusted`) all use the isolated project's pooler (port 5432, session mode). None contains the shared project's ref.
- **Auth:** the JWT issuer and JWKS are `https://oyfkgluxjnflnppkijyb.supabase.co/auth/v1`.
- **Startup guard:** `Fr060IsolatedEnvironment.EnsureSafe` refuses startup unless all of these target the isolated project: the issuer, JWKS, publishable key, and **all three connections**. `UserConnection` must use the restricted login, and `TrustedConnection` must use `smartnutrition_trusted` (added 2026-12-21). A missing connection or a missing or wrong project identity refuses startup. Messages name only the project ref and login (`Fr060IsolatedEnvironmentTests`).
- **User Secrets:** not loaded in this environment. The single exception is the `PaymentConfirmationEmail` settings (FR-070), so do not trigger a payment confirmation during these checks, or a real email could be sent.
- **Safe defaults:** `Deletion:PermanentProcessingEnabled` false, `DevelopmentPremium:Enabled` false. Migrations run only with an explicit flag, never at startup.
- **Phone `.env`:** points at the isolated Supabase URL and issuer, with `EXPO_PUBLIC_API_URL` = the LAN proxy on :5228.

### Safe startup command

```powershell
powershell -ExecutionPolicy Bypass -File .\Scripts\start-smartnutrition-dev.ps1 -AspNetEnvironment Fr060Isolated -IsolatedVerification -LanIp 192.168.10.45
```

- **`-IsolatedVerification`** (added 2026-12-21) refuses to start anything unless the environment is `Fr060Isolated`. It also never writes `.env`: the existing `.env` must already have `EXPO_PUBLIC_API_URL` = `http://<LanIp>:5228` and the isolated Supabase URL and issuer, or the script stops before starting any process. If the computer's LAN IP has changed, pass the new one with `-LanIp` and update `.env` yourself.

- **Never omit `-AspNetEnvironment Fr060Isolated`:** without it the script starts Development, which uses the shared project through User Secrets.
- **What the script does:** builds the API, starts it on :5227 and the Node LAN proxy on :5228, then starts Expo.
- **Without `-IsolatedVerification` it rewrites `.env`:** it keeps the isolated Supabase URL but writes the detected LAN IP into `EXPO_PUBLIC_API_URL`.
- **Afterwards:**
  - `GET http://127.0.0.1:5227/health` is healthy;
  - a read-only check shows `smartnutrition_api`/`smartnutrition_trusted` sessions on the isolated project only;
  - no catalog query fails (script 4 is applied).
- **Stopping:** stop only the API, proxy and Expo processes this run started, using the PIDs the script records.

### Automated checks (no phone needed)

| Check | How | Leaves data? |
|---|---|---|
| API health and isolated auth alignment | HTTP `GET /health` on :5227 and through the proxy on :5228 | No |
| Every `api/admin/*` route refuses an anonymous call (401) | HTTP without a token, GET only | No |
| Database protections (catalog triggers, AI policies, TRUNCATE) | Read-only SQL, as already done | No |
| **AI client-write restrictions** | The probe below, needs owner approval | No (always rolls back) |
| After each phone step: audit entries, `CatalogStatus`/`RetiredAt`, AI setting rows | Read-only SQL | No |

Calls made as a signed-in user need a real session token, and passwords are never handled by the assistant. All
signed-in checks are therefore done on the phone.

### AI client-write probe (as prepared; run 2026-12-21, results above)

The probe is a single SQL file: `ai-client-write-probe.sql` in the session scratchpad, to be copied into `Scripts/` if
approved. It runs as `postgres` in **one transaction**, and its DO block always ends with `RAISE EXCEPTION`, so nothing
can commit and the server discards everything.
- **Fixture:** it inserts one AI key as the owner, inside that transaction.
- **As the active Admin, under the `authenticated` role with that user's JWT claims:**
  - inserting `ai.food_photo.*` or `AI.Assistant.*` must be refused;
  - updating or deleting the AI key must affect 0 rows;
  - TRUNCATE must get "permission denied";
  - inserting a non-AI key must succeed (control: `is_admin()` works).
- **As an active non-admin User:** inserting must be refused, and reading must return 0 rows.
- **As the owner:** TRUNCATE with an AI key present must be refused by the trigger.
- **Afterwards:** a read-only check confirms PlatformSettings is still 0 rows.

### Phone checklist (needs you)

Prerequisites:
- the API is started with the command above;
- you are signed in to the isolated app as the existing active System Administrator (1 exists) and, separately, as an existing non-admin User;
- test names start with `FR077 TEST`.

1. **Admin home:** open each tile: overview, users, clinics, restaurants, dishes, foods, meals and recipes, AI settings, audit log, platform fees, dietitian applications. Each loads without an error.
2. **Non-admin:** opening an admin route directly gives "access denied", and no admin data appears.
3. **Restaurants and dishes** (there are none yet): create `FR077 TEST Restaurant` with one dish. Retire the dish, then the restaurant, and check that a retired restaurant's dish can't be reactivated.
4. **Foods:** create `FR077 TEST Food`, edit it, retire it and reactivate it. A retired food is not offered as a new meal ingredient.
5. **Meals:** create `FR077 TEST Meal` with one ingredient, edit it and retire it. A meal already used in a plan offers only Retire, and a retired meal is not offered in a new plan.
6. **AI settings:**
   - turn the AI Assistant off and confirm it reports "unavailable" for a user;
   - turn it back on and choose an allowed model;
   - set a custom timeout and reset it to the default.
7. **Audit log:** the steps above appear newest first, with the right administrator. The filters (action, resource, dates) and paging work, and no values are shown.
8. **Suspension stays disabled:** no suspend/reactivate controls appear, and the endpoint answers 404. Both gates stay off.
9. **Platform fees and dietitian applications:** view only, unless you choose to test a change and restore it.

After each step I can confirm the database state with read-only SQL.

### Restoring test data

- **Catalog records can't be deleted** (triggers ENABLE ALWAYS, for every login), so test restaurants, dishes, foods and meals stay as rows. Restore by leaving every `FR077 TEST` record **Retired**: retired records are not offered to users, and history is kept. Do not disable triggers or run a rollback to remove them.
- **Audit entries are permanent** (BR-114), and every step adds some. This is expected.
- **AI settings:** restore the original behaviour in the AI settings screen. This writes AI keys (and audit entries), so afterwards the table has rows even though the values equal the defaults. Removing them entirely would need an owner DELETE on the isolated project, with separate approval.
- **Platform fees:** if changed, set them back to the earlier value in the screen.
- **Accounts:** do not create or suspend accounts.
- **Final read-only check:** every `FR077 TEST` record is Retired, the AI values equal the defaults, and the fee values are back as before.

## Known limitations and accepted exceptions

**Verification exceptions accepted by the owner at closure (2026-12-21):**
1. **Live suspension actions were not tested.** Both feature gates stay off, so the controls are hidden and the endpoint is not active. The safeguards are covered instead by automated tests and by the database protections from scripts 2–3: self-suspension and last-active-Admin protection, and the `users_protect_account_status` trigger. Turning the gates on later needs owner approval and its own live check.
2. **Paging over several pages was not tried.** All 23 audit entries fit on one page (25 per page). Paging is covered by the automated tests only.
3. **There is no user detail screen.** User cards don't open one, so no detail-screen actions could be checked by hand. The directory and the overview were checked.

**Other limitations:**
- **Not separately reported in the phone checks:**
  - whether a user sees the AI Assistant as unavailable while it is turned off;
  - whether a retired meal is kept out of a new plan.

  Both are covered by automated tests (AI availability, and retired catalog items excluded from recommendations, Part 9D).
- **Test records:** the records created during the phone checks stay as rows, because catalog records can't be deleted. Their final state, Retired as described under "Restoring test data", was not confirmed by a read-only check in the closure task, which was documentation only.
- **Payments, reports, notifications:** covered only as decided above (read-only overview counts, FR-075 fee management). There is no admin payment list, no exportable report and no notification management (FR-079).
- **Audit log:** shows field names, not the recorded values; actions match exactly (no partial search); times are UTC.
- **Meal types:** the frontend copies the backend list (`DomainRules.MealTypes`); the server still validates.
- **Isolated prototype scope:** the scripts are applied to the isolated project only. The shared/production project is not applied, and the pinned migration target is unchanged.
