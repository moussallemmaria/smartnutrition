# NFR-002 Performance: cause of the slow payment history, fix and measurement plan

**Date:** 2026-12-25, updated 2026-12-26. **Status:** CV since 2026-12-26 (section 19). **Latest measurement (2026-12-26, API in Azure): 99.8% (6 at a time) and 99.0% (1 at a time) of the measured read requests within 2 seconds, so they meet the 95% target (section 19, with its limits).** The first live measurements on 2026-12-25 did not (sections 8 and 11). Sections 1 to 7 are kept as written before that measurement.
**SRS:** NFR-002 (Must, Whole System).

- User level: "Normal application interactions should respond without unnecessary delay."
- System level: "The system shall complete ordinary non-AI user-interface operations within 2 seconds for at least 95% of requests under normal operating conditions."
- Verification criterion: "Performance testing shall measure response times under defined normal operating conditions."

This session was code reading, one code change, automated tests and documentation. **No Supabase project was contacted, no SQL was run and no live time was measured.**

**Result:**

1. Payment history was slow because it made 5 to 7 database trips, one after another. It now makes 3 (section 2).
2. **A newer cost affects every signed-in request.** The suspended-account check, added on 2026-12-23, makes about 5 more trips each time. The measurements of 2026-12-16 are older than this check, **so they no longer show today's speed** (section 3).
3. By estimate, payment history is still over 2 seconds until the cost in point 2 is reduced. That code is shared and protects security, so the change is proposed, not made (section 4).

## 1. Live measurements so far (historical, isolated project)

From `clinic-statistics-financial-fr074.md` and `platform-clinic-fee-fr075.md`. Nothing was measured today.

| Endpoint | Date | Median | Over 2 s |
|---|---|---|---|
| Clinic statistics (FR-074) | 2026-12-15 | 907–960 ms | 0 of 60 |
| Clinic statistics (FR-074), control | 2026-12-16 | 553–561 ms | 0 of 60 |
| Clinic fee list (FR-075) | 2026-12-16 | 807–977 ms | 0 of 60 |
| Current fee payment attempt (FR-075) | 2026-12-16 | 551–555 ms | 0 of 60 |
| Payment history (FR-070) | 2026-12-16 | 1,631–1,932 ms | **17 of 60** (12 and 5 of 30) |

The same payment history took 9 ms on a local database. The time is spent travelling to the database, not working in it.

## 2. Payment history: cause and fix

A "trip" is one message to the database and its answer. The figures below are read from the code. `BEGIN` is not counted, because Npgsql sends it together with the first command. Opening a new connection is not counted either.

| Trip | Before | Now |
|---|---|---|
| Caller's role | 1 | 1 |
| Clinics of a clinic administrator | 1 | in the payments statement |
| Payments | 1 | 1 |
| Appointments | 1 | in the payments statement |
| Names | 1 | in the payments statement |
| Clinic fees (only when a fee payment is listed) | 1 | in the payments statement |
| Commit | 1 | 1 |
| **User or dietitian** | **5** | **3** |
| **Clinic administrator** | **6, or 7 with a fee payment** | **3** |

The measured account was a clinic administrator without fee payments: 6 trips in 1.6–1.9 s, or about 0.3 s each. Clinic statistics fits the same figure: 2 trips in about 0.55 s.

**Changed:** `Payments/PaymentHistoryService.cs` only. The list, the detail and the receipt use the same statement. There is no SQL script, index, migration or API change.

**Not changed:** the role is still read first, and any other role is refused before payments are read. The access filters are the same rules, now applied in the same statement as the details. Only names are read from other people's accounts. The trusted login is still used, as before, so row-level security was not and is not what protects this endpoint.

## 3. The suspended-account check on every request

`Auth/SuspendedAccountEnforcement.cs` (commit `79c0171`, 2026-12-23) reads the account status from the database on every signed-in request, on purpose and without a cache. It opens its own user-scoped session: set the role, set the claims, check the session, read the status, commit. **That is 5 trips before the endpoint starts.**

Estimates at 0.3 s per trip. **These are calculations, not measurements:**

| Request | Trips on 2026-12-16 | Trips now | Estimate now |
|---|---|---|---|
| Clinic statistics | 2 | 7 | about 2.1 s |
| Payment history, clinic administrator, without today's fix | 6 | 11 | about 3.3 s |
| Payment history, with today's fix | – | 8 | about 2.4 s |

Endpoints on the user-scoped login pay the 3 session trips a second time for their own work, then one trip per query and one to commit. Screens with many queries (progress, meal plan, home) are likely slower than payment history.

## 4. Proposed change (not made; needs approval)

| Option | Effect | Payment history, estimate |
|---|---|---|
| **A.** Send the three session commands together in `Data/UserScopedDatabase.cs` | Saves 2 trips in the check, and 2 more in every endpoint on the user-scoped login | 6 trips, about 1.8 s |
| **B.** A, and also read the account status in that same message | The check becomes 1 or 2 trips | 4 or 5 trips, about 1.2–1.5 s |
| **C.** Run the API close to the database (hosting) | Every trip becomes much shorter; no code change | Not estimated |

**Recommendation: B.** The status would still be read on every request, never cached, and the session checks would still stop the request if anything is wrong. This is shared security code used by most of the API, so it needs Sarah's review and new row-level-security tests on PostgreSQL.

## 5. What the target covers and what is not measured

The target covers the whole system except AI operations. The API controllers have 95 GET actions; **4 have a live measurement**, all from before 2026-12-23. No saving action (POST, PUT, PATCH, DELETE) and no app screen has been timed for this requirement.

