# Business rules addendum: FR-065 Appointment Cancellation and Rescheduling

**Status:** Approved by the project team on 2026-12-12.
**Not yet in the SRS.** The SRS v0.2 baseline (`Software_Requirements_Specification_Smart_Nutrition_v0.2_Merged_2026-12-12.docx`, BR-001–BR-031) has deliberately not been edited. These rules should be copied into the next reviewed SRS revision, keeping the IDs below.

IDs continue after BR-031, the last rule in SRS v0.2.

| ID | Rule | Related FR |
|---|---|---|
| BR-032 | An unpaid PendingDeposit appointment can be cancelled at any time before its scheduled start. | FR-065 |
| BR-033 | A Regular User can cancel a Booked appointment up to 24 hours before its scheduled start. | FR-065 |
| BR-034 | A deposit is non-refundable when the user cancels. | FR-065, FR-068 |
| BR-035 | A dietitian can cancel their own Booked appointments. | FR-065 |
| BR-036 | When a dietitian cancels, the deposit is recorded as Refunded. In the current test-payment implementation this is only a database record; no money is returned by the application. | FR-065, FR-068, FR-070 |
| BR-037 | A booking can be rescheduled only once. | FR-065 |
| BR-038 | When rescheduling, the existing succeeded deposit is transferred to the new appointment. No second deposit is charged. | FR-065, FR-068 |
| BR-039 | A rescheduled appointment keeps the original stored consultation price and currency. | FR-065, FR-067 |

## Interpretation used by the implementation

These follow from the rules above. They are recorded so reviewers can confirm or change them.

- "Up to 24 hours before" includes exactly 24 hours before the start.
- Dietitian cancellation (BR-035) has no notice period, but an appointment that has already started cannot be cancelled by anyone.
- Only Booked appointments can be rescheduled. An unpaid booking is cancelled and booked again instead.
- No notice period applies to rescheduling beyond "before the appointment starts". The approved rules set a 24-hour limit only for user cancellation.
- "Only once" applies to the booking chain: a replacement appointment cannot itself be rescheduled.
- The remaining half of the consultation fee is still unspecified (see `Docs/implementation/remaining-work.md`).

# Addendum: FR-066 Appointments Notifications

**Status:** Approved by the project team on 2026-12-12. **Not yet in the SRS**; SRS v0.2 has not been edited. IDs continue after BR-039.

| ID | Rule | Related FR |
|---|---|---|
| BR-040 | Regular Users and Dietitians receive appointment reminders 24 hours and 1 hour before the scheduled start of a Booked appointment. Both reminders are enabled by default, and each can be turned on or off independently. | FR-066 |
| BR-041 | Reminders are sent only for Booked appointments that have not yet started. Unpaid (PendingDeposit), Cancelled, Rescheduled and Completed appointments get no reminders, and a reminder time that has already passed is skipped. | FR-066, FR-065 |

## Interpretation used by the implementation

- Reminders are local notifications scheduled by the phone (no remote push). A change made on another device (for example, the dietitian cancels) reaches this phone's reminders the next time the app opens, returns to the foreground, or opens My Appointments.
- No booking, cancellation or rescheduling event notices are sent (not part of the approved scope).

# Addendum: FR-067 Dietitian Pricing

**Status:** Approved by the project team on 2026-12-12. **Not yet in the SRS**; SRS v0.2 has not been edited. IDs continue after BR-041. BR-042 restates SRS BR-018 for completeness.

