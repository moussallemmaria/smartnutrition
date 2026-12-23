# FR-075 Platform Clinic Fee

**Status: CV by owner acceptance, 2026-12-16 (previously IT).** The project owner approved closing FR-075 with the January 2027 live verification deferred. Everything that can run before January 2027 is implemented and verified (see "Final verification, 2026-12-16").
- **iPhone before January, isolated project:** 21/21 PASS (user-confirmed).
- **Disposable PostgreSQL 17 billing environment** (a real December fee, paid and waived end to end; see "Disposable billing test environment"):
  - parity: 1,476 objects, 0 real differences;
  - backend services: 8/8;
  - HTTP: 116/116;
  - iPhone: 11/11 user-confirmed.
- **NFR-002 on the isolated project (stable connection):** PASS for the FR-075 fee endpoints. Payment history fails; this is a pre-existing FR-070 path, recorded as a separate open issue.
- **Deferred (owner-accepted):** the January 2027 live procedure on the isolated project.

**Owner-accepted exception (2026-12-16):** The implementation, database protections, backend, frontend, HTTP integration and the disposable iPhone payment lifecycle have been tested. The January 2027 live billing cycle has **not yet occurred and has not been tested against the actual isolated project**. That verification is deferred to January 2027 and is accepted by the project owner as a post-submission task; it is not passed or completed. The procedure is preserved unchanged in "January 2027 verification procedure".

## SRS requirement (original wording, SRS v0.2, 2026-12-12)

| Field | SRS text |
|---|---|
| Requirement ID | FR-075 |
| Title | Platform Clinic Fee |
| User-Level Requirement | The clinic shall be charged the platform's applicable monthly fee. |
| System-Level Requirement | The system shall record and manage the monthly platform allowance/fee associated with each clinic according to the platform's business rules. |
| Primary User(s) | Clinic Administrator, System Administrator |
| Priority | Must |
| Acceptance Criteria | The system records the applicable monthly clinic fee and makes the information available to authorized administrators. |

Related rule:
- **BR-023:** clinics are responsible for the applicable monthly platform fee.

## Approved business rules (2026-12-16)

BR-077 to BR-094 were approved by the project owner on 2026-12-16 and were confirmed unused before they were assigned. They implement BR-023.

| Rule | Text |
|---|---|
| BR-077 | There is one platform-wide monthly fee amount. The System Administrator configures it. Price history is kept, and each price has an effective billing month. |
| BR-078 | Fees are in USD only. No currency conversion is applied. |
| BR-079 | "Allowance" in the SRS means the monthly fee. There is no usage quota. |
| BR-080 | A billing period is one calendar month in Asia/Beirut time. |
| BR-081 | No backdating and no proration. Existing clinics start billing in the month FR-075 goes live. A clinic created later starts in its first full calendar month after creation. |
| BR-082 | A fee is due on the 10th of its billing month, Asia/Beirut time. |
| BR-083 | Fees are paid only through the simulated Card, Whish and OMT methods. |
| BR-084 | After a failed payment the fee stays Due and can be retried. No penalty applies. |
| BR-085 | There is no separate grace period. A fee unpaid after its due date is shown as Overdue. There are no late fees or penalties. |
| BR-086 | Unpaid fees do not restrict any clinic operation. |
| BR-087 | A new amount applies only to future periods. An existing fee record keeps the amount it was created with. |
| BR-088 | Deactivating a clinic is out of scope. Outstanding fees and fee history are kept. |
| BR-089 | Paid fees are not refundable. A late, duplicate or wrong-amount payment is recorded as RefundPending and then Reversed. The System Administrator may waive only a Due fee, and never while a payment attempt for it is still Pending. |
| BR-090 | Each clinic has one permanent fee record per month. It stores the amount, currency, period, due date, status, and the time and actor of payment or waiver. |
| BR-091 | A Clinic Administrator can view and pay only the fees of a clinic they manage, and cannot change pricing. The System Administrator configures pricing, views fees across all clinics and waives eligible fees. |
| BR-092 | Billing and overdue status are shown only in the app. No new email or push notification is added. |
| BR-093 | Fee payments reuse the FR-070 payment history and receipts, and the existing confirmation email when email is configured. |
| BR-094 | There is one fee per clinic per month. A Clinic Administrator sees one selected clinic at a time. The System Administrator sees all clinics, with filters. |

Rules not changed by FR-075:
- the FR-069 deposit rules (BR-055 to BR-063);
- the FR-070 payment history rules;
- the FR-074 statistics rules (BR-064 to BR-076).

## Technical decisions

These decisions apply the rules above. Each one is reviewed at Checkpoint A before the schema is applied.

1. **Status.** A fee stores Due, Paid or Waived. Overdue is never stored: it is computed as Due and today (Asia/Beirut) after the due date.
2. **Price history.** Prices live in a new append-only table, `PlatformFeeSchedules`, with amount, currency, effective month, the configuring System Administrator and a creation time.
   - The price for a month is taken from the newest row whose effective month is on or before that month.
   - A new price must start in a future month (BR-087). The one exception is the very first price ever configured, which may start in the current month: before it exists no fee can exist, so no existing record is affected.
3. **Billing start.** `Clinics.BillingStartMonth` holds the first billed month.
   - The Apply script sets it to the go-live month for existing clinics.
   - For clinics created later, the database sets it to the following month, whatever the caller sends.
   - It never changes after that.
4. **Fee creation.** Fees are created by the FR-068 sweep and when fees are read. There is no new worker.
   - Each fee is created at most once per clinic and month, from the billing start month up to the current month.
   - A month gets a fee only when a price is in effect for it.
   - The database checks that the amount, currency and price reference match the price in effect.
5. **Payment attempts.** The amount and currency always come from the fee record. A checkout stays open for 30 minutes.
   - A payment the provider reports after that window is late: it is recorded as RefundPending with reason LateAfterHold and then reversed.
   - A payment for a fee that is already Paid is a Duplicate.
   - A payment whose amount or currency differs is an AmountMismatch.
6. **Permanent records.** Fee records and fee schedules cannot be deleted or truncated.
   - Fee amounts, currency, period, due date and price reference cannot be changed.
   - Recorded actors are kept with RESTRICT foreign keys. Following the FR-073 audit-actor pattern, FR-004 counts them as blocking references.