| Area | Not measured | In the script |
|---|---|---|
| Regular user | Profile, latest assessment, grocery list, progress, activity, appointments, dietitians | `user` |
| Regular user | Favourites, workouts, weekly reports, water reminders, notification settings, subscription, dietitian directory, bookable times | `user2` |
| Dietitian | Appointments, clients, availability, price | `dietitian` |
| Clinic administrator | Clinic list and page, appointments, dietitians, availability (statistics is repeated) | `clinic` |
| Current meal plan, planning review, clinic fee list | **Left out: opening them can save data** (missing water times, a review record, a due fee) | No |
| Photos | Left out: they create signed links in Supabase Storage | No |
| Administrator pages | No administrator sign-in for the isolated project was available on 2026-12-16 | No |
| Details, access checks, restaurants, saving actions | Need chosen records or change data | No |
| App screens | Time from tap to finished screen on a phone | No |

### Measurement plan (not run)

`Scripts/measure-nfr002.js` runs one group in about a minute: 5 to 8 endpoints, 20 calls each, at most 6 at a time, stopping after 100 seconds. It prints the first call, median, 95th percentile, maximum and calls over 2 s. Errors count as slow.

- **What it contacts:** only the API on this computer (`http://127.0.0.1:5237`). That API then reads the isolated project `oyfkgluxjnflnppkijyb`. The shared project is not contacted: the script refuses any token that the isolated project did not issue.
- **It only reads:** it sends GET requests to a fixed list. A text search of the service code behind each found nothing that saves.
- **What it needs:** the owner's approval; the API running in the `Fr060Isolated` environment with today's code; an access token of a demo account for each group in `NFR002_ACCESS_TOKEN` (never printed or saved). Signing in to get a token contacts the isolated project's sign-in service and creates a session there.
- **Background work:** the running API also has its own background workers, which can write to the isolated project whether or not the script runs.
- Without `--run` it only prints the list and contacts nothing.

**Pass rule:** at least 95% of calls within 2 s for every endpoint. With 20 calls, one slow call is allowed.

**Still to define:** the SRS asks for "defined normal operating conditions". Proposal: one user, a stable connection, and the API already started. The owner should also decide whether the API on a development computer counts, or only a hosted one.

## 6. Evidence

### Automated tests, no database (2026-12-25)

- **Backend: 2,601 of 2,601 passed** (2,592 before, plus 9 new), without the classes and tests that can open a real connection.
- **New, `PaymentHistoryPerformanceTests` (9):** every role and view sends exactly 2 statements and 1 commit; a refused role never reaches the payments; the statement keeps the access filter for each role and reads only names; an administrator of two clinics sees each payment once, with its own details. The PostgreSQL commands are recorded, never sent.
- The existing payment history, receipt, clinic and fee tests passed unchanged.
- **Frontend: 925 of 925 passed** on a temporary copy of the committed files with LF line endings. In the working folder on this Windows computer, 917 of 925 passed. The 8 failures are not from this change: they check text patterns that expect LF, and the files here have CRLF.
- **The script** was tried against a small local stand-in server: it sent only GET requests, flagged the slow endpoint, and refused a token from another project.

**Limit:** these tests count statements. They measure no time.

### Live measurements

None today. Section 1 is historical.

### Device checks

None.

### Unverified assumptions

- 0.3 s per trip comes from the connection of 2026-12-16.
- The new statement was not run on PostgreSQL. It was only translated to PostgreSQL SQL by EF Core.
- The trusted login can read `Clinics` and `ClinicPlatformFees` for every role's history. The repository scripts grant this; it was not checked live.
- The trip counts are read from the code, not from network traffic.

## 7. Approvals needed from Sarah

1. **Run the read-only measurement** on the isolated project, one group at a time (section 5)?
2. **Change the shared session code** (section 4, option B), with row-level-security tests afterwards?
3. **Define "normal operating conditions"** (section 5)?

**Undo of today's change:** revert the commit. No data or database structure is affected.

## 8. Live measurement on the isolated project (2026-12-25)

**Approval relayed by Maria: Sarah approved all three points of section 7.** So "normal operating conditions" means one user, a stable connection and the API already started. Whether the API on a development computer counts, or only a hosted one, was asked in the same point but not answered separately.

**Result: the target is not met. 3 of 343 calls (0.9%) finished within 2 seconds; the target is 95%.**

Times in milliseconds, after the first call of each endpoint.

| Group | Endpoint | Calls | Median | p95 | Max | Over 2 s |
|---|---|---|---|---|---|---|
| Regular user | Payment history | 13 | 3,521 | 6,069 | 6,069 | 13 |
| | Profile | 13 | 5,646 | 6,462 | 6,462 | 13 |
| | Latest assessment | 13 | 5,608 | 6,977 | 6,977 | 13 |
| | Grocery list (404, no list) | 13 | 4,004 | 4,862 | 4,862 | 13 |
| | Progress analytics | 13 | **12,227** | 15,016 | 15,016 | 13 (1 error) |
| | Activity | 13 | 4,048 | 6,313 | 6,313 | 13 |
| | Appointments | 13 | 6,983 | 9,333 | 9,333 | 13 |
| | Dietitians | 12 | 5,780 | 10,537 | 10,537 | 12 |
| Dietitian | Payment history | 20 | 3,563 | 5,436 | 6,795 | 20 |
| | Appointments | 20 | 6,257 | 8,298 | 8,384 | 20 |
| | Clients | 20 | 5,133 | 6,553 | 7,569 | 20 |
| | Availability | 20 | 4,668 | 7,373 | 8,678 | 20 |
| | Price | 20 | 4,200 | 5,188 | 7,742 | 20 |
| Clinic administrator | Payment history | 20 | 3,158 | 3,839 | 4,592 | 20 |
| | Clinic list | 20 | 2,997 | 4,061 | 5,668 | 20 |
| | Clinic page | 20 | 3,399 | 4,919 | 5,291 | 20 |
| | Statistics | 20 | 2,645 | 4,145 | 4,380 | 17 |
| | Appointments | 20 | 4,258 | 6,574 | 6,839 | 20 |
| | Dietitians | 20 | 3,968 | 5,716 | 6,800 | 20 |
| | Availability | 20 | 4,255 | 7,096 | 15,004 | 20 (1 error) |