| ID | Rule | Related FR |
|---|---|---|
| BR-042 | Each dietitian has exactly one consultation price, used for both Online and In-Person consultations. | FR-067, BR-018 |
| BR-043 | Supported consultation currencies are USD and LBP. There is no automatic currency conversion; the selected currency is used to display the price and to calculate the deposit. | FR-067, FR-068 |
| BR-044 | USD prices must be greater than zero, at most 1,000, with up to 2 decimal places. LBP prices must be greater than zero, at most 100,000,000, whole numbers only. Validation is enforced by both the app and the server. | FR-067 |
| BR-045 | Changing the price never changes existing appointments: they keep their stored price, currency and deposit, including unpaid (PendingDeposit) appointments. New bookings use the current price. Rescheduling keeps the original appointment's price and deposit. | FR-067, FR-063, FR-065 |
| BR-046 | A dietitian can clear their price. The profile remains, no price is shown, and new bookings are blocked until a valid price is set again. Existing appointments are unaffected. | FR-067, FR-063 |
| BR-047 | Only the authenticated dietitian can edit their own price. Other dietitians, clinic managers and administrators cannot edit it through this feature. | FR-067 |
| BR-048 | A Pending dietitian may set a price, but it stays hidden from users and the dietitian cannot be booked until Verified. | FR-067, FR-060, FR-063 |
| BR-049 | Only the current price and currency are stored. There is no price history; appointment snapshots preserve historical prices. | FR-067 |

## Interpretation used by the implementation

- Clearing the price stores both price and currency as empty (the existing "no price" representation); sending only one of them is rejected.
- A stored price of zero or less is treated as "no price" everywhere a price is shown or used.
- The 50% deposit uses the existing booking rounding (2 decimals, half away from zero), so an odd LBP price gives a half-pound deposit.

# Addendum: FR-068 Deposit

**Status:** Approved by the project team on 2026-12-13. **Not yet in the SRS**; SRS v0.2 has not been edited. IDs continue after BR-049.

| ID | Rule | Related FR |
|---|---|---|
| BR-050 | Every Online and In-Person appointment requires a deposit; there are no exemptions. The deposit is 50% of the appointment's stored consultation price, in its stored currency, rounded to 2 decimal places. | FR-068, BR-019 |
| BR-051 | An appointment is confirmed (Booked) only when exactly one successful deposit of the exact amount and currency is recorded. Until then it stays Awaiting deposit and receives no reminders. | FR-068, FR-063, FR-066 |
| BR-052 | An unpaid booking holds its time for 30 minutes after it is made, or until the appointment starts if that is sooner. After that it is cancelled automatically, the time is released for all users, and it can no longer be paid. | FR-068, FR-063 |
| BR-053 | A deposit can be recorded only once per appointment. Paying again returns the existing confirmation and never charges twice. | FR-068 |
| BR-054 | Until a payment provider is integrated (FR-069), deposits are recorded only as test settlements, only in the isolated test environment, and are labelled as not a real charge. Other environments refuse deposits with a plain message. | FR-068, FR-069 |

## Interpretation used by the implementation

- The hold starts when the database inserts the appointment (`clock_timestamp()`), and that time cannot be changed afterwards.
- "Cancelled automatically" uses the existing Cancelled status; no new appointment status was added.
- Appointments created before FR-068 have no recorded booking time; their hold (if still unpaid) is treated as starting when the FR-068 database script is applied.
- Real charging, payment history and receipts, and the remaining 50% of the fee are outside FR-068 (FR-069, FR-070, unspecified).

# Addendum: FR-069 Payment Methods

**Status:** BR-055 to BR-063 approved by the project team on 2026-12-13 (11:52 UTC), together with the six clarifications below. The record-loss decision was approved in the Phase 2 review and applied in Phase 3 (2026-12-13). The amendments to BR-058, BR-060 and BR-061 were approved on 2026-12-14 and are listed **separately**; the approved wording in the table is unchanged. **Not yet in the SRS**; SRS v0.2 has not been edited. IDs continue after BR-054.

## Approved wording (2026-12-13)

