# FR-070 Payment History and Receipts

**Status (2026-12-15): CV — Complete and Verified for the approved isolated university-project prototype scope.** Payment history, details, receipts, role-based access and confirmation emails are implemented, covered by automated tests (backend 1,364 / 1,364, frontend 611 / 611), checked on an iPhone for all three SRS primary users, and one confirmation email was delivered with duplicate prevention confirmed in the database. The limitations below stay in force.

## Requirement (SRS v0.2)

- User level: "The user shall be able to view payment records and receive payment confirmation."
- System level: "The system shall maintain payment records and provide payment confirmation/receipts through the application and the user's registered email where applicable."
- Primary users: Regular User, Dietitian, Clinic Administrator.
- Acceptance criterion: "A completed payment produces a record and confirmation accessible to the authorized user."

## Design

- **No copy of payment data.** History, details and receipts read the FR-069 `Payments` table and the appointment it belongs to. Amount, currency, method, status and dates are the stored values. Every attempt stays visible: a later failed attempt never hides an earlier record.
- **Receipts are derived, not stored.** A confirmation exists only for a payment whose stored status is `Succeeded`. The receipt number is `SN-` plus the first 12 hex digits of the payment ID; it is not a separate stored number. The remaining amount is the appointment's saved consultation price minus the deposit, shown only when both use the same currency.
- **Test payments are labelled.** Payments from the FR-069 simulator (`Simulated`) and the FR-063 isolated test settlement (`IsolatedTest`) show "Test payment – no money moved." in the list, the details, the receipt and the email.
- **No sensitive data.** Card numbers, CVVs, expiry dates, wallet PINs and logins are never stored (BR-061), so they cannot appear. Email addresses are never returned. The provider reference is shown only to the payer.

## Access (enforced in the backend)

The caller is always the account in the access token; the role comes from the stored `Users.Role`, never from the request.

| Role | Sees | Notes |
|---|---|---|
| Regular User | Payments they made (`Payments.UserID`) | Sees the provider reference |
| Dietitian | Deposits for appointments booked with them (`Appointments.DietitianID`) | Sees the client's name, not the reference |
| Clinic Administrator | Deposits for appointments with the dietitians of clinics they manage (`Clinics.ManagerUserID`, `Dietitians.ClinicID`), and payments recorded for those clinics | Sees the client's name, not the reference. No clinic, no payments |
| Admin and any other role | Nothing (403) | |

A payment outside the caller's view answers **404, exactly like a payment that does not exist**, so IDs cannot be probed. A receipt for a payment that did not complete answers 409.

## API (`Controllers/PaymentHistoryController.cs`)

| Endpoint | Result |
|---|---|
| `GET /api/account/payments?offset=&limit=` | The caller's visible payments, newest first. `limit` 1–50 (default 20), `hasMore` for paging |
| `GET /api/account/payments/{paymentId}` | One payment with a plain-language explanation |
| `GET /api/account/payments/{paymentId}/receipt` | The confirmation; 409 unless the payment is `Succeeded` |

All are `[Authorize]` and `no-store`. 401 without sign-in, 403 for other roles, 404 outside the caller's view, 503 with `Retry-After` when the trusted database is unavailable. Status labels: Paid, Pending, Declined, Expired, Cancelled, Replaced by another method, Cancelled with the appointment, Failed, Refund pending, Reversed, Refunded.

## Confirmation emails (`Payments/PaymentConfirmationEmail.cs`)

- **When:** only for a payment that is `Succeeded` **and** was verified with the provider (`VerifiedAt` set), within the last `LookbackHours` (24). Pending, Failed (declined, expired, cancelled, replaced), RefundPending, Reversed and Refunded payments never get one. FR-063 test settlements (no provider verification) do not get one either.
- **Once only:** before sending, the worker claims the payment in `PaymentConfirmationEmails`, whose key is the payment ID. Replayed callbacks, repeated verifications and repeated worker runs cannot send a second email. The rare exception: if the process stops after the email server accepted the message but before "Sent" is saved, the claim is retried after the retry delay.
- **Failures never touch the payment:** the worker only reads `Payments`. A failed send is recorded as `Failed` and retried every `RetryAfterMinutes` (5) up to `MaxAttempts` (5). A payer without an email address is recorded once and not retried.
- **Content:** receipt number, purpose, amount and currency, method, paid time, appointment time and type, dietitian, consultation price, and the test notice. No reference, card, wallet or contact details.
- **Provider:** SMTP through `System.Net.Mail`, following the existing FR-004 deletion email. The worker runs (every minute) only when an email provider is configured.