**How it was run:** the API ran on the development computer with commit `2844c3a`, in the `Fr060Isolated` environment, on database port 6543. Maria signed in to three demo accounts. 6 calls ran at a time. The API was stopped afterwards. The shared project was not contacted.

### What it shows

- **Payment history** was slower than on 2026-12-16 (3.2 s against 1.6–1.9 s for the clinic administrator), although it now makes fewer trips.
- **Clinic statistics**, whose code did not change, went from about 0.55 s to 2.6 s. This fits the account check added on 2026-12-23 (section 3).
- **The distance to the database is the main cost.** The isolated project is in Tokyo (`ap-northeast-1`, read from the connection settings). At 7 and 8 trips, statistics and payment history work out at about 0.38–0.45 s per trip, more than the 0.3 s assumed in section 3.
- **Option B alone is probably not enough.** At about 0.4 s per trip, payment history would take about 1.6–2.0 s in the middle case, so more than 5% of calls would likely stay over 2 s. Screens with more queries would stay well over.

### Limits of this measurement

- 6 calls at a time is heavier than one person using the app, and may have made the times longer. How much is not known.
- The clinic comparison with 2026-12-16 is not exact: the day, the number of parallel calls and possibly the port were different.
- The regular user group reached its time limit after 103 of 160 calls.
- The `user2` group was not measured: at least one endpoint failed its first call. The script did not record which one; it has since been changed to name such an endpoint and measure the others.
- Administrator pages, saving actions and app screens were not measured.

### Problems during the run

- **First attempt, no measurement:** the API was started on port 6543 without `No Reset On Close=true`, which that port needs. Requests and background jobs failed or timed out, among them payment checks and the monthly clinic fee job. The log shows failed attempts; the database was not checked afterwards. The setting was then added for that process only.
- **Port 5432:** `appsettings.Fr060Isolated.json` uses port 5432, which the project rules do not allow. The file was not changed. Starting the API normally still uses 5432. Changing it to 6543 also needs `No Reset On Close=true`.
- **Subscription checkout job:** it failed once at each start (`PostgresException`, then `NotSupportedException`). After the corrected start it did not fail again. The cause was not investigated.
- **Dietitian names:** the log says they are unavailable until `Scripts/ApplyDietitianPublicNames.sql` is applied. Not investigated.

### Next steps

1. **Decide where the API and database will run.** Placing them in the same region shortens every trip and needs no code change. This is likely the biggest gain.
2. **Option B** (approved, not started): fewer trips for the session and account check, with row-level-security tests. Using a database for those tests needs separate approval.
3. **Reduce the queries of the slowest screens**, starting with progress analytics.
4. **Measure again**, also with one call at a time.

## 9. Fewer trips for the session and the account check (2026-12-25)

Option B of section 4. Maria decided to go ahead the same day. **Written before the PostgreSQL test in section 10.**

| Trips | Before | Now |
|---|---|---|
| Account check on every signed-in request | 5 | 2 |
| Session setup of an endpoint on the user-scoped login | 3 | 1 |
| Payment history in total | 8 | 5 |

- `Data/UserScopedDatabase.cs`: the three session commands are the same and in the same order, but are sent in one message. The account check adds its status query to that message, then commits.
- `Auth/SuspendedAccountEnforcement.cs`: uses that combined read. The status is still read on every request and never cached, and a failure still answers 503.
- The session check is read first. If it fails, the status is not used and the request stops.
- No SQL script, migration, setting or API answer changed.

**Automated tests, no database:** backend 2,604 of 2,604 (3 new), frontend 925 of 925 on an LF copy. The new tests check the commands, their order, and that the user id is sent only as a parameter. The existing suspension and session tests passed unchanged.

**Not verified:** row-level security, the role change and the suspended-account refusal with the combined message on a real PostgreSQL; the new speed.

**Proposed test:** a temporary local PostgreSQL 17 with synthetic users, as for NFR-006. No Supabase project is involved.

**Undo:** revert the commit.

## 10. Test on a temporary local PostgreSQL 17 (2026-12-25)

Approved by Maria. Synthetic users only; no Supabase project was contacted.

**New: `SessionBatchDisposablePostgresTests`, 7 of 7 passed,** through the real `smartnutrition_api` and `smartnutrition_trusted` logins and the repository's security script (146 policies):

| Check | Result |
|---|---|
| Active, suspended and missing accounts | Read correctly; a suspension or reactivation counts on the next read |
| Another user's row | Not visible and not changed, also when the status query is given that user's id |
| The same connection used again | No role or user left behind; without a session, reading `Users` is refused |
| A login that bypasses row-level security, or cannot take the role | Refused |
| A wrong `auth.uid()` | Refused |
| A database without the suspension columns | Recognised, as before |
| 400 reads, 20 at a time, for two users on 5 connections | No status mixed up |
| Payment history for a user, dietitian and clinic administrator | Each sees only the allowed payments; details and receipts are correct |

**Trips counted between the program and the server,** on an open connection: account check **2**, session setup **1**, payment history **3**. This confirms the figures in section 9.

**Repeated: `DataIntegrityDisposablePostgresTests` (NFR-006), 28 of 28 passed** with the new session code.

**Automated tests, no database:** backend 2,604 of 2,604, without the new opt-in class.

**Method:** as in `data-integrity-nfr006.md`, section 7: tables from the EF model, then the security script, and for the NFR-006 tests also the meal-change, catalog-link and meal-log scripts. The sign-in and storage parts of Supabase were small stand-ins. The first tries failed on the setup order and two mistakes in the new test; no application code changed.

**Cleanup:** the server, its data, password and program copy were deleted. Port 55432 is free, and the backup tools folder has the same number of files.

