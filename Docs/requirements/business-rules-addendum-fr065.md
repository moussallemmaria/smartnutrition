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