### Configuration needed (user secrets or environment variables only, never a committed file)

**Isolated environment (Fr060Isolated): .NET User Secrets.** ASP.NET Core reads User Secrets only in Development, so `Payments/PaymentConfirmationEmailUserSecrets.cs` (called once in `Program.cs`) copies, in Fr060Isolated only, the twelve `PaymentConfirmationEmail` settings from the project's User Secrets store and nothing else: connection strings, authentication and every other key stay out of the configuration. Environment variables still override them. Other environments are unchanged. Tested in `PaymentConfirmationEmailUserSecretsTests` (14) with in-memory stores; the real store is never read by tests.

```
dotnet user-secrets set "PaymentConfirmationEmail:SmtpHost" "<smtp-host>"
dotnet user-secrets set "PaymentConfirmationEmail:FromAddress" "<sender-address>"
dotnet user-secrets set "PaymentConfirmationEmail:Password" "<smtp-password-or-app-password>"
(and the other keys below, with ":" instead of "__")
```

Environment variables (any environment):

```
PaymentConfirmationEmail__SmtpHost=<smtp server>
PaymentConfirmationEmail__SmtpPort=587
PaymentConfirmationEmail__EnableSsl=true
PaymentConfirmationEmail__FromAddress=<sender address>
PaymentConfirmationEmail__Username=<smtp login, if required>
PaymentConfirmationEmail__Password=<smtp password, if required>
# Optional for isolated testing: deliver every confirmation to one controlled mailbox.
PaymentConfirmationEmail__TestRecipientOverride=<test mailbox>
```

Optional tuning: `LookbackHours`, `MaxAttempts`, `RetryAfterMinutes`, `IntervalSeconds`, `BatchSize`. **No email provider is configured in this repository and no confirmation email has been sent.** The worker also needs the table below.

## Schema: `PaymentConfirmationEmails`

- EF migration `Migrations/20261214120000_AddPaymentConfirmationEmails.cs`, companion script `Scripts/ApplyPaymentConfirmationEmails.sql` (identical schema statements, one checked transaction that refuses if FR-069 is missing and verifies that no payment or appointment changed).
- Columns: `PaymentID` (key, FK to `Payments`, `ON DELETE CASCADE` so FR-004 deletion is not blocked), `Status` (Sending, Sent, Failed), `Attempts`, `CreatedAt`, `LastAttemptAt`, `SentAt`. No address or other personal data.
- Row-level security on with no policy; client roles revoked; the trusted login gets SELECT, INSERT and UPDATE (no DELETE).
- `DatabaseMigrationRunner.TargetMigration` is unchanged, so `migrate-database` does not apply it. Rollback is refused while any email is recorded as sent.
- **Applied to the isolated project `oyfkgluxjnflnppkijyb` only (2026-12-14, 21:06 UTC, approved).** Read-only checks before and after: Users, Appointments, Payments, PaymentCallbackEvents, Dietitians and Clinics (full-row fingerprints), every function, trigger, policy, grant, constraint and index on other tables, and the EF migration history are unchanged; the only new table is `PaymentConfirmationEmails` (0 rows, RLS on, no policy; trusted login SELECT, INSERT, UPDATE). Supabase's default privileges leave `service_role` with REFERENCES, TRIGGER and TRUNCATE on it, as on the other tables. The shared or production project is not changed and needs explicit team approval.
- The EF migration is not recorded in `__EFMigrationsHistory` (as for FR-068 and FR-069).

## App (Expo)

