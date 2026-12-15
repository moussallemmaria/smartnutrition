# FR-074 Clinic Statistics and Financial Information

**Status: CV (Complete and verified) for the approved isolated university-project prototype scope, 2026-12-16.** Previously **P**.

A clinic administrator can open on-screen, read-only statistics and financial information for one clinic they manage:
- appointment counts by status;
- per-dietitian counts, with former dietitians marked;
- distinct clients;
- booked consultation value;
- deposit totals by currency and status, for a selected period.

Evidence:
- automated tests;
- the isolated PostgreSQL verification;
- iPhone checks confirmed by the user;
- a final read-only database verification.

FR-075 (Platform Clinic Fee) is separate and unchanged (**M**).

## SRS requirement (original wording, SRS v0.2, 2026-12-12)

| Field | SRS text |
|---|---|
| Requirement ID | FR-074 |
| Title | Clinic Statistics and Financial Information |
| User-Level Requirement | The clinic administrator shall be able to view clinic statistics and financial information. |
| System-Level Requirement | The system shall provide authorized clinic administrators with clinic-level statistics, appointment information, and applicable financial information. |
| Primary User(s) | Clinic Administrator |
| Priority | Must |
| Acceptance Criteria | The clinic administrator can access the permitted clinic statistics and financial records. |

Related SRS text:
- **UC-08 Manage Clinic**, main flow: "Administrator views statistics." and "Administrator views financial information." The traceability table maps FR-074 to UC-08; its test case is "[To be completed]".
- **FR-071** lists "statistics, reports, and clinic financial information" among the clinic administrator's management functions.
- **BR-018:** one consultation price for online and in-person consultations.
- **BR-019:** an eligible appointment needs a 50% deposit before confirmation.
- **BR-023:** clinics are responsible for the applicable monthly platform fee (FR-075).
- **Approved addendum** (`Docs/requirements/business-rules-addendum-fr065.md`):
  - BR-034: a deposit is non-refundable when the user cancels.
  - BR-036: a dietitian cancellation records the deposit as Refunded.
  - BR-060: late, duplicate or wrong-amount payments become RefundPending, then Reversed.
- **NFRs:** NFR-002 (performance, 2 s), NFR-004 (role-based authorization), NFR-005 (privacy), NFR-006 (data integrity).

The SRS defines no preconditions, postconditions, flows, metrics, formulas or periods for FR-074. Every specific rule below comes from the approved project-team decisions, not from the SRS.

## Approved business rules (project decisions, approved 2026-12-15)

All 13 rules were **explicitly approved** by the project owner on 2026-12-15, exactly as proposed in the FR-074 investigation. They are **not in the SRS**, and SRS v0.2 has not been edited. IDs continue after BR-063 (FR-069).

| ID | Decision | Approved rule |
|---|---|---|
| BR-064 | 1. Statistics | Appointment counts by status, per-dietitian appointment counts, distinct client count and deposit totals. |
| BR-065 | 2. Reporting periods | Current month by default, previous months, custom date range and all-time. Use `Asia/Beirut` for calendar boundaries. |
| BR-066 | 3. Date basis | Use appointment `StartsAt` for appointment statistics and associated financial totals. Clearly explain that financial totals relate to appointments scheduled in the selected period, not necessarily payments received during that period. |
| BR-067 | 4. Completed appointments | Do not infer completion. Show past Booked appointments separately as "Past Booked — completion not confirmed". |
| BR-068 | 5. Payment treatment | **Succeeded:** received deposits, including deposits retained after user cancellation. **Refunded:** show separately. **RefundPending:** show separately as being returned. **Reversed:** exclude from received totals. **Failed and Pending:** exclude from received totals. |
| BR-069 | 6. Consultation value | Show the full consultation price from the appointment snapshot, labelled "Booked Consultation Value — Not Amount Collected". Only count Booked appointments. |
| BR-070 | 7. Test payments | Include Simulated and IsolatedTest payments, clearly labelled "TEST PAYMENTS — NO MONEY MOVED". |
| BR-071 | 8. Currencies | USD and LBP totals must remain separate. No conversion or combining. |
| BR-072 | 9. Former dietitians | Include them in historical statistics and mark them as Former. |
| BR-073 | 10. Multiple clinics | Display statistics for one selected clinic at a time. Never combine different clinics into one total. |
| BR-074 | 11. Reports | On-screen statistics only. CSV and PDF exports are outside the initial FR-074 scope. |
| BR-075 | 12. Platform fees | Exclude platform fees entirely from FR-074. They belong to FR-075. |
| BR-076 | 13. Rescheduled appointments | Count the original under Rescheduled, but do not double-count consultation value or deposits. Attribute the deposit to the replacement appointment and count each client only once. |

