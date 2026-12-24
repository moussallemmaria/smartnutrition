# NFR-006 Data Integrity: audit, tests and PostgreSQL test plan

**Date:** 2026-12-24. **Status:** CV since 2026-12-24 on owner approval (section 10); IT before that. **Sections 1 to 6 are kept as written before the fix. The three gaps are now fixed and tested on a local PostgreSQL 17: see section 7. Appointments and payments were tested later the same day, which also found a missing index in the isolated project (section 8); it has since been added there (section 9).**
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

## 7. Approval, fix and PostgreSQL test (2026-12-24)

**Relayed by Maria: Sarah approved all three points in section 5.**

### The fix

`Data/UserWriteLock.cs` takes one database lock per user (`pg_advisory_xact_lock`) until the transaction ends. It is the first command in four writes, so a request that waited sees what the previous one saved. No database change is needed.

| Write | Second request now |
|---|---|
| Complete or undo a glass of water | Gets the saved state; no second log |
| Step sync | Updates the same row |
| Generate the first plan | Is refused: "You already have a meal plan for these dates." |
| Generate the next plan | Is refused |

The next plan was not one of the three gaps in the approval message. It has the same weakness (section 1) and could otherwise still overlap with a first plan, so it takes the same lock.

### Test on a temporary local PostgreSQL 17.12

`DataIntegrityDisposablePostgresTests` runs the real services with the real `smartnutrition_api` login and row-level security: **13 of 13 passed**. Each two-session check ran 20 times.

| Plan # | Check | With the lock | Lock switched off (1 run) |
|---|---|---|---|
| 1 | Same glass of water twice | 1 linked log; undo leaves 0 | 2 logs; undo leaves 1 |
| 2 | Steps for the same day twice | 1 row, 1,000 or 1,500 steps | 2 rows, 2,500 steps |
| 3 | First plan twice | 1 active plan, 1 refusal | 2 active plans |
| 4 | Next plan twice | 1 new active plan | 2 active plans |
| 5 | Two different meals for one slot | 1 log, same meal as the slot | Not applicable (unique index) |
| 7 | Free meal change twice | 1 saved, 1 refused | Not applicable (trigger) |
| 12 | Forced failure before commit (first plan, steps, water, meal choice) | Nothing saved | Not applicable |
| 13 | Invalid, orphan and wrong-owner row | All refused (23514, 23503, owner trigger) | Not applicable |

Also: two different users do not wait for each other (1 run), and the server log shows no deadlock. The final query found 1 repeated step row, 1 unlinked water log and 2 overlapping plan pairs, the number the four lock-off runs were expected to leave.

The lock-off column shows that the gaps in section 3 were real on PostgreSQL and that these checks detect them.

### Differences from the plan

- **Schema.** The repository's scripts cannot build the whole database from empty: `ApplyAppointmentClinicOwnership.sql` (FR-073) requires exactly 29 existing appointments, and the audit-log, suspension and catalog-retirement scripts need FR-073. No script was changed and no data was faked. The tables, checks and indexes came from the EF model (`dotnet ef dbcontext script`), followed by the base security script, the two meal-change scripts and the catalog-link script. An empty EF history table and small stand-ins for Supabase's `auth` and `storage` were added.
- **Two processes.** Both sessions ran in one test process and called the code behind the in-process locks directly, instead of using two processes.
- **Meeting point.** The first session waits up to 0.4 seconds for the second before saving. With the lock, the second cannot arrive, which is the expected result.

### Not run

- **Checks 8 to 10** (appointments and payments) need the FR-073 rules, which could not be installed.
- **Check 11** (food photo) was not repeated; the earlier FR-041 result stands.
- **Check 6** (choose a meal while asking for new options) was not run and not fixed: it was not part of the approval. The possible effect is a chosen meal that is no longer among the options; its log still matches the choice.
- The app, a phone, the isolated project and the shared project were not used. No existing data was checked for old duplicates; the fix does not repair them.

### Automated tests without a database

Backend: **2,496 of 2,496 passed** (4 new: the lock is the first command in each of the four writes). The PostgreSQL class is opt-in and not counted.

### Cleanup

The temporary server was stopped, and its data, password and program copy were deleted. Port 55432 is free. The file list, count and size in the backup folder are unchanged. No Supabase project, User Secrets, `.env` or `appsettings` file was used or changed.

### Status

**Recommendation: stay at IT for now.** Water, activity, meals and plan selections are now shown to stay consistent on PostgreSQL. Two simultaneous sessions for appointments and payments are still untested. Sarah can either ask for that test, which needs a local copy of the isolated project's schema (structure only, a separate approval), or accept it as a limitation and move NFR-006 to CV.

## 8. Appointments and payments on PostgreSQL (2026-12-24, later the same day)

**Relayed by Maria: Sarah approved option 1:** read the isolated project's database structure once (no data), copy it to a temporary local server and test there.

### How the structure was copied

- One read-only transaction on the isolated project `oyfkgluxjnflnppkijyb` (pooler, port 6543; port 5432 was not used). It read table, rule, function, trigger and permission definitions only. No application table row was read and nothing was changed there.
- Copied: 75 tables, 65 functions, 58 triggers and 146 policies (server 17.11), loaded into a temporary local PostgreSQL 17.12. Read back and compared, the definitions match, apart from PostgreSQL writing some checks in another form. Supabase's `storage` and other service schemas were not copied.
- All user, appointment and payment rows were synthetic; the meal catalog came from our own EF model. Payments used the existing in-memory simulator; no money, email or AI service was involved.