7. **Database privileges.** `ClinicPlatformFees` had INSERT, UPDATE, DELETE and TRUNCATE granted to `authenticated` and TRUNCATE granted to `service_role`. These grants are revoked: clients keep only SELECT under the existing ownership policy, and only the trusted backend writes.
8. **Waiver.** The trusted backend declares the acting user for the transaction. The database checks that the stored role of that user is `Admin` before it accepts a waiver.

## Implementation log

- 2026-12-16: BR-077 to BR-094 recorded. Status stays **M**.
- 2026-12-16: Backend implemented: `PlatformFeeService`, `ClinicFeePaymentService`, `PlatformFeeGenerationJob` (run by the FR-068 sweep, at most every 15 minutes, and on read), clinic and System Administrator controllers, FR-069 callback and background dispatch, FR-070 purpose label "Clinic Platform Fee" with fee period on history items and receipts, and FR-004 blocking counts for the fee actors. The simulated checkout page now labels the amount "Amount" instead of "Deposit". Backend tests: 1604 passed (51 for FR-075).
- 2026-12-16: Frontend implemented: `src/app/clinic/fees.js`, the Platform fee tile enabled, the minimal System Administrator Home and `src/app/admin/platform-fees.js` (price, cross-clinic overview with filters, waiver; every change is confirmed first), fee checkout return handling and FR-070 fee rows. Frontend tests: 656 passed. Android, iOS and Web exports succeed.
- 2026-12-16 (Checkpoint A): The final rehearsal on the isolated project ran in transactions that always roll back. It covered apply and verification, 14 refusal checks, client and API privilege checks, the migration Up guard (refuses before apply, passes after) and Down guard (refuses while installed), and apply then rollback. The data fingerprints are identical before and after, and the FR-075 objects are absent afterwards. SHA-256: Apply `7ce8e74f3084928c2ea61b9f30d04d8d4e8c4ef741916628d3ef54b8fdc8ebb1`, Rollback `54624a1beb1b5a69bfb50eead800560011f26d88514d9766d8527459ed4d6af5`. Not applied: waiting for approval of these hashes.
- 2026-12-16: After approval of SHA-256 `7ce8e74f3084928c2ea61b9f30d04d8d4e8c4ef741916628d3ef54b8fdc8ebb1`, `Scripts/ApplyPlatformClinicFees.sql` was applied to the isolated project only, with stop-on-error, and committed after its own verification. Post-apply checks passed: 14 refusals, privileges, RLS, both migration guards, and unchanged existing data (the original columns of Payments and Clinics hash to the pre-apply baseline; appointments, users, dietitians, availability and the FR-073 audit tables are unchanged). The demo clinic's `BillingStartMonth` is 2026-12-01. No price, fee record, payment attempt or Admin account was created; the initial billing configuration will be confirmed separately. The EF migration history is unchanged and the pinned target is unchanged.

- 2026-12-16 (Checkpoint B): Ran 38 database checks through the real `smartnutrition_trusted` login in one transaction that always rolls back, with a static check that the file contains no COMMIT. Twenty trusted-path checks passed:
  - price inserts refused without a stored System Administrator actor;
  - prices are append-only;
  - fee creation refused when created as Paid, for an unknown clinic, before billing start, for a future month, or with no price;
  - the trusted login has no delete or truncate rights;
  - a new clinic's billing start is set to the next Beirut month and cannot change;
  - fee payments for missing fees are refused.

  Eighteen FR-069 deposit regression checks passed on a fixture appointment:
  - amount, purpose and target rules hold;
  - the one-pending and one-settled rules hold;
  - details are immutable and status transitions follow the existing rules;
  - unresolved deposits cannot be deleted;
  - a deposit cannot carry a `ClinicPlatformFeeID`.

  No fixture rows remain, and the fingerprints are identical before and after. The successful fee paths (price insert, fee creation, payment, Paid, waiver, pending payment blocking a waiver) need a stored `Admin` account and stay NOT TESTED until that account exists.

- 2026-12-16: Synthetic System Administrator created on the isolated project only, with Option A approved:
  - You created the Auth user `fr075-platform-admin@smartnutrition.test` in the Supabase Dashboard.
  - After approval of SHA-256 `9f667582bcffd032d52ec946f7b4252ab3b4e1eb9d51b1db24e98ce3ffef14da`, `Scripts/ProvisionFr075SystemAdmin.sql` ran once through the trusted login. It inserted one `Users` row with `Role = 'Admin'` linked to that Auth user.
  - The other 6 `Users` rows are unchanged (row hash `eda5176f…` before and after). Roles are now ClinicAdmin 1, Dietitian 2, User 3, Admin 1.
  - No price, fee record, fee payment or profile row was created, and all other fingerprints are unchanged.

- 2026-12-16 (Checkpoint C): Ran 53 successful-path checks through the trusted login, with the real Admin as actor, in one transaction that always rolls back. 52 passed:
  - Admin price insert, including the current month for the first price only, effective-month rules and future prices;
  - fee creation with the price snapshot and the due date on the 10th; a later price leaves existing fees unchanged;
  - payment attempts must match the fee's amount and currency, start Pending and come from the clinic administrator;
  - only one Pending attempt per fee;
  - Due to Paid only with a verified Succeeded payment by the same account;
  - Paid and Waived fees are immutable;
  - waivers record the actor, time and reason, and are blocked while a payment is Pending.

  **C51 FAILED:** the database accepted a change of a **Succeeded** fee payment to Failed, while its fee stayed Paid. The run undid the change itself, the whole transaction rolled back, and the fingerprints are identical before and after.

  Root cause: `protect_platform_fee_payment` has no list of allowed status transitions. The deposit rules (`protect_payment_write`) restrict deposits to Pending→Succeeded/Failed/RefundPending, RefundPending→Reversed and Succeeded→Refunded. The fee trigger only blocks `Refunded` and checks Pending→Succeeded. Reading the trigger code (not tested) shows the same gap would also allow Failed→Succeeded or Reversed→Pending, and an existing `StatusReason` or `RecordLostAt` to be changed. `ClinicFeePaymentService` only moves Pending payments and RefundPending→Reversed, so the application never does this. The gap is in the database's independent enforcement. A fix needs a reviewed patch script and approval. **Open.**