### How the approved rules apply to stored data (technical notes, not additional rules)

These notes explain how the approved rules map onto the existing records. They add no business rule. Anything not covered here needs a new approval.

- **Which appointments count:** appointments whose stored `Appointments.ClinicID` is the selected clinic (FR-073 attribution `Booking`). Unresolved appointments (the 29 created before FR-073, `ClinicID` NULL) and Independent appointments belong to no clinic. They are not counted and not mentioned, consistent with FR-073.
- **Appointment statuses:** `PendingDeposit`, `Booked`, `Cancelled`, `Completed`, `Rescheduled`.
  - Under BR-067, a Booked appointment that has already started is reported as "Past Booked — completion not confirmed" and is not called Completed.
  - No code path currently sets `Completed`, so that count is expected to be 0 unless the status is set by a later feature.
- **Deposits:** `Payments` rows with purpose `AppointmentDeposit`, joined to the counted appointments by `AppointmentID`, using the stored `Amount` and `Currency`.
  - A reschedule moves the deposit to the replacement appointment (`AppointmentBookingService`). The deposit is therefore counted once, with the replacement (BR-076).
  - The `Rescheduled` original carries no deposit and no consultation value.
  - A deposit is counted in the period of the start time of the appointment it is attached to (BR-066).
- **Consultation value (BR-069):** the sum of `ConsultationPriceSnapshot` for Booked appointments, in each appointment's `ConsultationCurrency`. It is never taken from the dietitian's current price. The remaining 50% of a consultation is never recorded by the app, so it is never shown as collected.
- **Currencies (BR-071):** totals are grouped by the stored currency code. Each currency has its own total; there is no conversion and no combined figure.
- **Distinct clients (BR-064, BR-076):** the number of distinct `UserID` values among the counted appointments in the period, so a client with an original and a replacement is counted once. Only the number is returned. No names, emails or health data are part of the statistics.
- **Former dietitians (BR-072):** a dietitian whose appointment is stored for the clinic but who is no longer in it (`Dietitians.ClinicID` differs) is listed and marked Former.
- **Calendar boundaries (BR-065):** month and custom-range boundaries are computed in `Asia/Beirut` and converted to UTC for the query.
- **Fees (BR-075):** `ClinicPlatformFees` and payments with purpose `ClinicPlatformFee` are not read by FR-074.

## Dependencies

| FR | Dependency |
|---|---|
| FR-070 Payment History and Receipts | Same clinic payment scope (deposits of appointments whose stored `ClinicID` is the clinic) and the same test-payment providers (`Simulated`, `IsolatedTest`). The individual records stay on the FR-070 Payments screen; FR-074 totals must match the sum of those records for the same clinic and period. |
| FR-071 Clinic Management | Clinic administrator role and clinic ownership checks (`ClinicManagementService`), the dashboard and its FR-074 tile (enabled by FR-074; it opens `/clinic/statistics`), and the clinic switcher used for one clinic at a time (BR-073). |
| FR-072 Dietitian Management Within Clinic | Membership changes create former dietitians, whose historical statistics stay with the clinic (BR-072). |
| FR-073 Clinic Appointments and Availability | Stored appointment ownership and attribution (`Appointments.ClinicID`, `ClinicAttribution`), Unresolved handling, former-dietitian marking, and reschedules that keep ownership and move the deposit. FR-074 depends on the FR-073 schema being applied to the database (the isolated project only, today). |
| FR-075 Platform Clinic Fee | Not a dependency. Separate, unchanged and still **M**. FR-074 excludes platform fees entirely (BR-075). |

## Scope

- **In scope:** an on-screen, read-only statistics and financial summary for one selected clinic, for the clinic administrator who manages it.
- **Out of scope:**
  - CSV and PDF exports (BR-074);
  - platform fees (BR-075, FR-075);
  - any inference of completion (BR-067);
  - any attribution of Unresolved appointments;
  - currency conversion (BR-071);
  - changes to payment or appointment records.

