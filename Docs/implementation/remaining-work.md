# Remaining SmartNutrition database work

This list is the outstanding integration work. It does not add product features. Facts below were checked against the local repository. Live database facts are included only where an earlier read-only check already established them. Those checks were not repeated for this document.

> **Update 2026-12-15 (FR/NFR audit).** Requirement status lives in [`fr-status-fr001-fr082.md`](fr-status-fr001-fr082.md) (CV 55 · IT 9 · P 12 · M 6). Parts of the facts below predate FR-068–FR-070 and are stale for the **isolated** project `oyfkgluxjnflnppkijyb`: the `smartnutrition_trusted` login exists there and is used by the payment work, and the FR-068, FR-069 and FR-070 companion scripts are applied there (their migrations are not recorded; the pinned target is unchanged). Nothing here has been re-checked for the shared project, where none of those scripts is applied. Outstanding database work from the audit: apply the payment scripts to the shared project (approval needed), revoke the `authenticated` `TRUNCATE` grant on `Payments`, apply the RLS script, `UserConnection`/`SeedProfileLookups`, the usage-limit SQL (FR-023/FR-024), the swap-quota trigger (FR-016) and the client- and dietitian-name functions (FR-060/FR-061).

> **Update 2026-12-22 (FR-080 implemented, M → IT).**
> - **Added:** Progress photos (save, view, compare, delete), using the existing `MediaFiles` and the private bucket. No schema or storage change.
> - **Tests:** targeted tests pass.
> - **Remaining for CV:** the live phone checks in [`progress-photos-fr080.md`](progress-photos-fr080.md). The API must be restarted on the FR-080 build first.
> - **Totals:** CV 63 · IT 11 · P 8 · M 0.
>
> **Update 2026-12-22 (FR-004 closed, P → CV).**
> - **FR-004:** CV for the isolated prototype scope. Google-only re-confirmation added; frontend 73/73, backend 114/114, `DeletionJwtPipelineTests` 8/8; iPhone request, cancel and restart checks passed for email/password and Google accounts. See [`deletion-fr004.md`](deletion-fr004.md).
> - **Remaining limitation:** permanent deletion processing is implemented but has **not** been executed or verified against PostgreSQL, Supabase Storage or Supabase Auth. It stays disabled outside the dedicated deletion lab ([`fr004-isolated-deletion-environment.md`](fr004-isolated-deletion-environment.md), Phase B not created). No permanent deletion has been performed.
> - **Totals:** CV 70 · IT 7 · P 5 · M 0.
>
> **Update 2026-12-22 (FR-002 closed, P → CV).**
> - **FR-002:** CV for the isolated prototype scope: new service and API tests (21/21), related backend 172/172, frontend 27/27, Android phone checks passed. No FR-002 work remains. Section 4 below ("Authenticated profile slice") is done for the isolated project: `UserConnection` is configured and `SeedProfileLookups` is applied there. See [`profile-fr002.md`](profile-fr002.md).
> - **Scope:** home-plan budget ranking stays with FR-010.
> - **Totals:** CV 69 · IT 7 · P 6 · M 0.
>
> **Update 2026-12-22 (FR-001 closed, IT → CV).**
> - **FR-001:** CV for the isolated prototype scope after live phone verification (16 checks) on top of the existing automated suites. No FR-001 work remains. See [`register-sign-in-fr001.md`](register-sign-in-fr001.md).
> - **Totals:** CV 68 · IT 7 · P 7 · M 0.
>
> **Update 2026-12-22 (FR-082 closed, IT → CV; FR-079 exception resolved).**
> - **FR-082:** CV for the isolated prototype scope. Automated (29/29, related 147/147, frontend 838/838), PostgreSQL-verified (migration, rollback, concurrency) and live-phone-verified. No FR-082 work remains. Personal meal/water history was not visually verifiable on the tested account (automated tests only).
> - **FR-079:** stays CV; the Premium weekly progress notice was verified live, so its owner-accepted exception no longer applies. No FR-079 work remains.
> - **Totals:** CV 67 · IT 8 · P 7 · M 0.
>
> **Update 2026-12-22 (FR-082 plan expiry implemented, stays IT).** A recalculation after a goal change now expires the active plan (`Expired`), and the app offers a replacement. Migration `AddMealPlanExpiry` is **applied** to the isolated project (`Scripts/ApplyMealPlanExpiry.sql`) and verified. PostgreSQL rollback and concurrency tests passed. Remaining: a live phone check. A goal changed and changed back before recalculation keeps the plan Active. See [`goal-modification-fr082.md`](goal-modification-fr082.md).