- 2026-12-16 (C51 patch, drafted and rehearsed, NOT applied): `Scripts/PatchFr075FeePaymentTransitions.sql`, SHA-256 `505c3c7121457a10c5f7c3cb6a4ac7c1292fe654cc37f39c438777bac92d984c`, 188 lines, 9,884 bytes.
  - It replaces only `protect_platform_fee_payment()` with the applied text plus 14 added lines. Fee-payment status may change only Pending→Succeeded/Failed/RefundPending or RefundPending→Reversed. `StatusReason` and `RecordLostAt` can't be changed or cleared once set. Function fingerprint `5ee48712…` → `6779b334…`.
  - Rehearsal: one owner transaction that always rolled back. A test-only stand-in for `is_trusted_backend()` was needed because an owner session can't be `smartnutrition_trusted` and that login can't run DDL; the patch never touches it. 94 probes were run before and after the patch. All 94 passed: the full 25-transition matrix, same-status updates, reason and record-lost immutability, existing immutable fields, deposit (21) and subscription (10) outcomes identical.
  - Afterwards: live function `5ee48712…`, `protect_payment_write` `bfe5204c…`, `is_trusted_backend` `358c095c…` all unchanged; fingerprints identical; 0 prices, fees, fee payments or subscriptions.
  - Behaviour through the real trusted login with the patched function: NOT VERIFIED until after an approved apply.

- 2026-12-16 (C51 patch APPLIED): `Scripts/PatchFr075FeePaymentTransitions.sql` (SHA-256 `505c3c71…984c`) ran once as the owner on the isolated project only, after the preflight checks passed. `protect_platform_fee_payment()` changed from `5ee48712…` to `6779b334081592e9613ad987a02a26e4`; owner, SECURITY DEFINER, search path and EXECUTE rights are preserved, and both Payments triggers and `protect_payment_write` (`bfe5204c…`) are unchanged.
  - Through the real `smartnutrition_trusted` login, rollback only: the Checkpoint C suite passed 53/53 (C51 now refused with `clinic_fee_payment_status_transition_not_allowed`). The transition matrix passed 94/94: 25 transitions, same-status updates, reason and record-lost immutability, existing immutable fields, 21 deposit and 10 subscription regressions; every outcome matched the rehearsal's post-patch outcome.
  - Afterwards there are 0 prices, fees, fee payments or subscriptions, and the data fingerprints are identical before the apply and after the tests. C51 is CLOSED.
  - Still open, for separate review: (1) the trusted login has DELETE on `Payments`, so Failed and Reversed fee payments can be deleted; (2) subscription payments have no status-transition rules (pre-existing).

- 2026-12-16 (initial billing configuration APPLIED, approved values): `Scripts/ConfigureFr075InitialPlatformFee.sql` (SHA-256 `924e0a01082f4d76ea07960a4fcc8980213cab8eacfe08e9b2ca639cbc837aff`) was dry-run with ROLLBACK, then run once through the trusted login with the synthetic System Administrator declared as actor, as `ConfigureAsync` does. It appended one price: schedule `501142e3-389b-43ed-99e2-eb894a02d9c5`, 30.00 USD, effective 2027-01-01, created by `4ddf1eaa-…` (Admin).
  - `Clinics.BillingStartMonth` was NOT changed. It is immutable by design (`clinic_billing_start_is_immutable`) and stays 2026-12-01. The demo clinic's first billed month is the later of that and the first price's month, so January 2027 (due 2027-01-10).
  - Rollback-only checks through the trusted login: a December 2026 fee is refused (`clinic_fee_no_price_in_effect`); a later December price is refused (`platform_fee_effective_month_not_future`); a January 2027 fee is refused today only because the month has not started (`clinic_fee_period_in_future`).
  - 0 fees, 0 fee payments; the only data change is `PlatformFeeSchedules` 0 → 1.

- 2026-12-16 (fee-payment deletion protection, drafted and rehearsed, NOT applied): `Scripts/PatchFr075FeePaymentDeletion.sql`, SHA-256 `1090647add97eb56a3e2b987b657d80cc3917e7aa73168701509bb55b4d54b66`, 210 lines, 11,651 bytes.
  - It replaces only `protect_platform_fee_payment()`, changing one DELETE condition, so every ClinicPlatformFee payment is refused with `clinic_fee_payment_cannot_be_deleted`, whatever its status. Fingerprint `6779b334…` → `3e72dc3fea1f1cd004ec30b027843d48`.
  - Rehearsal: one owner transaction that always rolled back, with savepoint sections before and after the patch, and the test-only trust stand-in. The owner cannot `SET ROLE smartnutrition_trusted` (its grant has no SET option), so the sections ran with owner privileges; `authenticated`, `service_role` and `anon` were exercised with `SET LOCAL ROLE`.
  - Results: 130/130 probes passed. Failed and Reversed fee-payment deletes are now refused; a mixed delete fails atomically; role, owner, TRUNCATE and cascade outcomes, deposit and subscription deletes, and FR-004 anonymisation are identical before and after. The Checkpoint C suite gave identical results before and after: 50 PASS, and 3 privilege-only checks (C13, C52, C53) that can't be represented as owner. R5: `RollbackPlatformClinicFees.sql` still completes with Failed and Reversed fee payments present.
  - Afterwards the live function is `6779b334…`, privileges, policies and triggers are unchanged, and the fingerprints are identical.

- 2026-12-16 (fee-payment deletion protection APPLIED): `Scripts/PatchFr075FeePaymentDeletion.sql` (SHA-256 `1090647a…4b66`, verified) ran once as the owner after every preflight check passed. `protect_platform_fee_payment()` changed from `6779b334…` to `3e72dc3fea1f1cd004ec30b027843d48`. Nothing else in the catalog changed: functions, triggers, ACLs, policies, the January 2027 price `501142e3…` (30.00 USD) and the data are all the same.
  - Post-apply tests, each in one transaction that always rolled back, with no stand-in and the price never targeted:
    - real `smartnutrition_trusted` login, 49/49 PASS: C13/C52/C53 (permission denied), TRUNCATE refused, D11 referenced-record deletes refused, R1 deposit deletes, R2 subscription deletes, R3 exact FR-004 anonymisation for a deposit owner, R4 deposit and subscription probes #64–#94 matching the earlier trusted run;
    - real owner login, 24/24 PASS: D8 owner writes refused; D7 `authenticated` deletes affect 0 rows while reads still work, `service_role` and `anon` are denied; D9/D10 TRUNCATE of Payments and Clinics refused for every role, plain and CASCADE.
  - NOT VERIFIED through the real trusted login, because no fee can exist before January 2027 under the protected price: D1–D6, D12, the fee parts of R3/R4, and R5. They passed in the rollback-only rehearsal of the identical function text.

