# Remaining SmartNutrition database work

This list is the outstanding integration work. It does not add product features. Facts below were checked against the local repository. Live database facts are included only where an earlier read-only check already established them. Those checks were not repeated for this document.

> **Update 2026-12-15 (FR/NFR audit).** Requirement status lives in [`fr-status-fr001-fr082.md`](fr-status-fr001-fr082.md) (CV 55 · IT 9 · P 12 · M 6). Parts of the facts below predate FR-068–FR-070 and are stale for the **isolated** project `oyfkgluxjnflnppkijyb`: the `smartnutrition_trusted` login exists there and is used by the payment work, and the FR-068, FR-069 and FR-070 companion scripts are applied there (their migrations are not recorded; the pinned target is unchanged). Nothing here has been re-checked for the shared project, where none of those scripts is applied. Outstanding database work from the audit: apply the payment scripts to the shared project (approval needed), revoke the `authenticated` `TRUNCATE` grant on `Payments`, apply the RLS script, `UserConnection`/`SeedProfileLookups`, the usage-limit SQL (FR-023/FR-024), the swap-quota trigger (FR-016) and the client- and dietitian-name functions (FR-060/FR-061).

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
- Remaining: apply the `SeedProfileLookups` migration so the option lists are not empty.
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
