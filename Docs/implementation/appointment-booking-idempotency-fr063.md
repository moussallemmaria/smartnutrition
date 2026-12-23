# FR-063 Appointment Booking — duplicate-protection and deposit-screen correction

**Date:** 2026-12-12 (fix), 2026-12-13 (manual verification). Found during FR-067 manual testing.

**Scope:** a correction to the existing FR-063 booking flow only. After this correction the project team confirmed FR-063 complete; it is recorded as **CV** (2026-12-13) in [`fr-status-fr001-fr082.md`](fr-status-fr001-fr082.md).

**No EF migration. No SQL script. No database records changed.**

## Problem

A completely new booking after a dietitian price change (55 → 80 USD) showed **55 USD / 27.50 USD** on the deposit screen.

Root cause:
1. The booking screen sent a fixed duplicate-protection key per slot: `dietitianId:availabilityId:mode`.
2. The server derived a fixed appointment id from that key and returned **any** existing appointment with that id, whatever its status.
3. The chosen slot had been freed by an earlier reschedule. The key therefore matched the old **Rescheduled** appointment (55 USD), which was returned as if it were the new booking. No new appointment was created.
4. The pay screen showed the deposit form for any status except Booked, so it displayed the old appointment's price and deposit.

## Fix

**Server** — `Professional/AppointmentBookingService.cs` (`CreateAsync`, new `ResolveIdempotentTargetAsync`, `ReplayDuplicateAsync`, `ReplayAfterInsertRaceAsync`):
- A key is replayed only when it points at the same request still in progress: same user, same dietitian, status **PendingDeposit** or **Booked**.
- A key that points at a **Cancelled, Rescheduled or Completed** appointment is never replayed. The next id in a deterministic chain (derived from the old appointment's id) is used, so the new booking gets a fresh id and the **current** consultation price, while identical repeats of that new attempt still map to one id.
- A key that belongs to another user's appointment is still refused (409).
- Concurrent identical requests: still exactly one row (primary-key collision). A request that loses the race — at the slot re-check or at insert — now receives the winner's appointment instead of "That time is no longer available."

**App:**
- `src/app/appointments/book.js` — the key now includes a per-visit attempt id (`bookingIdempotencyKey`, `newBookingAttemptId` in `src/lib/appointmentBookingUi.js`). A double tap is still recognised; booking the same slot on a later visit is a new request.
- `src/app/appointments/pay.js` — the price, deposit, payment methods and "Confirm test deposit" appear **only for PendingDeposit**. Booked, Rescheduled, Cancelled and Completed appointments show their status, "There is no deposit to pay" (or "already paid" for Booked), and an **Open appointment** button; the pay action refuses them (`depositPaymentView`).

Unchanged: existing appointments and their price/deposit snapshots, FR-065 cancellation and rescheduling rules, FR-067 pricing rules.

## Automated tests

| Suite | Result |
|---|---|
| `SmartNutrition.Tests/AppointmentBookingServiceTests.Idempotency.cs` (6 new) | passed; 15 repeated runs of the class all passed |
| Idempotency + FR-063 duplicate + FR-065 + FR-067 tests together | 64 / 64 passed, 5 consecutive runs |
| `src/lib/appointmentBookingUi.test.js` (2 new, 15 total) | 15 / 15 passed |
| Full .NET suite (excluding the live-database `FoodPhotoConfirmConcurrencyPostgres` test) | 1,062 / 1,062 passed, run twice |
| Full JS suite (`npm test`) | 549 / 549 passed |
| Android bundle export | succeeded |

New backend tests: double tap returns the same appointment (also after payment); re-booking a slot freed by a reschedule creates a new appointment at 80 USD / 40 USD with the old 55 USD rows unchanged; re-booking after a cancellation creates a new appointment and a later repeat replays that open hold; a key used for another dietitian is not replayed; six concurrent identical requests insert one row and all receive it; a request that loses the insert race receives the winner's appointment.

The race tests use the in-memory provider with a test-only context that reports a duplicate primary key as `DbUpdateException`, as Npgsql does for PostgreSQL.

New frontend tests: per-visit attempt id and key format (the old per-slot key is gone); pay screen offers payment only for PendingDeposit and shows no deposit for Booked, Rescheduled, Cancelled or Completed.

## Manual verification (Android, isolated environment `oyfkgluxjnflnppkijyb`)

Completed 2026-12-13 by the project team as part of FR-067 verification: a new booking on a free slot used the current price (80 USD, 40 USD deposit). A read-only database check confirms one new PendingDeposit appointment with an 80.00 USD snapshot, and every earlier appointment (including the Rescheduled one that had been wrongly reopened) unchanged at 55.00 USD.

## Known limitations

- The race handling is tested with the in-memory provider, not under load against PostgreSQL.
- Unpaid holds expire only after the slot's start time has passed (there is no created-at column). This is the existing, separately tracked hold-expiry item and was not changed.
- Only the isolated Supabase project was used; the shared/production project was not accessed or modified.