- 2026-12-16 (final pre-January verification): two narrow defects fixed, then the full suites, exports, HTTP checks and database comparison.
  - Defect 1 (backend): before January the clinic screen said "No monthly platform fee applies yet." although a price for January 2027 exists. The notice used only `BillingStartMonth` (December 2026, already started). It now uses the first billed month, the later of the billing start and the first price's month (BR-081), and says "Platform fees for this clinic start in January 2027." `PlatformFeeService.GetClinicFeesAsync`; regression test `A_first_price_from_next_month_bills_nothing_now_and_the_notice_names_that_month` (no fee in December, nothing generated; January fee 30.00 USD, due 2027-01-10; Overdue from 2027-01-11).
  - Defect 2 (frontend): the Admin price tab showed "No price set" while the January price is scheduled. It now shows "None yet" plus "30.00 USD starts in January 2027" (`nextScheduledPrice` in `platformFeeUi.js`; test "a price that starts next month is shown as the next price").
  - Suites: backend 1,605/1,605 (`FoodPhotoConfirmConcurrencyPostgres` excluded as before), frontend 657/657, API build 0 warnings/0 errors, Expo exports Android, iOS and Web OK.
  - HTTP checks against the API on 127.0.0.1:5227 with `Fr060Isolated` (Auth and database on the isolated project, checked before any call), demo accounts signed in and signed out afterwards (auth sessions 38 before and after): **38/38 PASS**.
    - No token: 401 on all 7 FR-075 routes.
    - Clinic Administrator: own clinic 200 with no fee and the January notice; another clinic 404; unknown fee 404 for the current attempt, payment, verify and cancel; unknown method refused; malformed JSON 400; oversized body 413; non-GUID id 404; PUT/PATCH/DELETE 405; every admin route 403.
    - A payment request carrying `amount`, `currency` and `status` is not accepted as an override: the request model binds only `method`, and the call answers as for any unknown fee. A client "Succeeded" sent to verify does not settle anything (404); a fee is marked Paid only by the provider-confirmed path covered in `PlatformClinicFeeTests`.
    - Dietitian and Regular User: 403 on the clinic fee list, payment and all admin routes.
    - NOT VERIFIED over HTTP: the System Administrator routes (schedule read, overview filters, invalid price input, waiver of an unknown fee). `.env.fr060` has no sign-in keys for `fr075-platform-admin@smartnutrition.test`. They are covered by the service tests and are rerun once the keys `FR075_PLATFORM_ADMIN_EMAIL`, `_ID` and `_PASSWORD` are added. No price, fee, attempt or waiver was created.
  - NFR-002 (< 2 s): measured while the link to the isolated project was degraded (psql connections about 3 s, one 18.6 s; background workers logged database timeouts; one request lost on the FR-074 control too). Clinic fee list, 20 calls interleaved with the FR-074 statistics control: median 973 ms, p95 1,513 ms, max 3,902 ms (1 over 2 s); FR-074 control in the same run: median 628 ms, p95 1,100 ms. In an earlier 30-call run: median 1,729 ms, p95 2,145 ms, 6 over 2 s. Current-attempt lookup, 30 calls: median 1,036 ms, p95 1,436 ms, max 2,811 ms. One HTTP 500 came from a database read timeout (`Npgsql` "Timeout during reading attempt"), not from FR-075 logic. The fee list runs four round trips (begin, access check, rows, commit) to read one consistent snapshot. **NFR-002 for FR-075 is not yet confirmed**; repeat on a stable connection.
  - Final read-only database check (owner login, READ ONLY, ROLLBACK): function fingerprints `protect_platform_fee_payment` `3e72dc3f…`, `protect_payment_write` `bfe5204c…`, `is_trusted_backend` `358c095c…`; the one price `501142e3…` 30.00 USD from 2027-01-01 by the Admin; demo clinic `BillingStartMonth` 2026-12-01; 0 fees, 0 fee payments, 31 deposits (Succeeded 20, Failed 10, Refunded 1), 0 subscriptions; all 7 FR-075 triggers enabled; data fingerprint (71 table counts, 7 content hashes, auth sessions) identical to the reviewed post-apply state.

## Disposable billing test environment (Option B), 2026-12-16

Purpose: exercise a real December 2026 fee end to end before January without touching the isolated project's approved January configuration. **Every result in this section ran against a local, disposable PostgreSQL 17 database, not against the isolated project and not against its January 2027 billing configuration.** The environment has been removed; only this record and the opt-in test code remain.

### Architecture
- **Server:** PostgreSQL 17.12-4 Windows binaries from EDB. SHA-256 `a8cc32b7…806a08` matched the official `.sha256`. Run as a user process (no service, no admin) on 127.0.0.1:55432 only; `pg_hba` allowed loopback only. PostgreSQL 16 (service `postgresql-x64-16`, port 5432) was not touched.
- **Schema:** a schema-only dump of the isolated project's `public` schema, taken with PG17 `pg_dump` through the owner login, read-only: 809 TOC entries, 0 data entries; no data, credentials or secrets copied.
- **Supabase environment:** the Supabase roles and memberships were recreated as read from the isolated project, with the real role names (`smartnutrition_trusted` LOGIN NOINHERIT BYPASSRLS; `smartnutrition_api` LOGIN NOINHERIT, member of `authenticated`; `postgres` NOSUPERUSER). The `auth.uid/jwt/role/email` definitions are identical to the isolated project. `auth.users` is minimal (id, email) because the app only references `auth.uid()` and the `Users.UserID` foreign key.
- **Fixtures:** clearly labelled synthetic rows, inserted between the pre-data and post-data restore steps, so every constraint and trigger was created and validated afterwards. No trigger was disabled.
  - "FR075 DISPOSABLE Test Clinic A" and "…B", BillingStartMonth 2026-12-01.
  - Clinic Admins A and B (B has no sign-in), a System Admin for the HTTP tests, a Dietitian and a Regular User, plus "Platform Admin (FR-075 test)".
  - The rows reuse the user IDs of existing synthetic isolated Auth test accounts so sign-in works; their data stayed local.
  - A marker table `fr075_disposable_test.marker` identifies the database.