- `src/app/payments/index.js`: payment history. Status badge per tone, amount, purpose and method, start time, dietitian (user) or client (professionals), test notice, "Confirmation available". Loading, error with Retry, empty state (with "Find a dietitian" for users) and "Show more" paging.
- `src/app/payments/[paymentId].js`: details with an explanation, the confirmation card for a completed payment, **Share confirmation** (native share sheet; on the web, the browser's share sheet or print), and **Open appointment** (not for clinic administrators, who have no appointment screen).
- Entry points: Profile → "Payments" for users (Dietitians and appointments) and dietitians (Dietitian tools); a clinic administrator, whose Profile cannot load (the app has no profile for that role), gets a "Payments" button on that screen.
- `src/api/paymentHistory.js` (GET only), `src/lib/paymentHistoryUi.js` (copies only known fields), `src/components/PaymentStatusBadge.js`.

## Tests (2026-12-14)

| Area | Tests |
|---|---|
| History, details, receipts, statuses, paging, empty state, history kept after later failures, real simulator flow | `SmartNutrition.Tests/PaymentHistoryTests.cs` |
| Roles: own payments only; dietitian own appointments only; clinic administrator own clinic only; administrator without a clinic; Admin and unknown accounts refused | `PaymentHistoryTests.cs` |
| Cross-user and cross-clinic access by ID answers 404 (service and HTTP) | `PaymentHistoryTests.cs` |
| No card, wallet, contact or token data in any response or receipt | `PaymentHistoryTests.cs`, `src/lib/paymentHistoryUi.test.js` |
| Email once per verified payment despite replayed callbacks and repeated verification; none for Pending, Failed, Expired, RefundPending, Reversed, Refunded, unverified or old payments; none without a provider; failure and exception handling with limited retries; payment unchanged by email failures; claimed payments skipped; payer without email | `PaymentHistoryTests.cs` |
| Migration, model, companion script and rollback guard | `SmartNutrition.Tests/PaymentConfirmationEmailSchemaTests.cs` |
| App helpers, API client and screens | `src/lib/paymentHistoryUi.test.js` (11) |

Totals when the feature was first completed: backend 1,350 / 1,350, frontend 611 / 611; Android, iOS and Web exports succeeded. After the Fr060Isolated User Secrets support (`PaymentConfirmationEmailUserSecretsTests`, 14), final run 2026-12-15: backend **1,364 / 1,364**, frontend **611 / 611**; API and test builds 0 warnings, 0 errors.

Three FR-069 tests had their expectations updated (not their subject): two asserted that the FR-069 record-loss migration is the last migration, and one that the payment work has no hosted service of its own. They now expect the FR-070 migration last and the separate FR-070 email worker.

## Verification (2026-12-14, 21:48–22:11 UTC; isolated project, iPhone, Expo Go)

Setup: simulated Card, Whish and OMT enabled temporarily in `appsettings.Fr060Isolated.json` (both special test switches off; restored byte-for-byte afterwards, SHA-256 `c2d47cfe…`); `.env` unchanged (`cba0fa14…`). API, proxy and Expo/Metro started for this test and stopped afterwards. SMTP settings in .NET User Secrets (Gmail sender with an app password, port 587, TLS, `LookbackHours` 1, the USJ test mailbox as `TestRecipientOverride`); values never printed or logged.

Preconditions (read-only, 21:48:57 UTC): no Pending payment and no appointment awaiting a deposit; the newest verified successful payment (20:30:26) was outside the one-hour lookback, so no earlier payment could be emailed; `PaymentConfirmationEmails` empty.

"User-confirmed" means the result was reported from the phone; "database" means read-only checks showed it.

| Check | Result | Evidence |
|---|---|---|
| One simulated Card payment (`4242 4242 4242 4242`) | Passed (user-confirmed, database) | Payment `8d6ae0c0…` Card **Succeeded**, 27.50 USD, verified 21:57:27; appointment `db5d1d33…` **Booked** |
| Confirmation email sent | Passed (database, log) | `PaymentConfirmationEmails` row for `8d6ae0c0`: **Sent**, Attempts **1**, SentAt **21:58:34.309861 UTC** (claimed 21:58:26); API log: one "Payment confirmation email sent" line; no SMTP errors; no address in any log |
| Email delivered | Passed (user-confirmed) | Received in the USJ Outlook mailbox, **classified as Junk** |
| Duplicate prevention | Passed (database, log) | After the app re-opened the payment, its receipt and its appointment (status re-check), and more than three worker cycles (22:08:01–22:11:21, over ten cycles since the send): still exactly one row, **Sent**, Attempts **1**, SentAt unchanged; still one "sent" log line; payment Succeeded, appointment Booked. Replayed provider callbacks are covered by automated tests |
| Regular User | Passed (user-confirmed; proxy log) | Payment history, details, receipt and Open appointment; all requests answered 200 |
| Dietitian ("FR060 Demo Verified Dietitian") | Passed (user-confirmed) | Payment list with client names, details and receipt |
| Clinic Administrator ("FR060 Demo Clinic Manager", manages "FR060 Demo Wellness Clinic") | Passed (user-confirmed) | Clinic payment list, details and receipt, without appointment access |

All test appointments, payments and the email row are kept in the isolated database as evidence.

## Limitations

- `PaymentConfirmationEmails` is applied to the isolated project `oyfkgluxjnflnppkijyb` only. The shared/production schema does not have it; applying it there needs explicit team approval.
- The EF migration `20261214120000_AddPaymentConfirmationEmails` is not recorded in `__EFMigrationsHistory`, and `DatabaseMigrationRunner.TargetMigration` stays pinned at `20261114105432_AddMealCatalogSeed` (as for FR-068 and FR-069).
- Reads use the trusted connection with the access filters in every query; row-level security for ordinary-user reads is not used (the same documented limitation as FR-069). Supabase's default privileges leave `service_role` with REFERENCES, TRIGGER and TRUNCATE on the new table.
- Email needs configured SMTP sender credentials (User Secrets in Fr060Isolated, or environment variables). Without them nothing is sent. The .NET `SmtpClient` supports password authentication only, so Microsoft 365 accounts that require OAuth cannot be the sender; the test used a Gmail sender with an app password. Delivery into the recipient's inbox is not guaranteed: USJ Outlook classified the test message as Junk.
- The phone checks were on an iPhone (Expo Go). Android and Web are covered by successful bundle exports and automated tests, not by a device check.

## FR-073 change to clinic administrator access (2026-12-15, applied to the isolated project and verified)

FR-073 fixes a verified cross-clinic leak. A clinic administrator saw deposits through the dietitian's **current** clinic, so a clinic that a dietitian joined later saw that dietitian's earlier deposits. In code (`PaymentHistoryService.Visible`), a clinic administrator now sees:
- payments recorded for their clinics (`Payments.ClinicID`, for clinic-level records such as fees);
- appointment deposits whose appointment's **stored** `Appointments.ClinicID` is one of their clinics.

The dietitian's current clinic is no longer used.

- Deposits on the 29 pre-FR-073 (Unresolved) appointments are therefore not shown to any clinic.
- Existing deposits keep `Payments.ClinicID` NULL; nothing is populated.
- Payer and dietitian access are unchanged.
- The matching `payments_access` RLS policy is in `Scripts/ApplyAppointmentClinicOwnership.sql`.
- The clinic administrator's Payments list now reads "Deposits for appointments booked with your clinic" and shows the notice "Appointments booked before clinic records began are not shown here."

**Status:** FR-070 stays **CV**. The condition is met: on 2026-12-15 the FR-073 script was applied to the isolated project `oyfkgluxjnflnppkijyb` only, and the FR-070 regression and iPhone checks passed (user-confirmed).

Database evidence from the final read-only FR-073 verification:
- The clinic manager sees exactly the 3 deposits on clinic-owned appointments, including the deposit of a former dietitian's appointment through its stored clinic. They see no deposit of the 29 Unresolved appointments.
- The simulated Card payment `e222d4ca…` is Succeeded, verified, with a provider reference, and its amount equals the appointment's required deposit.

The shared and production projects do not have the script. See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).