**Not verified:** the combined message through Supabase's pooler, the refusal of a suspended account in the app, and the new speed. These need the isolated project or a phone.

## 11. Second live measurement (2026-12-25, after the session change)

Approved by Maria. Same computer, database and demo accounts as in section 8, with the code of commit `41d7444`. Each group was measured twice: 6 calls at a time, as before, and 1 at a time, which is closer to one person using the app.

**Result: much faster, but the target is still not met.**

| Run | Within 2 s | Target |
|---|---|---|
| Section 8, 6 at a time | 3 of 343 (0.9%) | 95% |
| Now, 6 at a time | 84 of 260 (32.3%) | 95% |
| Now, 1 at a time | 48 of 119 (40.3%) | 95% |

Times in milliseconds, after the first call of each endpoint.

| Account | Endpoint | Median, section 8 | Median, 6 at a time | p95 | Over 2 s | Median, 1 at a time | Over 2 s |
|---|---|---|---|---|---|---|---|
| Regular user | Payment history | 3,521 | 1,609 | 2,036 | 1/10 | 2,309 | 3/4 |
| | Profile | 5,646 | 3,014 | 4,009 | 10/10 | 2,899 | 4/4 |
| | Latest assessment | 5,608 | 3,242 | 3,983 | 10/10 | 2,890 | 4/4 |
| | Grocery list (404, no list) | 4,004 | 2,027 | 2,385 | 6/10 | 1,897 | 1/4 |
| | Progress analytics | 12,227 | 8,097 | 9,544 | 10/10 | 7,772 | 4/4 |
| | Activity | 4,048 | 1,975 | 2,704 | 5/10 | 1,848 | 0/3 |
| | Appointments | 6,983 | 3,074 | 5,151 | 10/10 | 2,926 | 3/3 |
| | Dietitians | 5,780 | 3,449 | 5,285 | 10/10 | 3,909 | 3/3 |
| | Favourites | – | 2,656 | 2,923 | 10/10 | 2,065 | 5/5 |
| | Workouts | – | 2,256 | 2,538 | 6/10 | 1,795 | 0/5 |
| | Water reminders | – | 2,502 | 3,390 | 10/10 | 2,080 | 5/5 |
| | Notification settings | – | 2,045 | 2,508 | 7/10 | 1,524 | 0/5 |
| | Subscription | – | 2,915 | 3,250 | 10/10 | 2,296 | 5/5 |
| | Dietitian directory | – | 4,366 | 5,394 | 10/10 | 3,604 | 5/5 |
| Dietitian | Payment history | 3,563 | 1,525 | 2,028 | 1/10 | 1,526 | 0/5 |
| | Appointments | 6,257 | 3,038 | 3,270 | 10/10 | 3,025 | 5/5 |
| | Clients | 5,133 | 2,516 | 2,588 | 10/10 | 2,511 | 5/5 |
| | Availability | 4,668 | 2,534 | 2,572 | 10/10 | 2,510 | 5/5 |
| | Price | 4,200 | 1,754 | 2,225 | 1/10 | 1,765 | 0/5 |
| Clinic administrator | Payment history | 3,158 | 1,280 | 1,321 | 0/10 | 1,271 | 0/5 |
| | Clinic list | 2,997 | 1,255 | 1,359 | 0/10 | 1,253 | 0/5 |
| | Clinic page | 3,399 | 1,785 | 3,271 | 1/10 | 1,772 | 0/5 |
| | Statistics | 2,645 | 1,024 | 1,072 | 0/10 | 1,008 | 0/5 |
| | Appointments | 4,258 | 2,295 | 3,085 | 10/10 | 2,273 | 5/5 |
| | Dietitians | 3,968 | 2,016 | 2,071 | 8/10 | 2,014 | 4/5 |
| | Availability | 4,255 | 2,274 | 2,849 | 10/10 | 2,270 | 5/5 |

### What it shows

- **Payment history now takes 1.3 to 1.6 s with 6 calls at a time**, against 3.2 to 3.6 s in section 8. The clinic administrator had no slow call. The regular user did: 1 of 10, and 3 of 4 with one call at a time (median 2.3 s).
- **9 of 26 endpoints had no call over 2 s with one call at a time.** The others did.
- **One trip took about 0.25 s:** clinic payment history makes 5 trips in 1.27 s, and statistics makes 4 in 1.01 s. In section 8 a trip took about 0.38–0.45 s. **So part of the improvement comes from a faster connection that evening, not only from the code.**
- At 0.25 s per trip, about 7 trips fit into 2 seconds, and fewer when the connection is slower. The endpoints still over 2 s make more trips than that.
- Working one call at a time gave similar medians for the clinic administrator and the dietitian. For them, the 6 parallel calls were not the main reason for the slow times.

### Limits

- Few calls per endpoint: 10 with 6 at a time, and 3 to 5 with one at a time. With 10 or fewer calls, p95 is simply the slowest call.
- The regular user's one-at-a-time run reached its time limit: 29 of 40 calls.
- Weekly reports (402) and bookable times (400) were not measured. The first needs a paid plan and the second was refused; the script sends it without extra values.
- Administrator pages, saving actions and app screens were not measured.
- The dietitian names warning of section 8 appeared again. The dietitian lists may behave differently once that script is applied.

The API was stopped afterwards. The combined session message ran on the isolated project through its pooler without a database error in the log. No suspended account was used there.

### Next steps

1. **Decide where the API and database will run.** In the same region a trip takes far less time, which would help every endpoint at once. **Decided by Maria later the same day:** the final version uses the isolated project in Tokyo, so the plan was to host the API there too. Azure refused Tokyo for the student account, so Maria chose India South Central, the closest allowed region. The API runs there since 2026-12-26, measured in section 12. Steps: [`hosting-setup-tokyo.md`](hosting-setup-tokyo.md).
2. Or reduce the queries screen by screen, starting with progress analytics (about 8 s), the dietitian lists, profile and appointments.
3. Measure again under the chosen conditions, with more calls per endpoint.