- **Why the official patch scripts were not re-run there:**
  - `Scripts/PatchFr075FeePayment*.sql` refuse to run unless the isolated demo clinic exists. Faking that ID would fool a safety check.
  - The deletion patch also requires the January-only price baseline.
  - The reviewed final function definitions came from the dump instead, and the parity gate proved them identical.

### Parity gate: PASS, before any fixture or test
- Canonical listing of **1,476 objects**: tables, columns, all 234 public functions (46 app + 188 `btree_gist`), 28 triggers, 144 policies, grants and owners, 74 constraints and 116 FKs, 119 indexes, security and search-path settings, roles and memberships, and the auth functions.
- Results: **1,425 byte-identical; 51 cast-only reparses; 0 real differences; 0 missing or extra.**
  - The 51 reparses are PG's re-rendering of `= ANY (ARRAY[...]::text[])` in 49 CHECK constraints and 2 partial indexes. They are equivalent once casts are removed.
  - Two tables had an explicit owner-only ACL versus NULL. This was normalised with a no-op `REVOKE … FROM PUBLIC`.
  - The gate passed both with fixtures and without them.
- Function fingerprints identical to the isolated project: `is_trusted_backend` `358c095c`, `protect_payment_write` `bfe5204c`, `protect_platform_fee_payment` `3e72dc3f`, `protect_platform_fee_schedule` `b2fceac4`, `protect_clinic_billing_start` `6f3bf602`, `protect_clinic_platform_fee` `0a5cbf4b`.
- Behavioural trust checks:
  - `is_trusted_backend()` returns true only for the `smartnutrition_trusted` login;
  - it returns false for `postgres`; `smartnutrition_api` gets permission denied;
  - `SET ROLE smartnutrition_trusted` from `postgres` is denied;
  - an owner price insert is refused with `platform_fee_schedule_requires_trusted_backend`.

### Test-only guard: `Auth/Fr075DisposableTestMode.cs` (disabled by default)
- **How it is enabled:** only when the *process* environment variable `SMARTNUTRITION_FR075_DISPOSABLE_TEST=enable-fr075-disposable-billing-tests` is set. It is never read from appsettings or `.env`. A test confirms that no configuration file enables it.
- **Conditions; any failure stops startup:**
  - `ASPNETCORE_ENVIRONMENT` is exactly `Development`;
  - no configuration value names the shared project;
  - `DefaultConnection`, `TrustedConnection` and `UserConnection` all use host exactly `127.0.0.1` or `::1`, database `smartnutrition_fr075_disposable`, and the logins `postgres`, `smartnutrition_trusted` and `smartnutrition_api` (no Supabase host, no tenant suffix);
  - Supabase JWT issuer and JWKS point at the isolated project's Auth;
  - at startup the database itself reports that name, a loopback server address and the marker text.
- **Where it is called:**
  - `Program.cs` calls `Fr075DisposableTestMode.EnsureSafe` after the isolated guard.
  - `PaymentMethodPlan.EnsureSimulatorAllowed` allows the simulated provider only when the mode is requested and ready. Otherwise the original isolated rule is unchanged.
- **What it does not change:** authentication, authorization, clinic ownership, provider verification, the database triggers, `is_trusted_backend` and history immutability.
- **Fail-closed tests** in `SmartNutrition.Tests/Fr075DisposableTestModeTests.cs`:
  - the mode is refused in Production, Staging, Fr060Isolated and wrong-case "development";
  - refused for a remote or ambiguous host, the shared project, the real isolated database, another database name, a disguised login, a missing connection or a wrong flag, and a missing or wrong marker;
  - it works only for the local disposable database;
  - the normal isolated configuration is unchanged.

### Backend services (Tier 2): 8/8 PASS
File: `SmartNutrition.Tests/PlatformClinicFeeDisposablePostgresTests.cs`. It is opt-in: it runs only with `FR075_DISPOSABLE_PG_PORT` and the flag set; otherwise each test returns immediately.
- **What ran:** the real `PlatformFeeService`, `ClinicFeePaymentService`, `SimulatedPaymentProvider`, `DepositPaymentService` (callbacks) and `PaymentHistoryService`, through the real `smartnutrition_trusted` and `smartnutrition_api` logins against the real database functions.
- **Database per test:** each test recreated the database from a clean template.

1. **Fee generation:**
   - December fee for Clinic A: 30.00 USD, 2026-12-01..2026-12-31, due 2026-12-10, stored Due and shown as Overdue.
   - One fee per clinic.
   - A duplicate insert is refused by the exclusion constraint `EX_ClinicPlatformFees_NoOverlap`.
   - A second December price is refused ("A new fee can start only in a future month").
   - Price UPDATE/DELETE and fee DELETE are refused (permission denied). A change to the fee amount is refused with `clinic_fee_details_are_immutable`.
2. **Card:**
   - Verifying before payment leaves the attempt Pending.
   - The signed provider callback is Applied, which makes the fee Paid; a replay is reported as Replay.
   - An unsigned or forged callback is Rejected.
   - Paying a Paid fee and waiving a Paid fee are both refused ("This fee is already paid.").
3. **Method switch and retry:**
   - Card is superseded (Failed, Superseded).
   - Whish is declined (Failed, Declined).
   - The OMT retry is Succeeded through provider verification.
4. **Wrong amount or currency:**
   - Direct inserts of 20.00 USD or 30.00 LBP are refused (`clinic_fee_payment_amount_mismatch`).
   - A provider report of 20.00 USD or 30.00 LBP goes to RefundPending (AmountMismatch) and never settles the fee.