## Approved clarifications (2026-12-15)

These were approved by the project owner with the implementation authorization. They refine BR-065 and BR-064 and add no new rule.

- **Future months:** a month after the current `Asia/Beirut` month is rejected (HTTP 400).
- **Range limits:** months and custom ranges must lie between 2000-01-01 and 2100-12-31. Both days of a custom range are included, and the end may not be before the start.
- **Conflicting parameters:** combining parameters that do not belong together (for example `period=all` with `month`, or `period=month` with `from`) is rejected with HTTP 400, naming the field.
- **Deleted clients:** their appointments are still counted, but they are not counted as clients (no client account remains).
- **Time zone:** if `Asia/Beirut` is not available on the server, the endpoint answers HTTP 503. There is no fallback to another zone.
- **Internals:** query helpers stay `internal`. Tests reach them through `InternalsVisibleTo` for `SmartNutrition.Tests` only (`SmartNutrition.csproj`).

## Implementation

**Backend (read-only, no schema, migration, RLS or configuration change)**
- `GET api/clinic-admin/clinics/{clinicId}/statistics?period=month[&month=yyyy-MM] | range&from=yyyy-MM-dd&to=yyyy-MM-dd | all` (`Controllers/ClinicStatisticsController.cs`):
  - `[Authorize]`, `Cache-Control: no-store`, GET only;
  - 200; 400 (field errors); 401; 403 (not a clinic administrator); 404 (clinic not managed by the caller, or not found);
  - 503 with `Retry-After` (trusted database or time zone unavailable).
- `Clinics/ClinicStatisticsService.cs` resolves the period in `Asia/Beirut`:
  - a day starts at its first existing local time, so daylight-saving changes are handled;
  - everything is read in **one query** through the trusted database.