| ID | Rule | Related FR |
|---|---|---|
| BR-055 | **Methods.** Card/Visa, Whish and OMT are the supported methods for appointment deposits. Each method is turned on or off per environment, and users see only the methods that are on. In Phase A, all three use the simulated provider, and only in the isolated test environment. Everywhere else, no method is on, and the app says online payment isn't available. Real OMT stays off until OMT publishes official merchant documentation and a reliable verification method. | FR-069, BR-020 |
| BR-056 | **Starting a payment.** Each attempt is a payment record with status Pending and a unique provider reference. The amount (50% of the price) and the currency always come from the appointment's saved price, never from the app. An attempt can start only while the appointment is awaiting its deposit and the 30-minute hold is still running. | FR-069, FR-068, BR-050, BR-052 |
| BR-057 | **Proof of payment.** A deposit becomes Succeeded only after the backend asks the provider directly for the payment's status and the provider confirms that it was paid with the right amount and currency. A return to the app, a redirect, or a callback on its own is never proof. A callback whose signature fails is ignored. | FR-069, FR-068, BR-051 |
| BR-058 | **No duplicates or replays.** A provider reference can never be used twice. A callback is accepted once, only within a short time window, and its event ID is recorded so a repeat is ignored. Applying a status that's already recorded changes nothing. An appointment has at most one settled deposit and at most one Pending attempt at a time. | FR-069, BR-053 |
| BR-059 | **Retries.** If an attempt is declined, cancelled or abandoned, it is recorded as Failed with a reason, and the appointment is not confirmed. The user can start a new attempt, with any available method, while the hold is still running (up to 10 attempts per appointment). Switching method closes the previous Pending attempt first. | FR-069, BR-052 |
| BR-060 | **Late payments.** If the provider confirms a payment after the hold has ended, the payment is recorded as Refund pending (reason: late). The appointment stays Cancelled and never becomes Booked. The system then tries to void or refund the payment with the provider. If that works, the payment becomes Reversed. If not, it stays Refund pending, is retried automatically, and is shown to the user. A second payment for an appointment that's already confirmed is handled the same way (reason: duplicate). | FR-069, FR-068, BR-052 |
| BR-061 | **No sensitive payment data.** SmartNutrition never asks for, receives or stores card numbers, card security codes, wallet PINs or wallet logins. Payment details are entered only on the provider's own page. It stores only the method, the provider's name, the reference, the amount, the status and the times. | FR-069, NFR-004, NFR-005 |
| BR-062 | **Labelling.** Simulated and sandbox payments are always shown as "Test payment – no money moved": on the payment page, in the app and in the API responses. The simulated provider can't be turned on outside the isolated test environment. The earlier test-only deposit (BR-054) stays labelled as before. | FR-069, BR-054 |
| BR-063 | **Provider unavailable.** If a provider can't be reached, the user sees a clear error and can try again (NFR-008). A Pending attempt is checked again automatically. The appointment keeps waiting until its hold ends, and nothing already recorded is lost. Premium subscription payments are outside FR-069. | FR-069, NFR-008 |

### Approval clarifications (2026-12-13, part of the approval)

1. Keep the maximum of 10 payment attempts per appointment.
2. A callback or app redirect must never independently confirm a payment. The backend must verify the provider's authoritative status, amount and currency.
3. Late or duplicate payments must follow the RefundPending → Reversed flow. In Phase A, clearly label this as a simulated reversal, never a real refund.
4. Test the simulated provider's API-restart behaviour. If its in-memory records disappear, pending attempts must fail or expire safely, appointments must never be falsely confirmed, and retry must remain possible while the hold is active.
5. Preserve the existing settled deposit when displaying appointment payment information, even if newer attempts fail.
6. Preserve all existing FR-063, FR-065 and FR-068 behaviour.

### Record-loss decision (Phase 2 review, applied in Phase 3, 2026-12-13)

When a RefundPending payment's simulator record is lost after an API restart, the payment stays RefundPending. It is never moved to Reversed automatically, is not retried again against the lost record, and is kept for manual review and future reconciliation. No refund or reversal is claimed without confirmation. As applied, the payment keeps its original reason (LateAfterHold, Duplicate or AppointmentCancelled) and `Payments.RecordLostAt` records once when the loss was found; the Phase 2 note's "a reason such as ProviderRecordLost" was replaced by this design (`Docs/implementation/payment-methods-fr069.md`, "Simulator record loss").