5. **Late and expired payments:**
   - Paid after the attempt window: Reversed (LateAfterHold).
   - An abandoned attempt: Failed (Expired).
   - A second Succeeded payment for the same fee is refused.
6. **Waivers:**
   - A waiver needs an Admin and a valid reason.
   - A Pending payment blocks the waiver ("A payment for this fee is in progress…").
   - Waived → Due is refused (`clinic_fee_already_settled`).
   - The cancelled attempt is Failed (Abandoned).
7. **History and receipt:** the fee payment is shown to its payer only, with no cross-clinic leakage.
8. **Integrity matrix** on real records in every state (Pending, Succeeded, Failed, Reversed, RefundPending), made by the services. Real trusted login; every probe in a transaction that always rolls back.
   - Allowed and accepted: Pending→Succeeded (verified), Pending→Failed, Pending→RefundPending, RefundPending→Reversed, first `RecordLostAt`.
   - Refused, with the expected error each time:
     - 22 transitions: Pending→Reversed and Pending→Succeeded unverified; every move out of Succeeded, Failed or Reversed; any move to Refunded.
     - `StatusReason` changed or cleared; `RecordLostAt` changed after being set; the fee link changed.
     - DELETE of a fee payment in **all 5 statuses** (`clinic_fee_payment_cannot_be_deleted`); `TRUNCATE Payments` plain and CASCADE (42501).
     - A second pending attempt (`UX_Payments_OnePendingFeeAttempt`) and a second success (`UX_Payments_OneSucceededFeePayment`).
     - A payment for a Paid fee (`clinic_fee_not_due`), a payment by a non-manager (`…requires_clinic_administrator`), and a payment created already Succeeded (`…must_start_pending`).
     - The owner login (`payment_writes_require_trusted_backend`) and the API login (42501) cannot update or delete fee payments.
   - Deposit and subscription rules: the parity gate proved their functions, triggers and policies identical to the isolated project. No behaviour was changed.

### HTTP integration (Tier 3): 116/116 PASS
Setup:
- **API:** the real API on 127.0.0.1:5227 in disposable mode, with process environment only.
- **Configuration:** the Auth settings were copied from `appsettings.Fr060Isolated.json` without printing them; payment e-mail was blanked, so no e-mail was sent. The API's sign-in target was confirmed to be the isolated project and its database to be the local disposable one; the API opened 0 sessions on the isolated database.
- **Accounts:** synthetic Clinic Admin, System Admin, Dietitian and Regular User accounts, all signed out afterwards.

Results:
- **Access:**
  - Without a token, all 9 routes return 401.
  - Manager, Dietitian and Regular users get 403 on every admin route.
  - Dietitian, Regular and System Admin get 403 on the clinic fee list; Manager A gets 404 on Clinic B.
- **Price:**
  - Zero, negative, 3-decimal, too-large, missing, invalid and past values are refused (400/409).
  - 30.00 USD from 2026-12 is accepted (database: created by the admin). A second December price returns 409.
- **Fee and overview:**
  - Fee generated on read: 30.00 USD, due 2026-12-10, Overdue.
  - The overview lists both clinics; the clinic, period and status filters work.
- **Payments:**
  - An unknown method or malformed JSON returns 400; PUT/DELETE/PATCH return 405.
  - A Card start whose body carries `amount 0.01 LBP, status Succeeded` creates a 30.00 USD Pending Card attempt; the client values are ignored.
  - Starting again resumes the same attempt.
  - A client verify before payment leaves it Pending.
  - Waiving while Pending returns 409. A forged unsigned callback returns 400 and changes nothing.
  - OMT supersedes Card. The OMT checkout shows 30.00 USD; a wrong token gets 404 and an invalid action 400. Decline then verify gives Failed, with the fee still Due.
  - Whish retry, Pay, then verify: the fee is Paid, linked to that payment, paid by Manager A. Exactly one success, still one after paying again.
  - Paying again returns 409; waiving a Paid fee returns 409.
- **History and receipt:**
  - History shows Whish 30.00 USD Succeeded, "Clinic Platform Fee", December 2026, Clinic A, marked as a test. The superseded Card and declined OMT are listed as Failed.
  - The receipt shows the payer, 30.00 USD, December 2026 and the test notice. A receipt for a Failed payment returns 409.
  - Dietitian, Regular User and System Admin cannot open the payment or receipt (404/403), and it does not appear in their history.
- **Waiver:**
  - Empty, one-character and over-length reasons return 400; an unknown fee returns 404.
  - Waiving Clinic B succeeds: database Waived, by the admin, reason trimmed, timestamp now. Waiving again returns 409.

### iPhone (Expo Go, disposable mode): 11/11 user-confirmed PASS
Setup:
- **Path:** iPhone → LAN proxy 192.168.10.45:5228 → API (disposable mode) → local PostgreSQL 17. Sign-in on the isolated project's Auth.
- **Starting data:** the December price was configured beforehand through the API by the synthetic HTTP admin, and the database was reset to clean fixtures.
- **Evidence:** each check was matched against the proxy request log and the database.

| # | Check | Result | Server-side evidence |
|---|---|---|---|
| 1 | Clinic A December fee 30.00 USD, due Dec 10, Overdue | PASS | `GET …/platform-fees` 200 |
| 2 | Card decline → Failed, fee unpaid | PASS | Card attempt Failed. The app's Cancel was used, so it is recorded as Abandoned rather than Declined |
| 3 | OMT offered | PASS | OMT attempt started (Failed, Abandoned) |
| 4 | Whish retry pays the fee | PASS | Whish Succeeded; fee Paid |
| 5 | History and receipt | PASS | history and receipt requests 200 |
| 6 | Clinic A cannot see Clinic B | PASS | no Clinic B request possible from Clinic A's screens |
| 7 | Admin overview: A Paid, B Overdue | PASS | `GET /api/admin/platform-fees` 200 at 17:13:00 UTC created Clinic B's fee (Due) |
| 8 | Waive Clinic B | PASS | `POST …/waive` 200; Waived, by "Platform Admin (FR-075 test)", reason "FR-075 disposable iPhone test", 17:13:38 UTC |
| 8b | Second waiver | NOT OFFERED ON IPHONE | The Waive button disappears after a waiver; no second request; row unchanged. The server-side refusal is covered by HTTP (409) |
| 9 | Price tab 30.00 USD from December 2026 | PASS | `GET …/schedule` 200; one price |
| 10 | Dietitian cannot reach either fee screen | PASS | no fee requests were made in the Dietitian session |
| 11 | Regular User cannot reach either fee screen | PASS | no fee requests were made in the Regular User session |