## 12. Third live measurement: the API in Azure (2026-12-26)

Run by Maria. The API ran in Azure India South Central (Basic B1, commit `74bf7df`); the database stayed in Tokyo. Same computer in Lebanon, demo accounts, endpoints and method as in section 11. Times include the way from Lebanon to India.

**Result: almost at the target, but not met.**

| Run | Section 11 (API on the computer) | Now (API in Azure) | Target |
|---|---|---|---|
| 6 at a time | 84 of 260 (32.3%) | **245 of 260 (94.2%)** | 95% |
| 1 at a time | 48 of 119 (40.3%) | **123 of 130 (94.6%)** | 95% |
| 6 at a time, without progress analytics | – | 245 of 250 (98.0%) | |
| 1 at a time, without progress analytics | – | 123 of 125 (98.4%) | |

Times in milliseconds, after the first call of each endpoint.

| Account | Endpoint | Median, section 11 | Median, 6 at a time | p95 | Over 2 s | Median, 1 at a time | Over 2 s |
|---|---|---|---|---|---|---|---|
| Regular user | Payment history | 1,609 | 920 | 1,328 | 0/10 | 925 | 0/5 |
| | Profile | 3,014 | 1,480 | 1,964 | 0/10 | 1,533 | 0/5 |
| | Latest assessment | 3,242 | 1,474 | 1,841 | 0/10 | 1,535 | 0/5 |
| | Grocery list (404, no list) | 2,027 | 1,001 | 1,426 | 0/10 | 1,020 | 0/5 |
| | **Progress analytics** | 8,097 | 3,674 | 4,078 | 10/10 | 3,686 | 5/5 |
| | Activity | 1,975 | 1,014 | 1,064 | 0/10 | 1,024 | 0/5 |
| | Appointments | 3,074 | 1,541 | 1,842 | 0/10 | 1,524 | 0/5 |
| | Dietitians | 3,449 | 1,616 | 2,470 | 3/10 | 1,650 | 0/5 |
| | Favourites | 2,656 | 1,109 | 1,181 | 0/10 | 1,125 | 0/5 |
| | Workouts | 2,256 | 1,000 | 1,411 | 0/10 | 984 | 0/5 |
| | Water reminders | 2,502 | 1,133 | 1,212 | 0/10 | 1,127 | 0/5 |
| | Notification settings | 2,045 | 884 | 1,087 | 0/10 | 922 | 0/5 |
| | Subscription | 2,915 | 1,235 | 1,349 | 0/10 | 1,275 | 0/5 |
| | Dietitian directory | 4,366 | 1,870 | 1,946 | 0/10 | 1,843 | 0/5 |
| Dietitian | Payment history | 1,525 | 962 | 1,475 | 0/10 | 924 | 0/5 |
| | Appointments | 3,038 | 1,610 | 2,043 | 1/10 | 1,644 | 0/5 |
| | Clients | 2,516 | 1,358 | 1,705 | 0/10 | 1,425 | 0/5 |
| | Availability | 2,534 | 1,350 | 2,022 | 1/10 | 1,435 | 0/5 |
| | Price | 1,754 | 999 | 1,399 | 0/10 | 1,025 | 0/5 |
| Clinic administrator | Payment history | 1,280 | 770 | 875 | 0/10 | 815 | 0/5 |
| | Clinic list | 1,255 | 756 | 850 | 0/10 | 819 | 1/5 |
| | Clinic page | 1,785 | 992 | 1,029 | 0/10 | 1,042 | 1/5 |
| | Statistics | 1,024 | 644 | 724 | 0/10 | 718 | 0/5 |
| | Appointments | 2,295 | 1,231 | 1,349 | 0/10 | 1,297 | 0/5 |
| | Dietitians | 2,016 | 1,120 | 1,233 | 0/10 | 1,127 | 0/5 |
| | Availability | 2,274 | 1,235 | 1,545 | 0/10 | 1,237 | 0/5 |

### What it shows

- **Progress analytics is the main reason the target is missed.** All 15 calls took more than 2 s (about 3.7 s). It caused 15 of the 22 slow calls.
- Every other endpoint has a median under 2 s. Payment history takes 0.8 to 0.9 s.
- Signing in and reading from the database work in Azure. No call failed.
- The dietitian directory (about 1.9 s) and the dietitian list (about 1.6 s) are close to the limit.

### Limits

- **The first calls are not counted in the result.** The first eight calls of the run took 8 to 14 s each, probably because the server had just started. Later first calls took 1 to 4 s.
- The share depends on which endpoints are measured, and each was called the same number of times. Real use would weigh them differently.
- Few calls per endpoint (10 and 5), one evening, one internet connection, no phone. With so few calls, p95 is simply the slowest call.
- Two calls of the clinic administrator took 2.5 and 4.3 s with one at a time, while the others took about 1 s. The cause is not known.
- Weekly reports, bookable times, administrator pages, saving actions and app screens were not measured, as in section 11.

### Next steps

1. Reduce the database trips of progress analytics. **Done in the code, section 13.**
2. Then upload and measure again, with more calls per endpoint. **Done, section 14.**

## 13. Progress analytics: fewer database trips (2026-12-26)

Approved by Maria. Uploaded to Azure and measured the same day: section 14.

**Change:** the screen asked the database many questions one after another. Now it reads the user and profile first, then the plan, and sends all other questions in one message (`Data/QueryBatch.cs`). Repeated questions were removed. Row-level security, owner filters and answers are the same. No database change.

**Trips, counted between the program and a temporary local PostgreSQL 17:**

| | Before | Now |
|---|---|---|
| Progress analytics, Free | 29 | 7 |
| Progress analytics, Premium | not recorded | 8 |

