# FR-065 Appointment Cancellation and Rescheduling

**SRS (v0.2):** The user shall be able to cancel or reschedule eligible appointments. The system shall provide cancellation and rescheduling functions according to the appointment and payment rules. **Acceptance:** eligible appointments can be cancelled or rescheduled and the appointment status is updated. Primary users: Regular User, Dietitian. Priority: Must.

**Business rules:** BR-032–BR-039, approved 2026-12-12, recorded in [`Docs/requirements/business-rules-addendum-fr065.md`](../requirements/business-rules-addendum-fr065.md) (not yet in the SRS).

**No EF migration. No SQL script.** The implementation reuses what the schema already had:
- appointment statuses `Cancelled` and `Rescheduled`;
- the self-reference `Appointments.RescheduledFromAppointmentID`;
- the payment status `Refunded`.

## Rules as implemented

| Who | Appointment | Allowed when | Result |
|---|---|---|---|
| Regular User | PendingDeposit | before start | `Cancelled` (no deposit exists) |
| Regular User | Booked | at least 24 h before start (exactly 24 h is allowed) | `Cancelled`; deposit stays `Succeeded` (non-refundable) |
| Dietitian (owner) | Booked | before start | `Cancelled`; deposit set to `Refunded` (**database record only**, no provider call, no money moves) |
| Regular User | Booked, not itself a replacement | before start | original → `Rescheduled`; new linked `Booked` appointment; deposit moved |

Anything else is refused with 409 and a reason, including:
- Completed, Cancelled or Rescheduled appointments;
- an appointment that has already started;
- a user cancelling inside the 24-hour window;
- a dietitian cancelling a PendingDeposit booking;
- a second reschedule.

## API

| Method | Path | Who |
|---|---|---|
| POST | `/api/account/appointments/{id}/cancel` | Regular User (existing route, now covers Booked too) |
| POST | `/api/account/appointments/{id}/reschedule` body `{ availabilityId, mode? }` | Regular User |
| POST | `/api/account/dietitian/appointments/{id}/cancel` | Dietitian |
| GET | `/api/account/appointments/bookable?dietitianId=&mode=&rescheduleAppointmentId=` | Regular User. The new optional parameter stops the caller's own Booked original from hiding overlapping slots. |

| Code | Meaning |
|---|---|
| 200 | The updated appointment. For a reschedule, the replacement. |
| 400 | Invalid input: missing slot, past slot, appointment type not offered or not supported, same time and type as before. |
| 401 | Not signed in. |
| 403 | Wrong role. |
| 404 | Not found or not owned. Another user's or another dietitian's appointment is never revealed. |
| 409 | Not eligible, slot taken, or changed by another request. |
| 503 | Trusted connection not configured (dietitian cancel and reschedule need it), or the database is unavailable. |

### New response fields

Added to `AppointmentBookingResponse`:
- `rescheduledFromAppointmentId` and `rescheduledToAppointmentId`;
- `canCancel` and `canReschedule`, computed by the server for the caller's role;
- `cancellationCutoffAt`;
- `depositOutcome`: `Retained`, `RefundRecorded`, `TransferredToReplacement`, `TransferredFromOriginal`, or null.

### Client and dietitian response contract

- **Client:** unchanged. The client receives their own deposit payment fields (`paymentId`, `paymentStatus`, `paymentMethod`, `isolatedTestDeposit`) plus `depositOutcome`.
- **Dietitian:** never receives payment data. The four payment fields are always empty, matching the `payments_access` RLS policy, which hides client payments from dietitians. The dietitian learns the result only through the appointment-level `depositOutcome`. For example, after a dietitian cancellation it is `RefundRecorded`.
- **How the dietitian outcome is derived:** for Cancelled rows and replacements, the server reads the deposit status through the trusted login (SELECT only). It returns only the outcome word, never the payment.

## Backend

### Service methods

