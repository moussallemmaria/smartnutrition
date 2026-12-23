# NFR-004 Security: verification report

**Status (2026-12-23): CV for the isolated prototype scope**, on owner approval, with one owner-accepted verification limitation (cross-clinic isolation with a second clinic and a second clinic administrator was not demonstrated; see [Limitation](#owner-accepted-verification-limitation)). Previously **P** (2026-12-15 audit), then **IT** (2026-12-23).

**SRS (v0.2), NFR-004 Security (Must, whole system):** "The system shall enforce authenticated access and role-based authorization for regular users, dietitians, clinic administrators, and system administrators." **Verification criterion:** "Security testing shall confirm that unauthorized users cannot access protected functions or records."

**Scope:** application layer (all API endpoints) and database layer on the isolated Supabase project `oyfkgluxjnflnppkijyb` only. The shared project was never contacted. All database work was owner-approved, ran through the guarded runner (approved script name + SHA-256 only; refuses the shared project reference; isolated pooler user required), and printed labels and counts only (no user IDs, emails or record values).

## 1. Application layer

| Evidence | Result |
|---|---|
| `SmartNutrition.Tests/EndpointAuthorizationCoverageTests.cs` (new): every controller action has `[Authorize]` unless on an explicit anonymous allow-list (Auth sign-up/sign-in/refresh/sign-out/OAuth exchange/readiness, rate-limited; signed payment callbacks; simulated checkout; static Home web shell); every allow-list entry matches a real endpoint; 182 protected actions, called with an anonymous principal, answer 401 before touching any service. Three reviewed exceptions keep `[Authorize]`: `MealPlan.GetSettings` (static settings), Admin Suspend/Reactivate (suspension gate, off by owner decision, answers first). | 4/4 passed |
| Role coverage, existing tests: Admin family (14 test files run User, Dietitian, ClinicAdmin → Forbidden); clinic family (statistics, availability, management, appointments, dietitians, platform fees: User, Dietitian and platform Admin refused, another clinic's administrator gets NotFound); dietitian family (pricing FR-067 theory, availability, client management, profile). | Passing (security groups below) |
| `SmartNutrition.Tests/AppointmentBookingServiceTests.Nfr004.cs` (new): dietitian appointment list/detail/cancel refuse User, ClinicAdmin and Admin (NotDietitian, appointment stays Booked); another dietitian sees none of the appointment, the booked dietitian does. | Passed |
| `SecurityScriptInvariantTests`: the proposed RLS script contains no TRUNCATE command and must contain both TRUNCATE revocations. | Passed |
| Security test groups (EndpointAuthorization, Security, ApplicationRole, Admin, Clinic, Dietitian, Payment, Appointment, Suspended; Postgres and User-Secrets tests excluded) | 1,198 passed; 6 failures are stale migration-order schema tests expecting `20261220204530_AddCatalogRetirement` as the last migration (actual `20261222131339_AddMealPlanExpiry`), unrelated to security |
| Later focused run (new/changed tests plus AppointmentBooking, SecurityScriptInvariant, PaymentAttemptsSchema, ClinicOwnershipSchema) | 175 passed; 2 failures = the same stale migration-order tests |

## 2. Database layer (isolated project)

### Run 1: ordinary-user RLS (`Scripts/VerifyNfr004RlsOwnershipIsolated.sql`, rollback-only, SHA-256 `2c099c99a3f3fc0f1d055bd9bfb7e9462b271d5123c7d7f08a95318f4fce4213`)

- All 33 public tables with a `UserID` column have RLS on (1–4 policies each).
- Acting as ordinary user A (`authenticated`, JWT sub = A): A sees all of A's rows and 0 of user B's rows on all 33 tables (including tables where B owns rows: FoodLogs 5, MealChanges 6, MealPlans, NutritionAssessments, Users, UserProfiles, Subscriptions, WeeklyNutritionReports, GroceryLists); UPDATE and DELETE of B's rows affect 0 rows on all 33.
- `anon` is denied on all 33 tables and holds no privilege on `Payments`.
- Finding: `authenticated` held TRUNCATE (which ignores RLS) on 63 of 73 public tables, `Payments` included.

### TRUNCATE revocation (applied, owner-approved: `Scripts/RevokeClientTruncatePublicTables.sql`, SHA-256 `3687319488d6c39d6b014b06751a0b2cfb8ad3a0eddad651ecc104b6da2f82c7`)

Applied statements: `REVOKE TRUNCATE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;` and `ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE TRUNCATE ON TABLES FROM anon, authenticated;`. In-transaction before/after digests: client TRUNCATE grants 63 → 0; postgres default client TRUNCATE entries 2 → 0; unchanged: client SELECT/INSERT/UPDATE/DELETE (257), service_role privileges (201), other privileges (2,920), other default privileges (278), policies (147), functions (245), triggers (54), relations (73). A first attempt stopped on a type error in the comparison section before the two statements and changed nothing. Run 1 re-run afterwards: same ownership and anon results; `authenticated` TRUNCATE on 0 of 73 tables. The same two statements were added to `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (file edit only, not executed).

### Run 2: professional roles (`Scripts/VerifyNfr004ProfessionalIsolationIsolated.sql`, rollback-only, SHA-256 `aff830e3c515597e8c72655561ebd459549c2212f42c125b140878cfd11866c1`)

Raw summary: 22 counted checks, 21 PASS, 1 FAIL, 2 skipped/inconclusive.

- PASS (14): unassigned dietitian sees 0 and cannot update, assigned dietitian sees all and cannot delete, for UserProfiles, FoodLogs, MealPlans, ProgressRecords, WaterLogs, ActivityLogs, NutritionAssessments (client owns 1–24 rows in each).
- PASS: PlanDays (client owns 10; assigned sees 10; unassigned sees 0); FoodLogItems denial (client owned 0 rows: limited evidence).
- INCONCLUSIVE: assigned-dietitian read of FoodLogItems (no records). Closed by run 3.
- SKIP: clinic isolation (one clinic, one clinic administrator). Addressed by run 3 and the limitation below.
- PASS: WaterLogs and ActivityLogs inserts claiming user B refused with 42501 after a successful own-account control insert.
- FAIL (raw): FoodLogs insert claiming user B refused with `P0001`, not 42501. A read-only catalog investigation (`ReadOnlyNfr004GapInvestigation.sql`, SHA-256 `5110849022e309d0ec377182ba9c9ff8284f77ed5eff7984f9023b7ebd16d79d`, `BEGIN READ ONLY … ROLLBACK`) showed the refusal came from the intentional BEFORE trigger `food_logs_enforce_schedule` (`food_log_slot_must_belong_to_log_owner`: a log's meal slot must belong to the log's owner), which fires before RLS. The row was refused; RLS for FoodLogs inserts was then tested on its own in run 3 (PASS).
- PASS: user child PlanDays (A sees own 10 of 10; B owns 7; A sees 0). FoodLogItems 0 of 0 was not meaningful evidence; closed by run 3.

### Run 3: remaining gaps (`Scripts/VerifyNfr004RemainingGapsIsolated.sql`, rollback-only, SHA-256 `2bec38d4eef4fb703d3cc0a1d95aa3f91ca6603870a4c939a088fecafe476376`)

Ran once on 2026-12-23; fingerprint verified immediately before execution; runner approved list held only this script; target isolated project; psql exit 0; transaction ended in `ROLLBACK`.

**Fixtures:** 2 of 2 created, each by the owner acting as themselves (`authenticated`, own JWT sub), so the inserts went through RLS: one FoodLogItems row for user B and one for the assigned client (the same account as user A). Both existed only inside the transaction and were removed by the rollback.

**Catalog evidence printed by the script:** `smartnutrition_trusted` cannot act as `authenticated` (f) and bypasses RLS (t); `smartnutrition_api` can act as `authenticated` (t); the session was not the trusted backend (f); every `Users` row requires a Supabase Auth account (`FK_Users_auth_users_id`, t). Live `appointments_read` policy:
`("UserID" = auth.uid()) OR ("DietitianID" = auth.uid()) OR is_admin() OR ("ClinicID" IS NOT NULL AND EXISTS (SELECT 1 FROM "Clinics" clinic WHERE clinic."ClinicID" = "Appointments"."ClinicID" AND clinic."ManagerUserID" = auth.uid()))`.

**Raw output (preserved verbatim):**

```
FIXTURE | user B                                       | owner inserts one item into own food log as themselves: ok 1 rows
FIXTURE | assigned client = user A                     | owner inserts one item into own food log as themselves: ok 1 rows
PASS | user child read own: FoodLogItems            | A owns 1 | A sees own 1
PASS | user child denial: FoodLogItems              | B owns 1 | A sees of B 0 | A update B: 0 rows | A delete B: 0 rows
PASS | dietitian child assigned read: FoodLogItems  | client owns 1 | assigned sees 1
PASS | dietitian child denial: FoodLogItems         | client owns 1 | unassigned sees 0 | assigned delete: 0 rows
PASS | user: FoodLogs insert claiming other owner   | own-account control insert (no meal slot): 1 rows | insert claiming user B: refused 42501 (42501 = row-level security)
FAIL | clinic admin permitted read                  | appointments of dietitians in their clinic 32 | administrator sees 3
FAIL | clinic admin denial: Appointments            | appointments outside their clinic 2 | administrator sees 1 | update: 0 rows | delete: 0 rows
FAIL | clinic admin denial: Payments                | payments on appointments outside their clinic 2 | administrator sees 1
SUMMARY | fixtures created 2 of 2 | counted checks 8 | passed 5 | failed 3 | inconclusive 0
```

**Raw summary:** 8 counted checks, 5 PASS, 3 FAIL, 0 INCONCLUSIVE.

**Correction (2026-12-23, documentation only; no re-run):** the three clinic FAIL lines were caused by incorrectly constructed test cohorts, not by a demonstrated database security failure. The script formed its "permitted" and "outside" cohorts from the dietitian's **current** clinic (taken from the pre-FR-073 base policy in `ProposedSupabaseAuthRlsAndStorage.sql`). The live policy printed above is the FR-073 **stored-clinic** policy: a clinic administrator sees an appointment only when its stored `Appointments.ClinicID` is a clinic they manage. Re-read against the live policy:

- The administrator saw 3 appointments in the "permitted" cohort and 1 in the "outside" cohort: 4 in total.
- The read-only investigation found exactly 4 appointments with a non-null `ClinicID`, all at this one clinic. Under the live policy every appointment this administrator can see (they were excluded as client or dietitian, and are not a platform admin) must carry their clinic's `ClinicID`; 4 visible rows within a set of 4 means the visible rows are exactly the clinic's stored appointments.
- The 1 appointment in the "outside" cohort is stored at the administrator's clinic although its dietitian has since left that clinic; FR-073 keeps such appointments with the clinic by design.
- The administrator saw none of the other 30 appointments, which have no matching stored clinic.
- Updates and deletes of appointments outside the administrator's clinic affected 0 rows.
- The 1 visible payment belongs to an appointment recorded at the administrator's clinic, consistent with the FR-073 stored-clinic payment branch.

**Corrected interpreted summary:** 8 checks, **8 PASS** for the behaviours actually exercised (the three clinic checks classified as PASS for consistency with the live stored-clinic policy). The cross-clinic administrator scenario remains **unverified** (see the limitation).

**Not performed:** no independent post-rollback database check was run; the absence of persistent change rests on the script structure (single `BEGIN … ROLLBACK`, no `COMMIT`, every write attempt undone by a forced `P0099` error, fixtures and five `pg_temp` helper functions removed by the rollback, UUID keys only, no sequence use).

**Withdrawn statement:** the 2026-12-23 remark that the database decides clinic visibility from the dietitian's current clinic was based on the base script and is incorrect for the live database.

## Owner-accepted verification limitation

The isolated database contains one clinic and one clinic administrator. Cross-clinic isolation with two different clinic administrators, or with appointments belonging to a second clinic, has **not** been demonstrated at the database level. A second clinic administrator cannot be created inside one rollback-only transaction without weakening a control: new `Users` rows require a Supabase Auth account; role changes require the trusted backend (`users_protect_role`, `is_trusted_backend()`); and the trusted backend role cannot act as `authenticated`. This is an untested scenario, not a demonstrated failure. The same stored-`ClinicID` predicate that excluded the 30 unattributed appointments is what would exclude another clinic's appointments, and the application-layer tests cover another clinic's administrator (NotFound). Accepted by the project owner on 2026-12-23 for the isolated prototype scope.

**Also out of scope:** the shared project (none of the database changes or checks were applied there).