The account check adds 2 trips, as for every signed-in request. In section 12 the endpoint took 3.7 s for about 31 trips, so about 9 trips should take 1 to 1.5 s. This is an estimate, not a measurement.

**Tests:**

| Check | Result |
|---|---|
| Old and new code on the same synthetic data: 40 users, Free and Premium, 4 period choices | 160 of 160 complete answers identical |
| `SessionBatchDisposablePostgresTests`, with a new progress analytics test | 8 of 8, run twice |
| Backend tests without a database | 2,605 of 2,605 (1 new) |

The old code was only copied in for the comparison and is not in the repository. The first runs of the new test failed on two mistakes in the test itself: it counted the login of the first connection, and it reused row numbers on a second run. The temporary database was deleted.

## 14. Fourth live measurement: target reached for the measured requests (2026-12-26)

Run by Maria. API in Azure India South Central (Basic B1, commit `cd22a89`), database in Tokyo, computer in Lebanon. Same demo accounts, endpoints and method as in section 12, with 20 and 8 calls per endpoint instead of 10 and 5.

| Run | Section 12 | Now | Target |
|---|---|---|---|
| 6 at a time | 245 of 260 (94.2%) | **514 of 520 (98.8%)** | 95% |
| 1 at a time | 123 of 130 (94.6%) | **207 of 208 (99.5%)** | 95% |

**Progress analytics went from 3.7 s to 1.3 s, and none of its 28 calls was over 2 s.** The other endpoints stayed about the same, which suggests that the gain comes from the change in section 13. No call failed.

Times in milliseconds, after the first call of each endpoint.

| Account | Endpoint | Median, section 12 | Median, 6 at a time | p95 | Over 2 s | Median, 1 at a time | Over 2 s |
|---|---|---|---|---|---|---|---|
| Regular user | `account/payments` | 920 | 938 | 1,047 | 0/20 | 928 | 0/8 |
| Regular user | `profile` | 1,480 | 1,516 | 1,841 | 0/20 | 1,473 | 0/8 |
| Regular user | `account/nutrition-assessments/latest` | 1,474 | 1,494 | 1,647 | 0/20 | 1,468 | 0/8 |
| Regular user | `account/grocery-lists/current` | 1,001 | 1,016 | 1,287 | 0/20 | 1,005 | 0/8 |
| Regular user | `account/progress-analytics` | 3,674 | 1,324 | 1,518 | 0/20 | 1,328 | 0/8 |
| Regular user | `account/activity-tracking` | 1,014 | 995 | 1,274 | 0/20 | 1,023 | 0/8 |
| Regular user | `account/appointments` | 1,541 | 1,541 | 1,660 | 0/20 | 1,566 | 0/8 |
| Regular user | `account/dietitians` | 1,616 | 1,635 | 1,958 | 1/20 | 1,608 | 0/8 |
| Regular user | `account/favorites` | 1,109 | 1,131 | 1,435 | 0/20 | 1,124 | 0/8 |
| Regular user | `account/workouts` | 1,000 | 1,011 | 1,139 | 0/20 | 1,025 | 0/8 |
| Regular user | `account/water-reminders` | 1,133 | 1,118 | 1,229 | 0/20 | 1,125 | 0/8 |
| Regular user | `account/notification-preferences` | 884 | 894 | 952 | 0/20 | 922 | 0/8 |
| Regular user | `account/subscription` | 1,235 | 1,243 | 1,409 | 1/20 | 1,229 | 0/8 |
| Regular user | `account/dietitian-directory` | 1,870 | 1,861 | 2,663 | 2/20 | 1,847 | 1/8 |
| Dietitian | `account/payments` | 962 | 970 | 1,101 | 0/20 | 930 | 0/8 |
| Dietitian | `account/dietitian/appointments` | 1,610 | 1,698 | 1,853 | 0/20 | 1,657 | 0/8 |
| Dietitian | `account/clients` | 1,358 | 1,392 | 1,546 | 1/20 | 1,400 | 0/8 |
| Dietitian | `account/availability` | 1,350 | 1,402 | 1,757 | 1/20 | 1,435 | 0/8 |
| Dietitian | `account/consultation-price` | 999 | 1,057 | 1,147 | 0/20 | 1,044 | 0/8 |
| Clinic administrator | `account/payments` | 770 | 774 | 855 | 0/20 | 755 | 0/8 |
| Clinic administrator | `clinic-admin/clinics` | 756 | 752 | 807 | 0/20 | 790 | 0/8 |
| Clinic administrator | `clinic-admin/clinics/{clinic}` | 992 | 987 | 1,026 | 0/20 | 1,020 | 0/8 |
| Clinic administrator | `clinic-admin/clinics/{clinic}/statistics` | 644 | 653 | 734 | 0/20 | 683 | 0/8 |
| Clinic administrator | `clinic-admin/clinics/{clinic}/appointments` | 1,231 | 1,225 | 1,335 | 0/20 | 1,220 | 0/8 |
| Clinic administrator | `clinic-admin/clinics/{clinic}/dietitians` | 1,120 | 1,124 | 1,494 | 0/20 | 1,127 | 0/8 |
| Clinic administrator | `clinic-admin/clinics/{clinic}/availability` | 1,235 | 1,236 | 1,328 | 0/20 | 1,228 | 0/8 |

### Limits

- **The first call of each endpoint is not in these figures.** Before the 6-at-a-time runs, 23 of the 26 first calls took more than 2 s (up to 7.0 s), soon after the new version started. Before the 1-at-a-time runs it was 4 of 26. With first calls counted, the shares are 94.7% (517 of 546) and 97.9% (229 of 234). So right after a restart the app is slower.
- The dietitian directory is the closest to the limit: median about 1.85 s, 3 of 28 calls over 2 s.
- Not measured: saving actions, administrator pages, weekly reports (needs a paid plan), bookable times. The phone was checked by hand only, see below.
- One evening, one internet connection, demo accounts with little data.

