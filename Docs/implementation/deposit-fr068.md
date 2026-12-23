# FR-068 Deposit

**Status:** Complete and verified (CV), 2026-12-13. Automated tests pass; the companion SQL script was applied to the isolated project `oyfkgluxjnflnppkijyb` only (existing appointments and payments verified unchanged by fingerprint); the rollback-only PostgreSQL check passed 5/5; manual phone verification was completed by the project team. The script has **not** been applied to the shared project (Pending Approval).

**SRS (v0.2):** The user shall pay a deposit before an appointment is confirmed. The system shall require payment of 50% of the consultation price as a deposit for eligible appointments before confirming the booking. **Acceptance:** an appointment is not confirmed until the required 50% deposit is successfully recorded. Primary user: Regular User. Priority: Must. (BR-019, UC-07.)

**Business rules:** BR-050–BR-054, approved 2026-12-13, in [`Docs/requirements/business-rules-addendum-fr065.md`](../requirements/business-rules-addendum-fr065.md) (not yet in the SRS).

**Out of scope:** real Card/Whish/OMT charging (FR-069), payment history and receipts (FR-070), and the remaining 50% of the fee (unspecified).

## What already existed (FR-063/065/067)

- Booking creates a `PendingDeposit` appointment with a frozen price, currency and `RequiredDepositAmount` (= ROUND(price × 0.5, 2), a generated column).
- `POST /api/account/appointments/{id}/deposit` records one `Succeeded` `AppointmentDeposit` (Provider `IsolatedTest`) and sets `Booked`, in one trusted transaction, only in the isolated environment.
- Database rules (verified read-only on the isolated project 2026-12-13): `booked_requires_matching_deposit`, `deposit_amount_mismatch`, `deposit_already_settled`, `payment_writes_require_trusted_backend`, `UX_Payments_OneSucceededDeposit`, `EX_Appointments_Dietitian_NoOverlap`, price immutability.

## What FR-068 adds

**The gap closed:** an unpaid booking used to hold its slot until the appointment started (there was no booking timestamp, and the "30-minute" setting was effectively measured from the start time), and only the same user's next booking released it.

**Hold rule (BR-052):** a `PendingDeposit` hold ends at `LEAST(CreatedAt + 30 minutes, StartsAt)`. It is fixed (the `PendingDepositHoldMinutes` setting was removed) and implemented once in `Professional/AppointmentHold.cs`; the database trigger uses the same formula.

| Layer | Behaviour |
|---|---|
| Slot availability | An expired hold no longer blocks: bookable times, dietitian browse/directory and the dietitian's own availability all use `AppointmentHold.Blocks(now)`. |
| Booking | Before inserting, expired holds of **any** user on that time are cancelled (trusted, conditional update), because the database overlap constraint still sees them until then. The caller's own expired holds are released too. An expired hold is never replayed by FR-063 duplicate protection. |
| Background sweeper | `Professional/AppointmentHoldSweeper.cs`, every minute: one conditional `UPDATE … SET Status='Cancelled' WHERE PendingDeposit AND expired`. Needs `TrustedConnection`; logs a warning and stays off without it. |
| Payment | Locks the appointment row (`SELECT … FOR UPDATE`), then checks: still `PendingDeposit` and not expired. Expired → cancelled and refused ("This reservation expired because the deposit was not paid within 30 minutes. Book the time again."). Then the deposit row, then a guarded `PendingDeposit → Booked` update. |
| Database trigger | `CreatedAt := clock_timestamp()` on insert; `CreatedAt` immutable; `PendingDeposit → Booked` refused with `deposit_hold_expired` once `clock_timestamp() >= LEAST(CreatedAt + 30 min, StartsAt)`. `clock_timestamp()` (not `now()`) so a payment that waited for a lock is judged at the moment it confirms. |

Expired holds become `Cancelled` (no new status; the status check constraint is unchanged). The API adds `holdExpiresAt` and `holdExpired` to appointment responses.

**Concurrency**

| Race | Result |
|---|---|
| Payment vs sweeper / another user's booking | Row lock serialises them. Payment first → the sweep's `WHERE Status='PendingDeposit'` no longer matches, the other booking hits the overlap constraint. Sweep first → payment sees `Cancelled` and is refused; its deposit row is rolled back. |
| Two payments for one hold | Row lock, then the unique deposit index; the loser receives the confirmation (BR-053). |
| Payment at the deadline | The trigger decides with `clock_timestamp()`; the transaction either confirms within the hold or rolls back. |

**Test settlement only (BR-054):** outside the isolated environment the API refuses deposits with "Deposit payments are not available yet. Online payment has not been set up in this version of SmartNutrition." No real charging was added.

**App:** pay screen shows "Pay the deposit within N minutes (until HH:MM) to confirm", updated every 15 s; an expired hold shows the expiry message with **Book again**; the test-payment notice is in plain words; after payment the detail screen shows "Appointment confirmed. Your deposit of X was recorded as a test payment. No real money was charged."; the list shows the time left or "Reservation expired".