Data note: in the first iPhone session, the proxy log showed only the Clinic Admin's sign-in and no admin requests. Checks 7–11 were therefore repeated with fresh sign-ins and matched against the request log and the database before they were recorded.

### Local disposable API timings (not NFR-002)
These measure the API against the local database on 127.0.0.1:55432, 30 warm calls each. They show the code path is cheap; they are not evidence for NFR-002.

| Endpoint | Median | p95 | Max |
|---|---|---|---|
| Clinic fee list | 9 ms | 30 ms | 66 ms |
| Admin overview | 9 ms | 30 ms | 33 ms |
| Admin schedule | 6 ms | 31 ms | 32 ms |
| Payment history | 9 ms | 10 ms | 22 ms |
| Receipt | 9 ms | 11 ms | 34 ms |

### NFR-002 against the real isolated project (2026-12-16, stable connection)
Setup:
- **API:** 127.0.0.1:5237, environment `Fr060Isolated`; the database is the isolated project through the Supavisor pooler.
- **Account:** FR060 demo Clinic Administrator, demo clinic `4c5619f1…`.
- **Calls:** GET only. Each endpoint had one first call after API start, then 30 warm calls interleaved across the endpoints, in two runs (17:21–17:24 and 17:24–17:26 UTC).
- **Connection:** 0 errors and 0 database timeouts in both runs. No price, fee or attempt was created.

| Endpoint | Run | First call | Median | p95 | Max | > 2 s |
|---|---|---|---|---|---|---|
| FR-075 clinic fee list (200) | 1 | 1,352 ms | 977 ms | 1,665 ms | 1,959 ms | 0/30 |
| | 2 | 1,063 ms | 807 ms | 1,273 ms | 1,687 ms | 0/30 |
| FR-075 current-attempt lookup (unknown fee, 404) | 1 | 590 ms | 555 ms | 1,047 ms | 1,324 ms | 0/30 |
| | 2 | 808 ms | 551 ms | 988 ms | 1,067 ms | 0/30 |
| Payment history (FR-070, extended by FR-075) | 1 | 1,693 ms | 1,932 ms | 2,868 ms | 2,946 ms | **12/30** |
| | 2 | 1,637 ms | 1,631 ms | 2,114 ms | 2,613 ms | **5/30** |
| FR-074 statistics (control) | 1 | 696 ms | 561 ms | 1,098 ms | 1,515 ms | 0/30 |
| | 2 | 531 ms | 553 ms | 1,066 ms | 1,131 ms | 0/30 |

Result:
- **NFR-002 PASS for the FR-075 fee endpoints:** every measured call was under 2 s.
- **NFR-002 FAIL for payment history:**
  - Its floor is about 1.5 s on this connection; the same endpoint takes 9 ms locally.
  - On the isolated project the FR-075 fee lookup in history does not run, because the caller has no fee payments. The request therefore makes the same database round trips as the committed FR-070 code. This is a pre-existing FR-070 latency issue, recorded below as a separate open issue, and no code was changed for it.
- **Not measured on the isolated project:** the System Administrator fee endpoints, because there are no admin sign-in keys for the isolated project.

### Regression suites after the guard and the Tier 2 harness were added
- **Backend:** 1,630/1,630 PASS. `FoodPhotoConfirmConcurrencyPostgres` was excluded as before. The total includes the new guard tests, and the 8 disposable tests, which return immediately without the opt-in variables. The 8/8 above is from the opt-in run.
- **Frontend:** 657/657 PASS.
- **API build:** 0 warnings, 0 errors.
- **Expo exports:** unchanged since the final pre-January verification (Android, iOS, Web OK). No frontend file changed in this phase.

### Cleanup (2026-12-16)
- **Stopped:** the disposable API, the isolated-mode measurement API, the LAN proxy, Metro, the request watcher and the PostgreSQL 17 server.
- **Ports:** 55432, 5227, 5228, 5237, 8081, 8082 and 19000–19002 are free. No dotnet or node processes remain. The only postgres processes left belong to the PostgreSQL 16 service, still running on port 5432 and untouched.
- **Removed:** the disposable cluster (both databases and the template), the schema dump, the PG17 binaries, the downloaded zip (about 600 MB in total) and the exercise's scratch scripts and logs. They held only synthetic data and the schema-only dump.
- **Isolated project, read-only check after everything:**
  - the price `501142e3…` is 30.00 USD from 2027-01-01;
  - the demo clinic's BillingStartMonth is 2026-12-01;
  - 0 fees and 0 fee payments;
  - the 6 function fingerprints are unchanged; 7/7 FR-075 triggers are enabled;
  - 0 rows or schemas from the disposable fixtures;
  - data fingerprint (71 table counts, 7 content hashes, auth sessions 38) identical to the baseline: 0 differences out of 79 values.

## January 2027 verification procedure

Run from 2027-01-01 (Asia/Beirut) against the isolated project only, with the same API configuration (`Fr060Isolated`). No price, BillingStartMonth, trigger or clock change is needed, and none is allowed.

