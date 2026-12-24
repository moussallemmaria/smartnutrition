# NFR-006 Data Integrity: audit, tests and PostgreSQL test plan

**Date:** 2026-12-24. **Status:** IT (unchanged).
**SRS:** NFR-006 (Must, Whole System).

- User level: "The user's nutrition and progress information shall remain consistent."
- System level: "The system shall preserve the consistency of recorded meals, water intake, activity, appointments, payments, progress information, and plan selections when data is created or updated."
- Verification criterion: "Functional and data-integrity testing shall confirm that recorded information remains consistent after updates."

This session was code reading, in-memory tests and documentation. **No database or Supabase project was contacted, no SQL was run, and no application code changed.**

**Result:** ordinary updates, one after another, are well covered. For writes at the same time, appointments, payments, meal choices and food-photo confirmation have database protection. **Three other writes do not, and can record the same thing twice: water completion, step sync and first plan generation (section 3).** The gaps were reproduced in memory, not on PostgreSQL.

## 1. What protects each kind of record

"Rule" means a rule in the database schema or scripts. "In-process lock" works only while one copy of the API is running.

| Record | Protection | Two writers at once |
|---|---|---|
| Meals (plan log) | Unique index `UX_FoodLogs_PlanMealSlot`; recovery when the insert is refused; owner trigger; value checks | Protected by rule |
| Meals (food photo) | Row lock (`FOR UPDATE`), `UX_FoodPhotoAnalyses_FoodLog`, confirmation triggers | Protected by rule |
| Meal changes | Quota trigger with row lock (`meal_changes_enforce_swap`) and in-process lock | Protected by rule |
| Water | In-process lock; one log per occasion link (`UX_ScheduledWaterIntakes_WaterLog`); owner triggers | **Gap 1**, with two copies of the API |
| Activity: steps | Duplicates are merged at the next sync of the same day; value checks | **Gap 2**, even with one copy |
| Activity: workouts | Each request is a new record, by design; value checks | Not applicable |
| Appointments | Exclusion constraint `EX_Appointments_Dietitian_NoOverlap`, row and advisory locks, conditional status updates, repeat-request key | Protected by rule |
| Payments | Unique indexes (one pending, one succeeded, one provider reference), row locks, write triggers | Protected by rule |
| Progress | Unique measurement and weekly-report indexes; value checks. The app has no code that writes `ProgressRecords` | Measurements and reports protected by rule |
| Plans: first plan | Overlap check in code only | **Gap 3**, even with one copy |
| Plans: next plan | In-process lock and overlap check | Same weakness with two copies (read in code, not reproduced) |
| Plans: expiry after a goal change | Conditional update | Protected by rule |

The services save inside a database transaction, so a write that fails should leave nothing half-saved. This was shown on PostgreSQL for plan expiry (FR-082) and is read from the code elsewhere.

## 2. Evidence

### Automated tests, no database (run today)

Full backend suite without the classes that can open a real connection (`privacy-nfr005.md`, section 2): **2,492 of 2,492 passed** (2,461 before, plus 31 new). The part that covers the seven kinds of record:

| Area | Passed |
|---|---|
| Meals, plans and selections | 168 |
| Food photo | 37 |
| Water | 22 |
| Activity | 20 |
| Appointments and availability | 197 |
| Payments and fees | 241 |
| Progress, assessments, weekly report | 103 |
| Integrity rules in the model (new) | 29 |

New tests:

- `DataIntegritySchemaTests` (29): 12 "only one" indexes, 10 value checks and 7 owner links stay in the EF model. It reads the model; it does not show that a database has them.
- `MealPlanServiceTests.DataIntegrity.cs` (2, counted in the first row): when another copy of the API saves the meal log first, choosing or completing a meal still ends with one log that matches the slot. The database refusal is simulated.

**Limit:** the in-memory provider has no locks, triggers, unique indexes or real transactions.

### PostgreSQL (earlier work, not repeated today)

| Evidence | Where | Shows |
|---|---|---|
| FR-041: simultaneous photo confirmations | Shared project (historical) | One food log, with real parallel connections. It could not run on the isolated project |
| FR-082: rollback, and two recalculations at once | Isolated project, 2026-12-22 | Nothing half-saved; expired exactly once |
| FR-068, FR-069: rollback-only checks | Isolated project | Deposit rules and lock order in **one** session; two sessions stated as not verified |
| FR-075: fee rules and services | Isolated project (rollback-only) and a local PostgreSQL 17 | Fee and payment rules, one fee per clinic and month |
| NFR-012: restored copy | Local PostgreSQL 17, 2026-12-24 | The isolated project's constraints, indexes, triggers and policies came back equal; one invalid amount (23514) and one orphan row (23503) were refused. **Nothing about simultaneous writes** |

`fr017-isolated-environment.md` describes a two-writer meal-change check, but no recorded result was found, so it is not counted.

## 3. Gaps found

Each was reproduced today with a temporary in-memory test that made two requests overlap. Those tests were not committed, because they show wrong behaviour. PostgreSQL should behave the same, because no database rule forbids the result; that is an expectation until the test in section 4 is run.

| # | What happens | Result seen | Effect for the user | When |
|---|---|---|---|---|
| 1 | The same glass of water is completed through two copies of the API | 2 water logs, 1 linked | Water is counted twice in progress and the weekly report. Undo removes only the linked log | Only with two or more copies. The project runs one today |
| 2 | Two step syncs for the same day overlap | 2 rows; 1,000 steps became 2,000 | Progress and weekly totals are doubled until that day is synced again. The activity screen shows the right number | Possible now, for example two phones or a repeated request |
| 3 | Two "generate plan" requests overlap | Both succeed; 2 active plans for the same dates | One plan is shown; planned meals of both are counted in reports | Possible now, for example a repeated request after a slow answer |