## Amendments approved 2026-12-14 (additions; the approved wording above is unchanged)

| Rule | Amendment |
|---|---|
| BR-058 (new final sentence) | Once an appointment has a settled deposit (Succeeded, or Refunded after a dietitian cancellation under FR-065), that deposit is the payment shown for the appointment, even if a later attempt fails or a later payment is Refund pending. Without a settled deposit, the newest attempt is shown. |
| BR-060 (new paragraph) | *Other payments that cannot confirm an appointment.* The same Refund pending handling applies when the provider confirms a payment for an appointment that was cancelled in the meantime (reason: appointment cancelled), or with an amount or currency different from the attempt (reason: amount mismatch). An unpaid attempt that is closed because its appointment was cancelled is recorded as Failed (reason: appointment cancelled) and needs no reversal. |
| BR-060 (new paragraph; exception to "retried automatically") | *Lost provider record.* If the provider no longer has the record of a Refund pending payment, the payment stays Refund pending with its original reason, the time the loss was found is recorded once, automatic reversal stops, and the payment is kept for manual review and reconciliation. A reversal is shown as complete only when the provider confirms it. A Pending attempt whose provider record is lost is closed as Failed (reason: provider record lost), and the user may start a new attempt while the hold is running. In Phase A, records are lost only when the simulated provider restarts; a real provider's "not found" response is not treated as final. |
| BR-061 (replaces the last sentence) | It stores only non-sensitive payment metadata: the method, the provider's name, the provider's payment reference, the amount and currency, the purpose, the status and its reason, the attempt expiry, the verification and update times, any reversal reference and the number of reversal attempts, the time a lost provider record was found, and the IDs and outcomes of provider callback events. Checkout tokens and provider secrets are never stored in the database. |

## Proposed clarification to BR-061 for the academic simulator (2026-12-14; not part of the approved wording)

*Proposed, pending the project team's approval. It does not change BR-061 as approved above or its 2026-12-14 amendment.*

> For the Phase A academic demonstration only, the simulated provider's checkout page may display a test card form (cardholder name, card number, expiry MM/YY, CVV) and accept **dummy test values only**: the page accepts only the published test card numbers (4242 4242 4242 4242 and 5555 5555 5555 4444 approve, 4000 0000 0000 0002 declines) and refuses every other number, including a valid real card. The values are checked only in that page, are never sent to the SmartNutrition backend (the only request body is the checkout token and the simulator's choice, and the backend rejects any other field), and are never stored, logged or kept in the browser; they are cleared after every outcome. The simulated Whish and OMT pages ask for nothing: Whish shows a simulated approval request and OMT a display-only test reference. A real provider, once approved, must use its hosted checkout or official SDK, and SmartNutrition must still never collect, receive or store real card numbers, CVVs, wallet PINs or logins.

## Interpretation used by the implementation

- "Settled deposit" means Succeeded, or Refunded after a dietitian cancellation (FR-065). It is shown first by the appointment response and by `GET …/payment-attempts/current`; that response also reports `OtherPaymentsBeingReturned` so a Refund pending payment stays visible (BR-060).
- Switching method (BR-059) is done by starting an attempt with another method: the server closes the open checkout with the provider first (reason Superseded). If the open attempt was already paid, it is kept and the switch is refused ("already confirmed").
- The 10-attempt limit counts every FR-069 attempt of the appointment, lost ones included.
- BR-056 is enforced by `DepositPaymentService.StartAttemptAsync`, the unique provider-reference index and the `protect_payment_write` trigger; the code comments cite BR-058 and FR-068 for those checks.
- Real charging, receipts and payment history (FR-070) are outside these rules. FR-070 is **Not Implemented**.