### Phone check (2026-12-26)

Maria was asked to open the app on a phone against the API in Azure with the regular user demo account: Home, profile, progress, appointments, dietitians and payment history, about 2 seconds or less each on the second visit, then save a small entry and find it again after reopening the app. **Her answer: "All worked".** This is her observation without a stopwatch; no times per screen, phone model or saved entry were recorded.

### Status

NFR-002 stays **IT**. The measured read requests meet the target and the phone check raised no problem. Moving to CV needs the owner's decision about the parts that were not measured.

## 15. Dietitian pages and slow start (2026-12-26)

Approved by Maria after section 14, to go beyond the target. Uploaded to Azure and measured the same day: section 16.

| Change | Files |
|---|---|
| Directory, list and both profiles read the role and all public rows in one message; names and booked times are then read at the same time | `DietitianDirectoryService.cs`, `DietitianBrowseService.cs`, `AvailabilityEligibility.cs` (new method only), `DietitianNameSource.cs` |
| The API prepares sign-in keys, 4 database connections and 3 screens once at start. It only reads, as a user that does not exist, and only in `Fr060Isolated` | `Data/StartupWarmUp.cs`, one registration in `Program.cs` |
| The upload package contains prepared machine code (ReadyToRun) | Publish option only |

**Trips, counted on a temporary local PostgreSQL 17,** without the account check (2 more):

| | Before | Now |
|---|---|---|
| Directory list and profile | 10 + 2, one after another | 5, with the 2 for booked times running at the same time |
| Dietitian list and profile | 8 + 2, one after another | 4, with the 2 for booked times running at the same time |

**Tests:** old and new code gave identical answers in 160 of 160 comparisons (30 synthetic dietitians, filters, profiles, refused callers). `SessionBatchDisposablePostgresTests` 9 of 9. Backend without a database: 2,608 (3 new); one failed at first because it lists all background jobs, was extended for the warm-up, which has no timer, and passes. The temporary database was deleted.

## 16. Fifth live measurement: dietitian pages faster, more variation (2026-12-26)

Run by Maria, about 4 minutes after the restart with commit `9127938`. Same method and number of calls as in section 14.

| Run | Section 14 | Now | Target |
|---|---|---|---|
| 6 at a time | 514 of 520 (98.8%) | **498 of 520 (95.8%)** | 95% |
| 1 at a time | 207 of 208 (99.5%) | **199 of 208 (95.7%)** | 95% |
| 6 at a time, with first calls | 94.7% | 93.0% (508 of 546) | |
| 1 at a time, with first calls | 97.9% | 90.2% (211 of 234) | |

**The target is still met without first calls, but only just.**

| Median (p95) in milliseconds, 6 at a time | Section 14 | Now |
|---|---|---|
| Dietitian directory | 1,861 (2,663) | **1,018 (1,544)** |
| Dietitian list | 1,635 (1,958) | **1,025 (1,531)** |
| Dietitian account: appointments | 1,698 (1,853) | 1,945 (3,153) |
| Dietitian account: availability | 1,402 (1,757) | 1,536 (2,071) |

- **The two changed pages are clearly faster.** None of their 56 calls was over 2 s; in section 14 it was 4 of 56.
- **The dietitian account was slower:** 83 of 100 and 33 of 40 calls within 2 s. It caused 24 of the 31 slow calls. The code of its pages did not change between the two versions.
- First calls before the 6-at-a-time run: at most 4.5 s instead of 7.0 s, 16 of 26 over 2 s instead of 23. Before the 1-at-a-time run they were worse: 14 of 26 instead of 4, up to 9.5 s. **So an improvement of first calls is not shown.** The warm-up itself finished without a failed step.
- **Possible cause: an unsteady connection.** Afterwards, 59 calls of `/health`, which uses no database and no sign-in, took 205 ms at the median but up to 1,228 ms; 5 took more than twice the median. This was measured later, so it does not prove what happened during the run.

The repeat of the dietitian account is in section 17.

## 17. Dietitian account measured again, with a connection check (2026-12-26)

Run by Maria, the dietitian account only, twice, with 30 `/health` calls before and after each part. First calls are not counted.

| Calls within 2 s | Section 16 | Repeat 1 | Repeat 2 | All three |
|---|---|---|---|---|
| 6 at a time | 83 of 100 | 96 of 100 | 83 of 100 | **262 of 300 (87.3%)** |
| 1 at a time | 33 of 40 | 37 of 40 | 32 of 40 | **102 of 120 (85.0%)** |

**The dietitian account on its own does not meet 95%.** The 95.8% and 95.7% in section 16 are for all accounts together.

- **Appointments is the slowest page:** median 1.8 to 2.0 s in the repeats, 17 of 56 calls over 2 s. It is so close to the limit that a small delay makes it slow. Availability is next: median 1.4 to 1.9 s, 10 of 56 over 2 s.
- **Short delays are real, but where they start is not proven.** `/health` had a steady median of 205 ms, yet between 1 and 7 of every 30 calls took over twice that, up to 3.3 s. In a later check, 200 pings each to the router and to the internet lost nothing and took at most 45 ms, while 4 of 120 `/health` calls were still slow (up to 1.0 s). So the home Wi-Fi did not look like the cause at that moment.
- **What the code can change:** both pages read their data one query after the other (role, appointments or times, dietitian, clinic, and more), and each trip to the database takes about 0.1 s. Sending these together, as done for the dietitian pages in section 15, would leave room for such delays. Done in section 18.

## 18. Dietitian account: Appointments and Availability (2026-12-26)

Approved by Maria after section 17. Uploaded to Azure and measured the same day: section 19.

Each page now reads everything it needs in one message instead of one query after the other. Trips on a temporary local PostgreSQL 17, without the account check (2 more):