In `Professional/AppointmentBookingService.cs`:
- `CancelAsync` replaces `CancelPendingAsync`.
- `CancelForDietitianAsync`.
- `RescheduleAsync`.
- Eligibility helpers: `UserCancelRefusal`, `DietitianCancelRefusal`, `RescheduleRefusal`.

### How each operation writes

- **User cancel** runs in the user's own scope. The proposed trigger allows the client to move PendingDeposit→Cancelled and Booked→Cancelled.
- **Dietitian cancel:**
  1. Checks ownership in the dietitian's own scope.
  2. Writes through the trusted connection: the proposed trigger does not let a dietitian cancel, and payment writes require the trusted backend.
  3. In one transaction, sets the appointment `Cancelled` first, then the deposit `Refunded`. This is the order `protect_payment_write` requires (`refund_requires_unbooked_appointment`).
- **Reschedule:**
  1. Validates in the user scope, reusing the booking checks:
     - window is Open, belongs to the same dietitian, and is in the future;
     - dietitian is Verified;
     - appointment type is offered and supported by the window;
     - no overlap with other PendingDeposit or Booked appointments. The original is excluded, because it is about to be released.
  2. Then makes one trusted transaction:
     1. Re-check eligibility, the settled deposit and overlap.
     2. Original `Booked → Rescheduled`. Done first, so the original no longer blocks the time and the proposed `EX_Appointments_Dietitian_NoOverlap` constraint is not hit.
     3. Insert the replacement as `PendingDeposit`, with:
        - `RescheduledFromAppointmentID` set to the original;
        - the original `ConsultationPriceSnapshot`, `ConsultationCurrency` and `RequiredDepositAmount`.
     4. Move the existing `Succeeded` deposit row (`Payments.AppointmentID`) to the replacement. No new payment row is created.
     5. Replacement `PendingDeposit → Booked`. The trusted trigger's `booked_requires_matching_deposit` is satisfied by the moved row.
     6. Commit. Any failure rolls the whole sequence back.

### Duplicates and concurrency

- **Status changes:** on PostgreSQL, every status change is a conditional `UPDATE … WHERE Status = expected`. Of two competing requests (cancel versus reschedule, or two cancels), only one changes the row. The other gets 409.
- **Replacement id:** derived from the original appointment id. A second reschedule of the same booking can never insert a second replacement, even under a race: the primary key rejects it.
- **Repeated request:** repeating the same reschedule request after it succeeded returns the same replacement. No second transfer is made.
- **Overlap with other users' bookings:** this stays best-effort, exactly as in FR-063 booking, unless the proposed exclusion constraint is applied.

## Frontend

- **`src/app/appointments/[appointmentId].js`:**
  - **Cancel** (user and dietitian) behind an `Alert.alert` confirmation.
  - **Reschedule** (user, Booked only).
  - Links between original and replacement.
  - A deposit and policy note.
  - Actions are hidden unless the server sends `canCancel` / `canReschedule` and the status is still open.
- **`src/app/appointments/book.js`:** reschedule mode (`?rescheduleAppointmentId=`) reuses the slot picker for the same dietitian and calls `/reschedule`.
- **`src/app/appointments/index.js`:** status label and a "moved / rescheduled from" hint.
- **`src/lib/appointmentBookingUi.js`:** `statusLabel`, `appointmentActions`, `cancellationConfirmation`, `depositPolicyNote`, `rescheduleLinks`, `rescheduleRoute`.
- **`src/api/appointments.js`:** `cancelAppointment` (replaces the unused `cancelPendingAppointment`), `rescheduleAppointment`, `cancelDietitianAppointment`, plus 409 mapping.

The wording never says money was returned:
- User cancellation says the deposit "is non-refundable … will not be returned".
- Dietitian cancellation says the deposit "will be recorded as refunded … Payments are in test mode, so the app does not return any money".

## Tests (automated, no database access)