Whether the app's buttons can trigger 2 or 3 was not tested on a phone. No existing data was checked for such duplicates.

Also read in the code, not reproduced: choosing a meal and asking for new options use different locks, so a slot could end with a chosen meal that is no longer among its options.

**Proposed fix (not made; needs approval):** take one database lock per user (`pg_advisory_xact_lock`, already used for availability) at the start of these writes, before anything is read. It is a small code change and needs no schema change. A unique index for steps and an exclusion rule for plan dates would be stronger, but they change the database and need existing data checked first.

## 4. PostgreSQL test plan (not run)

**Goal:** show with two real, simultaneous sessions that each kind of record stays consistent.

**Method:** an opt-in test class runs the real services with synthetic users. Two separate database connections each start a transaction, meet at a barrier just before the write, and then continue together (the method used for FR-082). Because the in-process locks would hide the problem, the water, meal and next-plan checks run in two separate processes. The class is not written yet.

| # | Two sessions at once | Passes when |
|---|---|---|
| 1 | Complete the same glass of water | 1 water log, linked; undo leaves 0 |
| 2 | Sync steps for the same day | 1 row; the total equals one of the two values |
| 3 | Generate a first plan | 1 active plan; the other request gets a clear refusal |
| 4 | Generate the next plan | 1 new plan, linked to the questionnaire |
| 5 | Choose two different meals for one slot | 1 plan log, for the same meal as the slot |
| 6 | Choose a meal while asking for new options | The chosen meal is one of the options, or none is chosen |
| 7 | Use the one free meal change twice | 1 change saved, 1 refused |
| 8 | Two users book the same time | 1 booking, 1 conflict |
| 9 | Pay a deposit while the hold expires | Booked with 1 payment, or cancelled with none; never mixed |
| 10 | Deliver the same payment result twice | 1 succeeded payment |
| 11 | Confirm the same food photo twice | 1 food log |
| 12 | Fail each write on purpose just before commit | No row changed |
| 13 | Insert an invalid, an orphan and a wrong-owner row | All refused, with the expected error |

- Checks 1 to 11 run 20 times each. **One wrong result fails the check.**
- After each check, a query counts duplicates, unlinked water logs and overlapping plans. The expected count is 0.
- **Checks 1 to 4 are expected to fail until section 3 is fixed.** Check 6 may fail. The raw result is recorded either way.

### Where to run it

| | Temporary local PostgreSQL 17 | Isolated project |
|---|---|---|
| Risk to project data | None | Low, but real commits are needed: another session cannot see uncommitted rows |
| Cleanup | Delete the temporary folder | Delete synthetic rows one table at a time; some tables refuse deletion |
| Failing on purpose, 20 repeats | Safe and fast | Slow; the FR-041 suite could not connect there |
| Same as the real database | Schema must be rebuilt and compared | Yes |
| Sign-in accounts | Not needed (a small `auth` stand-in) | Disposable Auth users needed |

**Recommendation: the temporary local server.** Locks and unique indexes work the same way there, and nothing real can be damaged. FR-075 and NFR-012 used the same setup. It does not prove that the isolated project has the same rules today; the NFR-012 comparison of 2026-12-24 supports that.

**Schema:** build it from this repository (EF migrations, then the reviewed scripts) with synthetic rows only, so no Supabase project is contacted and no backup is opened. Whether every script runs on an empty local database is not known; some check for isolated-project data and may refuse. If one does, stop and report it. Do not edit the script or fake its data.

### Steps, cleanup and undo

1. Confirm port 55432 is free. Copy the PostgreSQL 17.12 program files from `C:\Users\user\SmartNutrition-backups\tools\pgsql` to a new temporary folder. The original is only read, and nothing else in that backup folder is opened.
2. Start a new server as a normal process on `127.0.0.1:55432` with a random password that is not saved in the repository. The PostgreSQL 16 service on port 5432 is not touched.
3. Build the schema, list its rules and compare them with the names used in section 1.
4. Pass the local connection to the test process only. User Secrets, `.env` and `appsettings` are neither used nor changed. The database guard already allows a loopback address and stays as it is.
5. Run the checks and save the results.
6. Cleanup: stop that server only, delete its temporary folder, and confirm that port 55432 is free and the backup folder is unchanged.

**Undo:** cleanup is the undo. No project database is changed.

## 5. Decisions and approvals needed from Sarah

1. **Fix the three gaps** in the code with a per-user database lock (no schema change)? *Recommended, before the test.*
2. **Run the test on a temporary local PostgreSQL 17** with synthetic data? This covers:
   - copying the PostgreSQL 17 program files from the backup tools folder;
   - starting and stopping a temporary server on `127.0.0.1:55432`;
   - running the repository's migrations and scripts on that local server only;
   - adding the opt-in test class;
   - deleting the temporary server and its data afterwards.
3. **Scope:** accept that the shared project is not covered, as for the other isolated-prototype requirements?

Not requested: the isolated project, the shared project, port 5432, any download, or any change to settings or secrets.

## 6. Status

**Recommendation: stay at IT.** The criterion asks for proof that information "remains consistent after updates", and section 3 shows cases where it does not. CV can be considered after the fix and a passed test on PostgreSQL. The status is Sarah's decision.