- That query joins four kinds of row with `UNION ALL`:
  - an access row (the caller's stored role, and the clinic name only when the caller manages the clinic);
  - appointment groups (dietitian, status, past/upcoming, consultation currency, client account: count and summed price snapshot);
  - deposit groups (currency, status, test provider: count and summed amount);
  - dietitian rows (name, current membership).
- The appointment, deposit and dietitian rows carry an ownership condition: the caller must be a stored ClinicAdmin who is the clinic's `ManagerUserID`. For anyone else, only the access row leaves the database. The service checks the access row again.
- Counted appointments: the clinic's stored `ClinicID` with attribution `Booking` (FR-073), starting inside the period.
- Deposits: purpose `AppointmentDeposit`, attached to counted appointments. Platform fees are never read.
- Distinct clients, overall and per dietitian, are worked out from the grouped client keys.
- The approved labels and the `includesTestPayments` flag are part of the response.
- DTOs: `Models/Clinics/ClinicStatisticsDtos.cs`. Registration: one line in `Program.cs`.
- The response has no client names, emails, user ids or appointment ids.

**Frontend**
- The dashboard tile "Statistics & finances" is enabled (`src/lib/clinicAdminUi.js`, `CLINIC_SECTIONS`). The clinic Profile has a "Clinic statistics" link (`src/app/profile/index.js`).
- `src/app/clinic/statistics.js` shows:
  - period choices: Month (opens on the current month, with earlier/later month steps; no future month), Custom range (two `YYYY-MM-DD` fields checked before sending) and All time;
  - the selected period, the Beirut calendar note, the date-basis note and the scope note;
  - the test-payment notice, only when the server reports test payments;
  - appointment counts, including "Past Booked — completion not confirmed", and distinct clients;
  - dietitians, with Former marked;
  - one card per currency, with an unexpected-currency note when needed;
  - a link to the FR-070 Payments screen;
  - loading, empty, error/retry and no-clinic states.
- Figures are cleared before each load and late responses are dropped. A response for a different clinic is refused, both in the API client and on the screen.
- Display helpers: `pickClinicStatistics`, `statisticsQuery`, `shiftMonth`, `validateStatisticsRange`, `statisticsPeriodTitle`, `appointmentStatusRows`, `dietitianStatisticsRow`, `currencyCard`, `describeStatisticsState`.
  - They accept only complete payloads and never add, convert or recompute a figure.
  - Amounts use the shared `moneyLabel` formatter, so they look the same as on FR-070.
- API client: `getClinicStatistics` (`src/api/clinicAdmin.js`). It sends no user id.

**Performance (NFR-002, 2-second target, not relaxed)**
- The first version used 6 queries and took a median of 3.7 s against the isolated project. The database executes the work in under 1 ms; the time was network round trips to the pooler (about 390 ms each from the test machine).
- The service now makes one query: about 3 round trips with BEGIN and COMMIT.
- Measured over HTTP against the isolated project on 2026-12-15, 60 calls:
  - current month: median 960 ms, p95 1,587 ms, max 1,842 ms;
  - all time: median 907 ms, p95 1,405 ms, max 1,667 ms;
  - **none over 2 s**.
- The query count stays at one whatever the number of appointments (test with 13 and 73 appointments).

## Testing

**Automated (2026-12-16)**
- Backend: 1,553 / 1,553. `SmartNutrition.Tests/ClinicStatisticsTests.cs`, 40 cases, with `ClinicStatisticsWorld.cs` covers:
  - periods and Beirut boundaries;
  - every invalid-period case;
  - status counts, Past Booked and Completed;
  - deleted clients;
  - former dietitians, and current dietitians with no appointments;
  - reschedules (no double value or deposit);
  - deposit statuses;
  - consultation value from snapshots;
  - USD, LBP and unexpected currencies kept separate;
  - test payments;
  - exclusion of Unresolved, Independent and other clinics' appointments, and of platform fees;
  - reconciliation with the FR-070 `PaymentHistoryService` records;
  - no personal data in the response;
  - nothing written;
  - authorization (user, dietitian, platform admin, other clinic administrator, unknown account) and the database-side gating;
  - endpoint status codes (401/403/404/400/405/503);
  - constant query count;
  - offline PostgreSQL translation (`UNION ALL`, `GROUP BY`, `EXISTS`, no `ClinicPlatformFees`, no `Email`).
- Frontend: 644 / 644, including 7 FR-074 tests in `src/lib/clinicAdminUi.test.js` and the updated tile test.
- API build: 0 warnings, 0 errors. Android, iOS and Web exports succeeded (outside the repository), and each bundle contains the statistics screen. `git diff --check` is clean.

**Isolated PostgreSQL (2026-12-15 and 2026-12-16, project `oyfkgluxjnflnppkijyb` only)**
- Hand-written SQL was compared with the endpoint:
  - day boundaries were computed by PostgreSQL's own `Asia/Beirut` zone;
  - the SQL ran in READ ONLY transactions ending in ROLLBACK;
  - 2026-12-15: the HTTP API, signed in as the demo accounts and signed out afterwards, matched for 9 periods;
  - 2026-12-16: the real `ClinicStatisticsService`, run through the trusted login in READ ONLY transactions that were always rolled back (no sign-in), matched for 11 periods, with one statement per request.
- Access: dietitian, former dietitian and regular user were Forbidden (HTTP 403); an unknown clinic was NotFound (HTTP 404); no token gave HTTP 401.

**iPhone (Expo Go, isolated environment, Clinic Administrator "FR060 Demo Clinic Manager")**

All 17 checks passed, as confirmed by the user on 2026-12-16:
1. the tile opens Statistics;
2. the current month is the default;
3. previous month;
4. custom range;
5. all time;
6. Beirut boundaries;
7. appointment counts match the database;
8. distinct clients;
9. former dietitians;
10. consultation value is distinguished from money collected;
11. financial totals and currencies;
12. refund and status displays;
13. the test-payment notice;
14. the Payments link;
15. empty and error states;
16. unauthorized users are blocked;
17. no FR-070/071/072/073 regressions.

## Final read-only database verification (2026-12-16)

The comparison used independent SQL and the real service on PostgreSQL, in READ ONLY transactions with explicit ROLLBACK. There were no mutations, schema changes, SQL scripts, test data, configuration changes or restarts.

| Check | Result | Evidence |
|---|---|---|
| December 2026 figures shown on the iPhone | PASS | SQL = endpoint: 4 appointments; Upcoming Booked 2; Cancelled 1; Rescheduled 1; distinct clients 1; demo dietitian 3; former synthetic dietitian 1 (marked Former) |
| Booked Consultation Value | PASS | 110.00 USD from 2 Booked appointments (SQL and endpoint) |
| Received deposits | PASS | 75.00 USD across 3 Succeeded deposits (SQL and endpoint) |
| Refunded, RefundPending | PASS | 0 in SQL and endpoint |
| Reversed, Failed, Pending | PASS | Counts 0; only Succeeded deposits exist |
| Default period | PASS | `month` 2026-12, `Asia/Beirut` |
| November 2026 | PASS | Empty, bounds 2026-10-31 22:00Z to 2026-11-30 22:00Z |
| 28 December range | PASS | 1 Upcoming Booked, 55.00 USD value, 27.50 USD received |
| All time | PASS | Same figures as December (4 appointments) |
| 17 December (Beirut) | PASS | Cancellation at 22:00 Beirut (20:00 UTC) included; 20.00 USD received |
| 18 December (Beirut) | PASS | Empty |
| Inclusive range 17–18 December | PASS | Both days included (bounds 16 Dec 22:00Z to 18 Dec 22:00Z) |
| Endpoint = independent SQL | PASS | 11 periods (2026-12-16; 9 over HTTP on 2026-12-15), every count, client, dietitian and currency figure, and the bounds |
| Deposits counted once | PASS | 3 joined rows = 3 distinct payments = endpoint count |
| Rescheduled original | PASS | Status Rescheduled, no payment attached; its 55.00 snapshot is excluded from value; the deposit `d6266c7c…` is on the replacement `c1c961c5…` |
| Cancelled appointment's kept deposit | PASS | Succeeded 20.00 (IsolatedTest) is included in Received |
| Former dietitian attribution | PASS | Their appointment keeps the clinic's `ClinicID` and `Booking` attribution, with no current membership |
| Unresolved and Independent excluded | PASS | Database: Booking 4, Unresolved 29 (no Independent rows exist); endpoint all-time total 4 |
| No client personal information | PASS | 6 client name and email values checked across 12 responses: none present; no `@`; no user id field |
| Ownership authorization | PASS | Manager Ok; dietitian, former dietitian and regular user Forbidden; unknown clinic NotFound; no token 401 |
| Query count and latency | PASS | 1 statement per request; HTTP latency in the Performance section above (all under 2 s) |
| Database unchanged | PASS | Row counts of all 70 public tables, content hashes of Appointments, Payments, Users, Dietitians, Clinics, ClinicPlatformFees and DietitianAvailability, and the auth session count (38) are identical before and after |
| Platform fees excluded | NOT VERIFIED on PostgreSQL | No fee records exist (ClinicPlatformFees 0, no non-deposit payments). Covered by automated tests and the offline SQL translation check |
| USD, LBP and unexpected currencies kept separate | NOT VERIFIED on PostgreSQL | The isolated database holds USD only. Covered by automated tests |

## Limitations

- **USD only on PostgreSQL:**
  - LBP, unexpected-currency, Refunded, RefundPending, Reversed, Failed and Pending deposit records do not exist in the isolated database. Platform-fee records do not exist either.
  - Those cases are verified by automated tests only, not on real PostgreSQL data or on the phone.
- **Clinic records only:**
  - Only appointments attributed to a clinic at booking are counted.
  - The 29 appointments created before FR-073 stay Unresolved, by approved decision, and are not in any clinic's statistics.
  - No Independent appointment exists in the isolated database.
- **Not verified on real data:**
  - The cross-clinic case for a second clinic administrator has no real counterpart, because the isolated project has one clinic and one clinic administrator. It is covered by automated tests.
  - The platform Admin actor is NOT TESTED on the phone (no Admin account); its 403 is covered by automated tests.
- **Measurement:** latency was measured from the development machine to the isolated project's pooler. Production placement may differ.
- **Scope:**
  - on-screen only (no CSV or PDF, BR-074);
  - no currency conversion (BR-071);
  - completion is never inferred (BR-067).
- **Projects:** isolated project only. The shared and production projects were not used.

## Status history

- 2026-12-15: FR-074 business rules BR-064 to BR-076 approved. Status stays **P**. No code, test, database or configuration change.
- 2026-12-15: Backend, frontend, automated tests and isolated PostgreSQL verification completed. Endpoint reduced to one query to meet NFR-002. Status stays **P** pending the iPhone checks.
- 2026-12-16: All 17 iPhone checks passed (user-confirmed). The final read-only database verification passed (2 items NOT VERIFIED on PostgreSQL for lack of records, covered by automated tests). FR-074 moved **P → CV** for the approved isolated university-project prototype scope.