| Suite | FR-065 cases | What they cover |
|---|---|---|
| `SmartNutrition.Tests/AppointmentBookingServiceTests.Fr065.cs` | 22 (20 methods, 2 theories) | PendingDeposit cancel and slot release; PendingDeposit after start; Booked cancel at 25 h and exactly 24 h with deposit retained; 23 h and after-start refusal; Completed, Cancelled and Rescheduled refusal for all three operations; ownership and roles; dietitian cancel with Refunded record; dietitian cannot cancel PendingDeposit or started appointments; no trusted connection gives 503 with no change; reschedule link, deposit transfer and original price after a later price change; overlap with own original allowed; removed, foreign, unknown, past, wrong-type, same, occupied and invalid-type slots refused with no change; PendingDeposit or started bookings cannot be rescheduled; Booked without a deposit is not moved; only once; repeated request is idempotent; competing changes apply once; dietitian cancels a replacement and the transferred deposit is recorded Refunded; dietitian responses (cancel, detail, list) carry no payment data but show `depositOutcome`. |
| `src/lib/appointmentBookingUi.test.js` | 9 | Field mapping; status labels; action visibility matrix (user, dietitian, closed, replacement); confirmation wording (no real-refund claims); deposit notes and links; API endpoints, bodies, and 401/403/404/409/503/network mapping, using the real module with a fake `request`; screen wiring (dialog before cancel). |

Results on 2026-12-12:

| Run | Result |
|---|---|
| Focused .NET (`AppointmentBookingServiceTests` + `AvailabilityEligibility`) | 47 of 47 passed |
| Broad .NET (excluding Postgres, Supabase-auth and OAuth-lab tests) | 867 passed, 9 failed of 876 |
| `appointmentBookingUi.test.js` | 12 of 12 passed |
| JS suite (63 files, auth/OAuth excluded) | 422 of 422 passed |

The 9 broad .NET failures are the same tests that failed before this change. The build ran in an out-of-repo artifacts folder, because a running API locked `bin/`, and those tests look for repo files relative to the output folder.

The in-memory EF provider cannot exercise the PostgreSQL triggers, the conditional `UPDATE`, or the exclusion constraint. Those parts must be checked in the isolated environment.

## Not covered / limitations

- **Unpaid holds don't expire on time (existing FR-063 defect).** A PendingDeposit hold on a future slot only expires once its start time passes. Fixing it needs a `CreatedAt` / hold-expiry column, which means a migration. Users can now cancel such holds themselves.
- **No notifications (FR-066 is not implemented).** The other party sees the change only in their appointment list.
- **No payment history or receipts (FR-070).** Transfers and refund records are visible only through each appointment's payment status.
- **No live payment provider.** `Refunded` is a record only.
- **Dietitian screens:** the dietitian list and detail screens show the new statuses. There is no dietitian notification.

## Isolated Android verification checklist (not yet run)

Use the isolated environment (`Fr060Isolated`, trusted connection configured, isolated test deposits enabled), with one Regular User and one verified dietitian who has a price and open windows.

1. Book a time and leave it unpaid. **Cancel** → confirm in the dialog → status Cancelled, and the time reappears in the booking list.
2. Book a time 2 or more days ahead and pay the test deposit. The detail shows "You can cancel until …". **Cancel** → the dialog says non-refundable → status Cancelled, Payment Succeeded, note "not returned".
3. Book a time less than 24 hours ahead and pay. Cancel is hidden and the note says cancellation closes 24 hours before.
4. Book and pay, then **Reschedule** → pick another time → the replacement opens as Booked:
   - it shows "View original appointment";
   - the original shows Rescheduled and "View replacement appointment";
   - there is no second payment;
   - Reschedule is hidden on the replacement.
5. Log in as the dietitian. Both rows are listed. Cancel the replacement → the dialog mentions test mode → status Cancelled and Payment Refunded. The client's view shows the refund-record note.
6. Database check (isolated project only, read-only `SELECT`): one deposit row, `AppointmentID` = replacement, `Status` = Refunded; the original row is Rescheduled.

## Status

Implemented, with automated backend and frontend tests passing. **Isolated Android verification has not been run.**