> **Update 2026-12-22 (FR-082 tests added, stays IT).**
> - **Status:** the existing goal modification flow is now covered by automated tests (backend 7/7, related 122/122, frontend 81/81). No application code changed.
> - **Remaining for CV:** the live phone checks in [`goal-modification-fr082.md`](goal-modification-fr082.md).
> - **Totals:** CV 66 · IT 9 · P 7 · M 0.
>
> **Update 2026-12-22 (FR-081 verified, IT → CV).**
> - **Live checks:** all FR-081 phone checks passed on two Free accounts and the synthetic Premium account `fr081.premium@example.test` (isolated project, real Premium subscription).
> - **No exception.**
> - **Totals:** CV 66 · IT 9 · P 7 · M 0.
>
> **Update 2026-12-22 (FR-081 implemented, P → IT).**
> - **Added:** goal progress (current and earlier goal periods) for Free and Premium, on the Progress → Goal tab. No schema change.
> - **Tests:** targeted tests pass.
> - **Remaining for CV:** the live phone checks in [`goal-progress-fr081.md`](goal-progress-fr081.md). The API must be restarted on the FR-081 build first.
> - **Totals:** CV 65 · IT 10 · P 7 · M 0.
>
> **Update 2026-12-22 (FR-080 closed, IT → CV, owner-accepted exception).**
> - **Status:** FR-080 is CV for the isolated prototype scope, on the owner's explicit acceptance.
> - **Exception:** the body-assessment preservation check is NOT VERIFIABLE (not passed, not failed), because no existing assessment data was available. Automated tests are supporting evidence only.
> - **Optional follow-up:** a live check on an account with existing body-assessment data.
> - **Totals:** CV 65 · IT 9 · P 8 · M 0.
>
> **Update 2026-12-22 (FR-080 live checks, stays IT).**
> - **Passed live:** upload, gallery, view, compare, delete, validation, cross-user and role refusal.
> - **NOT VERIFIABLE** (not failed): existing body-assessment preservation, because the account had no assessment data. Automated regression coverage only.
> - **Remaining for CV:** the owner's explicit acceptance of that exception, or a live check on an account with existing body-assessment data.
> - **Totals:** CV 64 · IT 10 · P 8 · M 0.
>
> **Update 2026-12-22 (FR-079 closed, IT → CV, owner-accepted exception).**
> - **Status:** FR-079 is CV for the isolated prototype scope, on the owner's explicit acceptance.
> - **Exception:** the Premium weekly progress notice is NOT VERIFIED by hand (not failed), because no eligible weekly report was available. It is covered by automated tests only.
> - **Optional follow-up:** a manual check, if a Premium completed weekly report becomes available.
> - **Totals:** CV 64 · IT 10 · P 8 · M 0.
>
> **Update 2026-12-22 (FR-079 live checks, stays IT).**
> - **Passed:** meal (08:00) and drink (10:30) reminders were received and their taps opened the expected screens. All other live checks had already passed.
> - **Weekly progress notice:** NOT VERIFIED, not failed.
> - **Remaining for CV:** a manual check of the weekly progress notice, or the owner's explicit acceptance of it as an exception.
>
> **Update 2026-12-21 (FR-079 live progress, stays IT).**
> - **Passed live (owner-confirmed):** settings, defaults, persistence, role access, the new-plan notice (one per plan, tap opens the plan, no duplicate), and the existing water, appointment and planning-period reminders unaffected.
> - **Remaining for CV:** meal and drink reminder delivery and tap navigation on the phone (2026-12-22). The weekly progress notice is either checked by hand (Premium with a completed week) or accepted by the owner as covered by automated tests.
>
> **Update 2026-12-21 (FR-079 implemented, P → IT).** Totals: CV 63 · IT 10 · P 8 · M 1.
> - **Added:** meal, drink, new-plan and weekly progress notifications, device-local. No database work: the existing `NotificationPreferences` types are used, and no script or migration was added.
> - **Remaining for CV:** the live phone checks in [`notifications-fr079.md`](notifications-fr079.md), including row-level security on the four new preference types.
>
> **Update 2026-12-21 (FR-078 verified, IT → CV).** Totals: CV 63 · IT 9 · P 9 · M 1.
> - **Live checks:** the owner's phone checks on the isolated API passed.
> - **Final read-only check:** matched: one test account Verified, one Rejected, 2 audit entries, no other account changed.
> - **Test records:** the two test accounts stay unless a cleanup is approved.
> - **Still open:** committing the work (owner approval). Optional: the one-line client message fix for a 404 on the list request ([`dietitian-verification-fr078.md`](dietitian-verification-fr078.md)).
>
> **Update 2026-12-21 (FR-078 implemented, P → IT).** Totals: CV 62 · IT 10 · P 9 · M 1.
> - **Added:** System Administrator dietitian verification (Pending → Verified / Rejected, audited). No database work was needed, and no script or migration.
> - **Remaining for CV:** a live check on the isolated API with a Pending test dietitian, created with owner approval ([`dietitian-verification-fr078.md`](dietitian-verification-fr078.md)).
>
> **Update 2026-12-21 (FR-077 verified, IT → CV).** Totals: CV 62 · IT 9 · P 10 · M 1.
> - **Live checks:** the owner's phone checks as the System Administrator on the isolated API passed for every admin area. The AI client-write probe passed and rolled back.
> - **Scope, owner-approved:** reports, payments and notifications are covered by the overview and FR-075. Notification delivery belongs to FR-079.
> - **Accepted exceptions:** live suspension actions (gates stay off), paging over several pages, and the user detail screen.
> - **Database:** no FR-077 database work remains on the isolated project; all six scripts are applied. The shared/production project is not applied.
> - **Still open:** committing the work (owner approval), and a read-only check that the phone test records are left Retired.
>
> **Update 2026-12-21 (FR-077 implemented, M → IT).** Totals: CV 61 · IT 10 · P 10 · M 1. Backend 623/623 across 27 named FR-077 classes, frontend 803/803, web export with all admin routes ([`system-administration-fr077.md`](system-administration-fr077.md)). FR-077 database work on the isolated project (read-only check 2026-12-21, corrected): all six scripts are applied: `ApplyAdminAuditLog.sql`, `ApplyUserAccountSuspension.sql` and `ApplyAdminSuspensionSafeguards.sql` were already there; `ApplyCatalogRetirement.sql`, `ApplyAiSettingsWriteProtection.sql` and `ApplyPlatformSettingsTruncateRevoke.sql` were applied on 2026-12-21 with owner approval, in that order. They passed their own and separate read-only verification, existing data was unchanged, and no production/shared project was contacted. Remaining for CV: the live System Administrator phone checks in that document (prepared, not started). Both suspension gates stay off (owner decision).
>
> **Update 2026-12-20 (FR-076 verified, IT → CV).** Totals: CV 61 · IT 9 · P 10 · M 2. iPhone steps 1–15 passed (owner-confirmed); optional step 16 not performed. Backend 1,697/1,697, frontend 680/680, iOS export 2,117 modules, database-login probes 25/25, HTTP 44/44 (before BR-105, whose removal behaviour is covered by the backend regression and the iPhone). Nothing remains for FR-076 except committing the work with owner approval. Next: FR-077 (business rules from **BR-106**).
>
> **Update 2026-12-19 (FR-076 iPhone progress, BR-105).** iPhone steps 1–10 passed. BR-105 added: independent appointments no longer block a clinic removal (backend 1,697/1,697). Remaining for CV: restart the isolated API, then iPhone steps 11–15. FR-077 business rules start at **BR-106**. Totals unchanged.
>
> **Update 2026-12-19 (FR-076 implemented, P → IT).** Totals: CV 60 · IT 10 · P 10 · M 2. Code, tests and the rolled-back database rehearsal are done ([`independent-dietitian-accounts-fr076.md`](independent-dietitian-accounts-fr076.md)). Schema applied to the isolated project on owner approval (SHA-256 `342a32fd…a4589986`); database-login probes 24/24, HTTP checks 44/44. Remaining for CV: the iPhone end-to-end scenario.