### Finding: the isolated project lacks the meal-log index

**The unique index `UX_FoodLogs_PlanMealSlot` does not exist in the isolated project.** Section 1 lists meals as protected by it, but that is true only in the EF model. On the copied structure, two sessions choosing different meals for the same slot saved **2 meal logs**, so the check failed.

`Scripts/ApplyPlanFoodLogMealSlotUnique.sql` was then run unchanged on the local copy. It removed the duplicate and added the index, and the check passed 20 of 20. **It has not been run on the isolated project.** Until it is, only the in-process lock prevents a double log, which is enough while one copy of the API runs. The shared project was not checked.

### Results (20 runs each unless stated)

| Plan # | Two sessions at once | Result |
|---|---|---|
| 8 | Two users book the same time | 1 booking, 1 conflict |
| 8 | The same booking request twice | 1 appointment, same answer to both |
| 9 | Payment arrives while the hold expires | Last run: 9 booked and paid, 11 cancelled with the payment reversed; never mixed |
| 9 | Payment arrives while the user cancels | Last run: 11 booked and paid, 9 cancelled with the payment reversed; never mixed |
| 10 | The same payment result twice, or with the app's return | 1 succeeded payment, 1 recorded event |
| - | Two payment attempts started | 1 open attempt, 1 refused |
| - | Reschedule the same appointment twice | 1 replacement, which keeps the deposit |
| - | Reschedule to a time another user is booking | 1 of them gets it; the deposit stays with its owner |
| 12 | Forced failure while booking or confirming a payment (1 run) | Nothing saved; delivering the payment result again works |

- **Without the application's own locks,** the database rules alone still allowed only one booking per time and one open payment attempt. In that artificial case PostgreSQL sometimes stops the loser with a deadlock error instead of a clear refusal.
- **Control:** with the lock and the overlap rule both removed (1 run, local only), the same time was booked twice, so the check does detect double booking.
- **The 13 tests from section 7 were repeated on the copied structure:** 12 passed at once; the meal-choice test passed only after the index was added.
- **Final run: 28 of 28 passed** (15 new, 13 from section 7), with that index added. Backend without database tests: **2,496 of 2,496 passed.**
- **Corrected during the work:** the new tests first had a wrong expectation for the lock-off case and a wrong meeting point for payment against cancellation. Both were test mistakes. No application code changed.

### Not tested

- Cancellation by the dietitian, clinic platform fees, subscriptions, and progress records with two simultaneous sessions.
- Food photo (check 11), and choosing a meal while asking for new options (check 6; still not fixed).
- A real payment provider, the app, a phone, and the shared project. Existing data was not checked for duplicates.

### Cleanup

The local server, its data, its password and the copied structure were deleted. Port 55432 is free and the backup folder is unchanged. No `.env`, `appsettings` or User Secrets file was changed; `appsettings.Fr060Isolated.json` was read for the one connection.

### Status

**Recommendation: stay at IT until the meal-log index is applied to the isolated project, then move NFR-006 to CV.** Applying it needs Sarah's approval. The script deletes extra plan logs if a slot has more than one, so count them first.

## 9. Meal-log index applied to the isolated project (2026-12-24)

**Approval relayed by Maria.** `Scripts/ApplyPlanFoodLogMealSlotUnique.sql` (SHA-256 with LF line endings `68e28b193254934f7f6969c58687f130bcd59be26e0d8ac284395a893396f3a2`) ran once, unchanged, on the isolated project `oyfkgluxjnflnppkijyb` (pooler, port 6543) and reached `COMMIT`.

| Check | Before | After |
|---|---|---|
| Meal slots with more than one plan log | 0 | 0 |
| Food logs / plan logs | 45 / 45 | 45 / 45 |
| `UX_FoodLogs_PlanMealSlot` | Missing | Present, unique and valid |

- The script deleted 0 rows. The new index has the same definition as the EF model.
- The simultaneous meal test was not run on the isolated project; it passed on the local copy with the same index (section 8).
- The encrypted backup of the isolated project does not contain this index if it was made before this change. After restoring such a backup, run the script again.
- The shared project was not contacted, so whether it has this index is not known.

**Undo, if ever needed:** `DROP INDEX public."UX_FoodLogs_PlanMealSlot";` (no data is affected).

**Status:** the condition in section 8 is met, so **the recommendation is now to move NFR-006 to CV**, with the items under "Not tested" in section 8 as known limitations. It stays IT until Sarah confirms.

## 10. Status decision (2026-12-24)

**Relayed by Maria: Sarah approved moving NFR-006 from IT to CV.** The basis is the evidence in sections 7 to 9.

Accepted limitations:

- Not tested with two simultaneous sessions: cancellation by the dietitian, clinic platform fees, subscriptions and progress records.
- Choosing a meal while asking for new options is neither tested nor fixed.
- The fixes were not checked in the app or on a phone.
- Existing data was not checked for old duplicate steps, water logs or plans. Meal logs were checked in the isolated project: none.
- The shared project was not contacted or changed.