1. **Before any request:** read-only check that there are 0 fees, 0 fee payments and the single price `501142e3…`, and that the function fingerprints match the values above. Take a data fingerprint.
2. **First fee generation (BR-080, BR-081):** start the API (the background sweep may create the fee) or open the clinic's Platform Fees screen as the Clinic Administrator. Expect exactly one `ClinicPlatformFees` row for the demo clinic: period 2027-01-01 to 2027-01-31, 30.00 USD, due 2027-01-10, status Due, the price's `ScheduleID`. No December row. A second read or sweep adds nothing.
3. **Clinic Administrator view (iPhone):** January fee shown as Due (Overdue from 2027-01-11, never stored). There is no waive or edit action, and the test-payment notice is shown.
4. **Simulated payment (BR-084 to BR-086):** pay by Card in the simulated checkout. The fee becomes Paid only after the provider confirmation (return or background check). A second attempt is refused. Record the PaymentID. Then check that a declined attempt (if run first) leaves the fee Due.
5. **Receipt and history (BR-091):** the payment appears in the clinic's payment history as "Clinic Platform Fee" with the billing period and clinic, and its receipt says "Test payment – no money moved".
6. **System Administrator (iPhone and HTTP):** the overview lists the fee with clinic, period and status filters. The price tab shows 30.00 USD as current. A waiver is refused for the Paid fee and while a payment is Pending.
7. **Database protection on a real fee payment (D1–D6, D12, fee parts of R3/R4, R5):** through the real `smartnutrition_trusted` login, in one transaction that always rolls back, rerun the deletion and transition probes against the January fee payment: every DELETE refused with `clinic_fee_payment_cannot_be_deleted`; disallowed transitions refused; `StatusReason`/`RecordLostAt` immutable; FR-004 anonymisation updates only what it did before; the rollback script's checks still hold. Nothing may persist from this step.
8. **After:** read-only check that the only changes are the January fee and its payment rows (plus their callback or e-mail outbox rows, if any), and that fingerprints are otherwise identical.
9. FR-075 is already CV by owner acceptance (2026-12-16) with this procedure deferred. Record the January evidence here and in `fr-status-fr001-fr082.md`. If any step fails, record the failure there, and FR-075 is reopened.

## iPhone checklist (Expo Go, before January 2027)

API on 127.0.0.1:5227 (`Fr060Isolated`), LAN proxy on 192.168.10.45:5228, Metro at `exp://192.168.10.45:8081`. A check passes only when the user confirms it.

1. Clinic Administrator "FR060 Demo Clinic Manager": the "Platform fee" tile on the dashboard opens the screen.
2. The screen shows no fee and the notice "Platform fees for this clinic start in January 2027." It has no waive or price controls.
3. Leaving the screen and opening it again changes nothing (no fee appears).
4. FR-071 to FR-074 screens still work (dashboard, clinic info, dietitians, appointments, statistics).
5. System Administrator `fr075-platform-admin@smartnutrition.test`: the home screen shows the "Platform fees" entry, and the fee overview is empty with working filters.
6. Price tab: "In effect this month: None yet", "30.00 USD starts in January 2027", history with one Upcoming row by "Platform Admin (FR-075 test)". Do not save a new price.
7. A Dietitian or Regular User account cannot reach either screen.

## iPhone results (2026-12-16, user-confirmed): 21/21 PASS

Expo Go on iPhone, `exp://192.168.10.45:8081`, API `Fr060Isolated` through the LAN proxy on 192.168.10.45:5228, isolated project only. Results as confirmed by the user; no failures.

- **Clinic Administrator ("FR060 Demo Clinic Manager"), 7/7 PASS:** sign-in and dashboard; "Platform fee" tile and navigation; correct notice "Platform fees for this clinic start in January 2027."; no December fee or payment shown; no price-editing or waiver controls; reopening the fee screen changes nothing; FR-071 to FR-074 screens still work.
- **System Administrator (`fr075-platform-admin@smartnutrition.test`), 8/8 PASS:** sign-in and Admin Home; Platform Fees overview; correct empty overview; filters; Price tab; 30.00 USD starting January 2027; one Upcoming price row attributed to "Platform Admin (FR-075 test)"; no unintended price or billing change.
- **Dietitian, 3/3 PASS:** sign-in; cannot reach Clinic Platform Fees; cannot reach Admin Platform Fees.
- **Regular User, 3/3 PASS:** sign-in; cannot reach Clinic Platform Fees; cannot reach Admin Platform Fees.

**Status: CV by owner acceptance (2026-12-16).** Items that were outstanding before CV:
1. The January 2027 live fee-generation and payment verification (procedure above), including the iPhone January steps: **deferred to January 2027, owner-accepted post-submission task, not yet performed.**
2. ~~NFR-002 on a stable connection~~ **Done 2026-12-16:** clinic fee list and current-attempt lookup, 2 × 30 calls each against the isolated project, every call under 2 s (see the NFR-002 table above).
3. ~~System Administrator HTTP endpoint checks~~ **Done 2026-12-16 in the disposable environment:** real API, synthetic Admin account signed in through isolated Auth. Schedule read, invalid price input, overview filters, waiver rules and unknown fee: see Tier 3. They have not been rerun against the isolated project, because it has no admin sign-in keys. Doing so is optional and part of January step 6.

## Separate open issues (not changed by FR-075)

- **Payment history latency (FR-070, NFR-002):** `GET /api/account/payments` against the isolated project took a median of 1.6–1.9 s, with 5–12 of 30 calls over 2 s, on a stable connection on 2026-12-16. Locally it takes 9 ms. For callers without fee payments it runs the same database round trips as the committed FR-070 code. Reducing the round trips is FR-070 work and needs its own review; FR-075 did not change it.

- Subscription payments have no status-transition rules in the database (the deposit and fee triggers do). This needs its own review.
- FR-004 account deletion: `UnresolvedDepositCount` counts deposits only, so it ignores open fee payments of a Clinic Administrator. Fee payments themselves cannot be deleted (refused by the trigger), so deletion fails safely rather than losing records. The check should be extended under FR-004.

## Separate pre-existing security issue (not changed by FR-075)

The `authenticated` role still holds `TRUNCATE` (and `REFERENCES`, `TRIGGER`) on `Payments` and `Clinics`. `TRUNCATE` bypasses row-level security, so any signed-in Supabase client could empty those tables if the Data API exposed them. FR-075 removed these privileges from `ClinicPlatformFees` only and deliberately left other tables unchanged. Fixing `Payments`, `Clinics` and any other tables with the same default grants needs its own reviewed script and approval. **Status: outstanding (re-checked 2026-12-16: `authenticated` and `service_role` hold TRUNCATE on `Payments` and `Clinics`).** It must be fixed before any shared or production deployment. Remediation (separate reviewed script, not applied): `REVOKE TRUNCATE, REFERENCES, TRIGGER ON "Payments", "Clinics" FROM authenticated; REVOKE TRUNCATE ON "Payments", "Clinics" FROM service_role;`, after confirming no code path depends on them, then the same audit for every other public table.