> **Update 2026-12-16 (FR-075 closed by owner acceptance).** FR-075 is **CV** by owner acceptance. Totals: CV 60 · IT 9 · P 11 · M 2. Deferred, owner-accepted post-submission task (not yet performed, not passed): the January 2027 live billing cycle on the isolated project, following the procedure in [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md). Next: FR-076.
>
> **Update 2026-12-16 (FR-075 integrated).** FR-075 was **IT**. Totals then: CV 59 · IT 10 · P 11 · M 2. iPhone checks before January passed 21/21 (user-confirmed). Disposable PostgreSQL 17 billing tests (December fee, local only): parity 0 differences, services 8/8, HTTP 116/116, iPhone 11/11 (user-confirmed); NFR-002 for the FR-075 fee endpoints passed against the isolated project. Open before CV at that point: only the January 2027 verification procedure in [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md). Separate open issue: payment history (FR-070) exceeds 2 s on some calls against the isolated project (NFR-002). Deployment blocker outside FR-075: `authenticated` and `service_role` still hold `TRUNCATE` on `Payments` and `Clinics`; remove it before any shared or production rollout (see that document).

> **Update 2026-12-16 (FR-074 verified).** FR-074 is **CV** for the isolated prototype scope. Current totals in [`fr-status-fr001-fr082.md`](fr-status-fr001-fr082.md): CV 59 · IT 9 · P 11 · M 3. FR-074 needs no database script; it reads the FR-073 schema, so it runs only where that schema is applied (the isolated project today). Outstanding: verify LBP, unexpected-currency, refund and failed/reversed/pending deposit records, and platform-fee exclusion, on real PostgreSQL data once such records exist (automated tests cover them today).