| Page | Before | Now | Files |
|---|---|---|---|
| Dietitian's appointments | 8, plus 2 for deposit outcomes when an appointment was cancelled or moved | 3, plus the same 2 | `AppointmentBookingService.cs` |
| Dietitian's available times | 8 | 3 | `DietitianAvailabilityService.cs`, `AvailabilityEligibility.cs` (its query is now also available on its own) |

The rules and answers are the same: same login and row-level security, no payment records for dietitians, only verified dietitians see the Availability page. Saving is unchanged. The user's own appointment list still makes 9 trips.

**Tests:** old and new code gave identical answers in 300 of 300 comparisons (20 synthetic dietitians, all statuses, moved and cancelled appointments, filters, refused callers, with names hidden and visible). `SessionBatchDisposablePostgresTests` 10 of 10 (1 new). Backend without a database: 2,608 of 2,608. The temporary database was deleted.

## 19. Sixth live measurement: target met for every account (2026-12-26)

Run by Maria with commit `ca3ae81`, starting a few minutes after the restart. Same method and number of calls as in section 16, with 30 `/health` calls before each part.

| Calls within 2 s | Section 16 | Now | With first calls, now |
|---|---|---|---|
| All accounts, 6 at a time | 95.8% | **519 of 520 (99.8%)** | 532 of 546 (97.4%) |
| All accounts, 1 at a time | 95.7% | **206 of 208 (99.0%)** | 230 of 234 (98.3%) |
| Dietitian account, 6 at a time | 83 of 100 | **99 of 100** | 102 of 105 |
| Dietitian account, 1 at a time | 33 of 40 | **38 of 40 (95.0%)** | 43 of 45 |
| User and clinic administrator accounts | 581 of 588 | **588 of 588** | 617 of 630 |

**All accounts together also meet 95% with first calls counted.** That was not so in sections 14 (94.7% at 6 at a time) and 16. No call failed.

| Median (p95) in milliseconds, 6 at a time | Section 16 | Now |
|---|---|---|
| Dietitian's appointments | 1,945 (3,153) | **1,015 (1,156)** |
| Dietitian's available times | 1,536 (2,071) | **768 (946)** |

- **The two changed pages:** none of their 56 calls was over 2 s; in section 16 it was 18 of 56.
- The 3 slow calls were on pages that did not change: 1 on the client list and 2 on the consultation price (up to 4.4 s).
- The slowest pages now are the profile, the latest assessment and the user's appointments: medians of about 1.5 s, no call over 2 s.
- The connection was steadier than in section 17: at most 2 of 30 `/health` calls took over twice the median. So part of the improvement on the unchanged pages comes from that, not from the code.

### Limits

- Slow first calls still happen after a restart: 13 of the 26 first calls before the 6-at-a-time runs took over 2 s, up to 4.1 s.
- The dietitian account at 1 at a time is exactly at 95%, with only 40 calls.
- Not measured: saving actions, administrator pages, weekly reports (needs a paid plan), bookable times, app screens on a phone.
- One evening, one internet connection, demo accounts with little data.

### Status

**NFR-002 moved from IT to CV on 2026-12-26, approved by Maria Moussallem (project owner).** The measured read requests meet the target. Accepted as not measured: saving actions, administrator pages, weekly reports, bookable times and app screen times on a phone. The other limits above still apply.

## 20. Home page (2026-12-26)

Approved by Maria. The status stays CV. Uploaded to Azure and measured on the virtual phone the same evening.

**Why Home was slow:** the app first loaded the account summary, and only then the meal plan, readiness, planning review and Premium status. After 45 seconds it also loaded the summary twice. On the server each of these answers read the database one query after the other.

**App (`src/app/home.js`):** all five requests now start together, and the summary is loaded once. If a refresh fails, the Home that is already shown stays. A dietitian or clinic administrator, once recognized, sends only the first request.

**Server:** each answer reads what it needs in one or a few messages. Trips on a temporary local PostgreSQL 17, without the account check:

| Answer | Before | Now | Files |
|---|---|---|---|
| Account summary | 25 to 26 | 4 | `SyncService.cs`, `ProfileService.cs` |
| Nutrition readiness | 10 to 11 | 3 | `NutritionAssessmentService.cs`, `MealPlanExpiry.cs` |
| Current meal plan | 23 to 24 | 5 | `MealPlanService.cs`, `HomeCookingService.cs` |
| Planning review | 10 to 11 | 5 to 6 | `AdaptiveMealPlanService.cs` |

`PlanAccess.cs` (Free or Premium rules) now makes 1 trip instead of 3 or 4. Every feature that checks the plan uses it; progress analytics went from 7 or 8 trips to 5. An older plan without water rows (11 trips) and a plan that has just ended (18) still need more, once.

**Same answers:** old and new code gave identical answers in 224 of 224 comparisons (28 synthetic accounts of 14 kinds, each asked twice, through the real login and row-level security). No migration or SQL change.

**Tests:** backend without a database 2,642 of 2,642; `SessionBatchDisposablePostgresTests` 11 of 11 (1 new); app 942 of 950 (1 new, the same 8 old failures). The temporary database was deleted.

**Home on the virtual Android phone (Android 17, Expo Go in development mode, demo account):**

| | Load times |
|---|---|
| Before | 5.2 to 11.0 s |
| New app, old server | 3.4 to 7.5 s |
| New app, new server, at least 47 s between visits (nothing reused from the app's 45 s cache) | **1.2, 3.0, 1.5 and 1.2 s** |
| New app, new server, visits about 10 s apart (part comes from that cache) | 3.3 s the first time, then 1.05 to 1.13 s, five times |

Limits: a large download ran during most measurements in the first two rows and made them slower, so part of the difference comes from the connection. It was paused for the last two rows. One Home load right after the app was restarted took 10.7 s, around the time the download was started again. Only a few loads, one account, one evening. On her iPhone, Maria reported that Home is faster (2026-12-26); the one load logged there took 1.8 s, against 5.2 to 7.9 s before.