## Database change (strict deployment)

| Item | Detail |
|---|---|
| EF migration | `Migrations/20261213120000_AddAppointmentCreatedAt.cs` (+ model snapshot). `DatabaseMigrationRunner.TargetMigration` unchanged (pinned at `20261114105432_AddMealCatalogSeed`). |
| Companion script | `Scripts/ApplyAppointmentHoldTimestamp.sql` — idempotent, one transaction. |
| Column | `Appointments."CreatedAt" timestamptz NULL`, default `clock_timestamp()` set **after** the backfill (a volatile default on `ADD COLUMN` would stamp every existing row). |
| Existing rows | Only `PendingDeposit` rows get a fresh hold start; Booked, Cancelled, Rescheduled and Completed stay `NULL`. |
| Safety check | The script fingerprints every appointment's identity, time, status, price, currency and deposit, and every payment row, before and after; any difference aborts and rolls back. |

**The script must be applied to a database before deploying API code that reads `CreatedAt`.** Without it, appointment features fail on that database. It has not been applied anywhere yet. The shared/production project must not be changed without separate team approval.

## Files

- Backend: `Professional/AppointmentHold.cs` (new), `Professional/AppointmentHoldSweeper.cs` (new), `Professional/AppointmentBookingService.cs`, `Professional/AvailabilityEligibility.cs`, `Professional/DietitianAvailabilityService.cs`, `Professional/DietitianBrowseService.cs`, `Dietitians/DietitianDirectoryService.cs`, `Models/Professional/AppointmentBookingDtos.cs`, `Data/Entities/ProfessionalEntities.cs`, `Data/Model/ProfessionalModel.cs`, `Program.cs`, `appsettings.Fr060Isolated.example.json`.
- Database: `Migrations/20261213120000_AddAppointmentCreatedAt.cs`, `Migrations/ApplicationDbContextModelSnapshot.cs`, `Scripts/ApplyAppointmentHoldTimestamp.sql` (new), `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (pointer comment only).
- App: `src/lib/appointmentBookingUi.js`, `src/api/appointments.js`, `src/app/appointments/pay.js`, `src/app/appointments/[appointmentId].js`, `src/app/appointments/index.js`.
- Tests: `SmartNutrition.Tests/AppointmentBookingServiceTests.Fr068.cs` (new), `AppointmentBookingServiceTests.Idempotency.cs`, `AppointmentBookingServiceTests.cs`, `src/lib/appointmentBookingUi.test.js`.

## Automated tests (2026-12-13)

| Suite | Result |
|---|---|
| FR-068 backend tests (`AppointmentBookingServiceTests.Fr068.cs`) | 18 / 18 |
| Full .NET suite (excluding the live-database `FoodPhotoConfirmConcurrencyPostgres` test) | 1,080 / 1,080 |
| `src/lib/appointmentBookingUi.test.js` (4 new FR-068 tests) | 19 / 19 |
| Full JS suite (`npm test`) | 553 / 553 |
| Android bundle export | succeeded |

The in-memory provider has no row locks, triggers or transactions; races are reproduced with an interceptor, and the PostgreSQL behaviour is covered by the rollback-only check below.

**Changed existing test:** `Idempotency_rebooking_after_cancellation_…` previously expected an unpaid hold to be replayed 45 minutes later. Under BR-052 that hold has expired; the test now checks a replay at 20 minutes and a fresh booking at 45 minutes.

## Verification (2026-12-13)

1. Dry run on the isolated project (read-only): 15 appointments (no PendingDeposit), 10 payments, no `CreatedAt` column, FR-068 trigger rules absent, last migration `20261114105432_AddMealCatalogSeed`.
2. `Scripts/ApplyAppointmentHoldTimestamp.sql` applied to the isolated project in one transaction: 0 rows backfilled; appointment and payment fingerprints identical before and after; `CreatedAt` added (nullable, default `clock_timestamp()`); new trigger rules installed and all existing rules intact; migration history unchanged.
3. Rollback-only PostgreSQL check on the trusted login (always rolled back, database unchanged): insert ignores a client `CreatedAt`; `CreatedAt` is immutable; a deposit inside the hold confirms; an expired hold cannot be confirmed even when the transaction started before expiry (`deposit_hold_expired`); the sweep update releases an expired hold. 5/5 passed.
4. API restarted on the isolated environment with the FR-068 build; manual phone verification completed by the project team.

**Shared project:** not changed. Applying the companion script there is a separate, approval-gated step and must happen before this code runs against it.

## Known limitations

- Real payment charging is not implemented (FR-069). Deposits are test settlements in the isolated environment only.
- The app and database clocks are both used: the API decides with the server clock, the trigger with the database clock. A payment within a fraction of a second of the deadline can pass the API check and still be refused by the trigger ("This reservation expired…"); it is never confirmed late.
- Without `TrustedConnection`, other users' expired holds are released only when the sweeper can run; the slot is shown as free but booking it is refused until then.