> **Update 2026-12-15 (FR-073 verified).** FR-073 is **CV** for the isolated prototype scope. Current totals in [`fr-status-fr001-fr082.md`](fr-status-fr001-fr082.md): CV 58 · IT 9 · P 12 · M 3.
>
> `Scripts/ApplyAppointmentClinicOwnership.sql` (stored appointment ownership, membership history, availability audit, stored-ownership RLS policies) is **applied to the isolated project `oyfkgluxjnflnppkijyb` only**. Its EF migration `20261215122420_AddAppointmentClinicOwnership` is not recorded, and the pinned target is unchanged.
>
> **Outstanding FR-073 database work:**
> - Apply the script to the shared project (team approval needed) before this API build runs there. The build needs the schema.
> - Optionally record the migration where the schema is applied.
>
> **Deliberately not outstanding:** the 29 pre-FR-073 isolated appointments stay Unresolved (NULL `ClinicID`), by approved decision. No backfill is planned.
>
> **Open verification items, not failures:**
> - RLS policy byte-identity against the applied text is NOT VERIFIED, because no snapshot was stored.
> - The platform Admin actor is NOT TESTED until an Admin account exists (FR-077).
>
> See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).

## Verified facts

- The web app is ASP.NET Core MVC on .NET 9. EF Core and Npgsql are 9.0.0.
- `Data/ApplicationDbContext.cs` maps 62 application tables. The model snapshot also has 62 tables.
- Seven EF Core migrations exist and were previously recorded in `public."__EFMigrationsHistory"`. This document does not re-query that table. An eighth, `20261030073134_SeedProfileLookups`, only inserts allergy, dietary-preference, and cuisine rows. It has not been applied.
- The live server was previously reported as PostgreSQL 17. The login was `postgres`, with `rolcreaterole = true`, `rolsuper = false`, and `rolbypassrls = true`.
- `ConnectionStrings:DefaultConnection` is an empty string in `appsettings.json`. Development loads the real value from .NET User Secrets. The tested login for that value was `postgres`.
- `Data/ApplicationDbContextFactory.cs` uses an offline design-time connection and throws before a socket opens.
- `Data/DatabaseMigrationRunner.cs` runs only when the process arguments contain `migrate-database`. `Program.cs` returns before the web host starts in that case.
- JWT validation rejects a missing signature, the `none` algorithm, and a `service_role` claim. Application roles come from `public."Users".Role`, not from the token.
- Without `ConnectionStrings:UserConnection`, `UnconfiguredApplicationRoleReader` returns `Unavailable` and does not query the database. No controller constructor takes `ApplicationDbContext`.
- `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` has not been executed. `smartnutrition_trusted` has not been created.
- `public."Users"` was previously reported to contain zero rows.

## Assumptions

- Supabase Auth, Storage, `anon`, `authenticated`, and `btree_gist` were reported present. Their definitions were not read again.
- The installed body of `auth.uid()` was not read. It must not be guessed.
- The reported catalog totals of 154 indexes and 385 checks were not reconciled row by row with the model. The model has 95 foreign keys, which matched the reported foreign-key count, 127 named checks, and 90 secondary indexes plus 62 primary keys.

## Outstanding tasks

### 1. Apply the security script

- Depends on the seven migrations already being recorded, and on Auth, Storage, `anon`, `authenticated`, and `btree_gist`.
- Depends on creating `smartnutrition_trusted` once, outside the script transaction, before `BEGIN`.
- Risk: `postgres` bypasses row-level security. Applying the script does not change the .NET connection.
- Risk: `CREATE ROLE` commits on its own. A later transaction failure leaves the role in place. Running the role statement twice fails.
- Acceptance: a later read-only catalog check shows row-level security enabled on all 62 application tables, policies present, and no privilege on `__EFMigrationsHistory` for `smartnutrition_trusted`. That check is not a behavioral test.

### 2. Establish a user-scoped database session

- Code done: `Data/UserScopedDatabase.cs`. See `user-scoped-database-access.md`.
- Remaining: steps in `Scripts/ProposedUserSessionLogin.sql` (read `auth.uid()`, create `smartnutrition_api`, store `ConnectionStrings:UserConnection`). Not executed.
- Acceptance: a request validated as one user cannot read or write another user's row, tested with that login against the database.

### 3. Resolve application role from `Users`

- Code done: `UserScopedApplicationRoleReader`, registered only when `UserConnection` is configured.
- Acceptance: `KnownApplicationUser` succeeds only when `Users.Role` is `User`, `Dietitian`, `ClinicAdmin`, or `Admin`, and the source of that value is the database.

### 4. Authenticated profile slice (FR-002)

- Code done: `GET /api/profile`, `PUT /api/profile`, `GET /api/profile/options`, and the mobile profile screens. The endpoints answer 503 until task 2 is configured.
- Remaining: apply the `SeedProfileLookups` migration so the option lists are not empty. *(2026-12-22: applied on the isolated project; still open for shared/production only.)*
- Acceptance: the caller can create and read only the profile whose `UserID` equals the validated token `sub`. A missing profile does not reveal whether another user exists. Cross-user access is denied.

### 5. Privileged writes

- Depends on task 1 and a separate User Secrets key, `ConnectionStrings:TrustedConnection`.
- The role is `smartnutrition_trusted` (`NOINHERIT LOGIN BYPASSRLS`). Its password is not set and is not stored.
- Risk: this role bypasses row-level security. Triggers are its only write limits. It is not required for the profile slice.
- Acceptance: ordinary requests never receive this connection. It is used only by an explicit server operation for payments, role changes, dietitian verification, or feature-usage rows.

### 6. Business rules that are still unspecified

These are not implementation tasks until the SRS states a value:

- ~~Numeric Free-tier limits for AI chat and food-photo analysis.~~ **Decided:** Free AI **5**/month (FR-023), Free food photo **3**/month (FR-024). Restaurant recommendations have no numeric monthly Free cap.
- A currency **conversion** rule (none exists; FR-028 restaurant menus, grocery `FoodPrices`, and restaurant recommendations compare exact ISO-3 codes only). ingredient-level Budget Planning (removed from detailed SRS tables) is out of scope.
- ~~What happens to a deposit after cancellation or rescheduling.~~ **Decided (team-approved 2026-12-12):** user cancellation keeps the deposit (non-refundable); dietitian cancellation records it as Refunded (database record only while payments are test-mode); rescheduling transfers it to the replacement appointment. See BR-032–BR-039 in [`Docs/requirements/business-rules-addendum-fr065.md`](../requirements/business-rules-addendum-fr065.md) and [`appointment-cancellation-fr065.md`](appointment-cancellation-fr065.md).
- What happens to the remaining half of a consultation fee (still unspecified).
- The clinic platform-fee amount.
- ~~How long a deleted account is retained.~~ **Decided (team-approved):** **30 days** after a deletion request (`DeletionPolicy.WaitingDays = 30`). The account stays usable during the waiting period; cancellation remains allowed until permanent processing starts. Recorded in the SRS FR-004 acceptance criteria and business rule BR-029.

Age 18 cannot be a stable `CHECK` constraint because `CURRENT_DATE` is volatile. It is enforced in `Profiles/ProfileRules.cs` when the profile is saved.
