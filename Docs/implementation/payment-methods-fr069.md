# FR-069 Payment Methods (Phase A, simulated provider)

**Status (2026-12-14):** FR-069 is **CV (complete and verified) for the approved project scope, the simulated university prototype**: complete in code and automated tests and verified on an iPhone with database evidence. **Limitation:** real Card/Visa, Whish and OMT merchant integrations are not implemented and no real money can be collected; these are outside the simulated prototype scope (see "Real payment provider dependencies"). Done: Phase 1 schema and database rules, the RecordLostAt extension, Phase 2 providers and simulator, Phase 3 payment processing (rollback-only PostgreSQL verification passed), Phase 4 endpoints and the simulated checkout page, Phase 5 background verification and reversal retries, Phase 6 Expo payment screens, Phase 7 phone testing (partial; Scenario I skipped by decision), and the 2026-12-14 completion changes (method switching and cancelling in the app, settled deposit kept as the current attempt). The companion SQL scripts (`ApplyPaymentAttempts.sql`, `ApplyPaymentRecordLost.sql`) are applied to the isolated project `oyfkgluxjnflnppkijyb` only; the shared project is not changed, and the EF migrations are not recorded in its history (the pinned `TargetMigration` is unchanged). The simulator stays disabled in every loaded settings file. FR-070 (payment history, receipts, email) is **CV** for the isolated prototype scope (2026-12-15; see `payment-history-fr070.md`).

**SRS (v0.2):** The user shall be able to select a supported payment method. The system shall support card/Visa payments, Whish, and OMT for applicable appointment payments. **Acceptance:** the user can select an available supported payment method and complete the required payment. Primary user: Regular User. Priority: Must. (BR-019, BR-020.)

**Business rules:** BR-055 to BR-063, approved 2026-12-13, with six approval clarifications, the record-loss decision and the 2026-12-14 amendments to BR-058, BR-060 and BR-061: full wording in `Docs/requirements/business-rules-addendum-fr065.md` ("Addendum: FR-069 Payment Methods").

**Out of scope:** real charging and real provider credentials (Phase B), real OMT integration (disabled until official merchant documentation exists), Premium subscription payments.

## Phase 1: schema

| Item | Change |
|---|---|
| Payment statuses | `RefundPending` and `Reversed` added. `Refunded` keeps its FR-065 meaning (a settled deposit returned after a dietitian cancellation). |
| New `Payments` columns | `StatusReason`, `AttemptExpiresAt`, `VerifiedAt`, `UpdatedAt`, `ReversalReference` (nullable, no default); `ReversalAttempts` (integer, constant default 0). Existing rows keep their values. |
| New checks | `CK_Payments_StatusReason` (fixed list), `CK_Payments_ReversalAttempts` (≥ 0). |
| New indexes | `UX_Payments_ProviderReference` (provider + reference unique), `UX_Payments_OnePendingDepositAttempt` (one Pending deposit per appointment). `UX_Payments_OneSucceededDeposit` is unchanged. |
| New table | `PaymentCallbackEvents`: provider, provider event ID (unique per provider), payment, outcome, received time. No personal data. Row-level security on with no policies; no access for `anon`, `authenticated` or `smartnutrition_api`; `smartnutrition_trusted` may only read and insert (append-only: UPDATE and DELETE, which the default privileges would give, are revoked). Deleting a payment still clears the link, because PostgreSQL runs that with the table owner's rights. |
| Callback log link | `PaymentID` → `Payments` with `ON DELETE SET NULL`: deleting a payment keeps its callback rows and only clears the link. This is the second exception (after `AccountDeletionRequests`) to the project rule that every foreign key is `Restrict`. |

Files: `Data/DomainRules.cs`, `Data/Entities/BillingEntities.cs`, `Data/Model/BillingModel.cs`, `Data/ApplicationDbContext.cs`, `Migrations/20261213180000_AddPaymentAttempts.cs`, `Migrations/ApplicationDbContextModelSnapshot.cs`, `Scripts/ApplyPaymentAttempts.sql`, a pointer comment in `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`.

## Phase 1: database rules (`protect_payment_write`)

The companion script keeps the live function header and every existing rule block word for word (`payment_writes_require_trusted_backend`, `cannot_delete_deposit_for_booked_appointment`, `refunded_payment_cannot_succeed`, `deposit_already_settled`, `deposit_amount_mismatch`, `refund_requires_unbooked_appointment`). FR-069 rules apply to appointment deposits only:

| Rule | Error |
|---|---|
| A Pending or RefundPending deposit cannot be deleted. (One block placed before the existing DELETE block; it cannot overlap it, which concerns Succeeded deposits only.) | `payment_unresolved_cannot_be_deleted` |
| Purpose, amount, currency, method, provider and creation time never change. `UserID` and `ProviderReference` may only be cleared (FR-004). Only a Succeeded deposit may move to another appointment (FR-065 reschedule). | `payment_details_are_immutable` |
| `ProviderReference` cannot be cleared while the deposit is Pending or RefundPending. | `payment_reference_required_until_resolved` |
| `ReversalReference` is set once; afterwards it may only be cleared. | `payment_details_are_immutable` |
| Status changes: Pending → Succeeded, Failed or RefundPending; RefundPending → Reversed; Succeeded → Refunded (FR-065). Nothing else. RefundPending and Reversed cannot be inserted. | `payment_status_transition_not_allowed` |
| Failed and RefundPending need a reason. | `payment_status_reason_required` |
| A new Pending attempt needs a provider and reference and the exact 50% amount and currency. | `payment_attempt_requires_provider_reference`, `deposit_amount_mismatch` |
| Inserting a Pending or Succeeded deposit, or changing one to Succeeded, needs the appointment to still await its deposit with its hold running (database clock, `clock_timestamp()`). A late confirmation can therefore only be recorded as RefundPending (BR-060). | `appointment_not_awaiting_deposit`, `deposit_hold_expired` |

`protect_appointment_status`, existing policies and grants, and both triggers are not changed. The `authenticated` TRUNCATE grant on `Payments` found in Phase 0 is a separate issue and is not addressed here.

## Phase 1: FR-004 account deletion

- **Anonymise** clears `UserID`, `ProviderReference` and `ReversalReference` (`Deletion/DeletionSql.cs`).
- **Unresolved deposits block Billing changes.** Before Billing records are anonymised or deleted, the deletion step counts the user's appointment deposits that are Pending (can still be confirmed) or RefundPending (still has to be reversed). If there are any, the step stops with `payment_reversal_pending`; the request is marked Failed and the deletion queue picks it up again on a later run. Once every such payment is Succeeded, Failed or Reversed, anonymisation clears both references. (`Deletion/PostgresDeletionStepExecutor.cs`; the database rules above refuse the same changes if a payment is started after the check.)
- A reversal that never succeeds keeps the deletion request Failed with `payment_reversal_pending`, by design. It is visible to an administrator as a Failed deletion request.
- **Unchanged and still open (pre-existing, not caused by FR-069):** FR-004 runs its SQL through the API's default database connection, not the trusted login. Every payment write requires the trusted login (`payment_writes_require_trusted_backend`), so on a database with the payment trigger, anonymising or deleting a user who has payment rows fails with `deletion_step_failed` and is retried indefinitely. FR-069 makes this more likely (more payment rows per user). Fixing it means running Billing statements through the trusted login or adding a dedicated deletion role; both are FR-004 decisions and are deliberately not made here.

## Simulator record loss (approved option b)

If the API restarts while a late or duplicate payment is RefundPending, the simulator no longer has its record, so its reversal can never be confirmed. Decision (2026-12-13):

- The payment **stays RefundPending** and keeps its **original reason** (LateAfterHold, Duplicate or AppointmentCancelled). The reason is never replaced by ProviderRecordLost.
- The new column `Payments.RecordLostAt` records when the loss was found. `ReversalReference` stays empty; no refund or reversal is claimed.
- Automatic reversal retries skip it (`Payments/PaymentRecordLoss.cs`: `AwaitingAutomaticReversal`, `TryMark`). It is kept for manual reconciliation.
- Only the simulator's answer counts as permanent loss. For a real provider (Phase B), a missing record can be temporary and keeps being retried.

Schema: EF migration `20261213200000_AddPaymentRecordLost` and companion `Scripts/ApplyPaymentRecordLost.sql` (needs the FR-068 and FR-069 scripts first). Applied to the isolated project only; the rollback-only Phase 3 checks exercised its rules there.

| Rule | Error |
|---|---|
| `RecordLostAt` is empty unless the payment is RefundPending or Reversed (check constraint) | `CK_Payments_RecordLostAt` |
| A recorded reason never changes | `payment_status_reason_is_immutable` |
| `RecordLostAt` is set once, never changed or cleared | `payment_record_lost_is_immutable` |
| It is set only on a payment that is and stays RefundPending, never on insert | `payment_record_lost_requires_refund_pending` |
| A payment whose record was lost becomes Reversed only with a reversal reference | `payment_reversal_requires_confirmation` |
| A RefundPending payment never has the reason ProviderRecordLost | `payment_status_reason_not_allowed` |

**FR-004:** such a payment is still unresolved, so deleting that user's account stops with `payment_reversal_pending` and is retried until someone resolves the payment. Anonymisation does not touch `RecordLostAt` (a time, not personal data) or `StatusReason`.

**Rollback (`Down`)** is refused, changing nothing, while `protect_payment_write()` still has the record-loss rules (restore the FR-069 function from `Scripts/ApplyPaymentAttempts.sql` first) or any payment has `RecordLostAt`.

## Design constraint for later phases

Background payment work (verifying Pending attempts, applying late confirmations, retrying reversals) must work from the payment and appointment rows and the provider reference only. It must not read `UserID` or require the `Users` row, because FR-004 may already have anonymised them.

## Phase 3: payment processing (`Payments/DepositPaymentService.cs`)

Called by the Phase 4 endpoints below; nothing schedules its background methods until Phase 5.

- **Start** (`StartAttemptAsync`): method checked against `PaymentMethodCatalog`; ownership checked under the
  user's RLS; amount = `DepositOf(ConsultationPriceSnapshot)` in `ConsultationCurrency`; checkout expiry = the
  FR-068 hold deadline, so no attempt or retry extends the hold. Refused when the appointment is not
  PendingDeposit, the hold has ended, a deposit is settled, a Pending attempt is still open, or 10 FR-069
  attempts (rows with `AttemptExpiresAt`, lost ones included) exist. An open attempt for the same method is
  resumed; a different method first closes the old checkout with the provider (Superseded); a lost one is
  closed (ProviderRecordLost) and replaced. The checkout is opened outside any transaction, then recorded
  under the appointment lock after re-checking everything; if the record is refused the unused checkout is closed.
- **Applying a result**: one function changes a Pending attempt, in one trusted transaction that locks the
  appointment, then the payment, and re-reads both. Only the provider's own status (`GetStatusAsync`) is used;
  callbacks and the app's return only trigger that check. Paid with the attempt's amount and currency on a
  PendingDeposit appointment within its hold confirms it (Succeeded, then Booked). Otherwise RefundPending with
  LateAfterHold (the expired hold is also cancelled), Duplicate, AppointmentCancelled or AmountMismatch, followed
  by an immediate reversal attempt. A database refusal of the confirmation (`deposit_hold_expired`,
  `appointment_not_awaiting_deposit`, `deposit_already_settled`, `UX_Payments_OneSucceededDeposit`) is retried
  once in a new transaction as RefundPending. Declined, Cancelled (Abandoned / Superseded / AppointmentCancelled),
  Expired and a simulator RecordLost become Failed with that reason. A real provider's "not found" is not final.
- **Callbacks** (`HandleCallbackAsync`): signature, age and body checked by the provider; rejected ones are not
  logged. A known event ID is a replay and does nothing. Otherwise the provider's status is checked and applied,
  and the event logged once in `PaymentCallbackEvents` (Applied, NoChange, Unverified, PaymentNotFound).
  Phase 4 change: when the provider cannot be reached for that check (or the trusted connection is not
  configured), nothing is logged and the result is `RetryLater`, so the same event ID is verified again on a
  later delivery (HTTP 503 with Retry-After). Signature and age checks still come first on every delivery.
- **Reversal**: Reversed only with a reversal reference; otherwise `ReversalAttempts` is counted and the payment
  stays RefundPending. A simulator record loss goes through `PaymentRecordLoss.TryMark` (reason kept,
  `RecordLostAt` set once); such payments are skipped by every automatic retry.
- **Cancelling an unpaid appointment** (FR-065 user cancellation) closes its open attempt after the cancellation
  commits. A provider outage does not undo the cancellation; the attempt is then closed by the backup check.
- **Display**: the booking shows the settled deposit (Succeeded or Refunded) before any later attempt.
- **Background methods**: `VerifyDueAttemptsAsync` (Pending attempts past expiry, or quiet for
  60 seconds) and `RetryReversalsAsync` (RefundPending without `RecordLostAt`). Both use no UserID. Scheduled
  in Phase 5 (below).

## Phase 4: endpoints (simulated checkout, callbacks, account payment attempts)

No schema, migration or SQL change. The simulator stays disabled (no settings file that is loaded sets
`Payments:Methods`, and an unset method is disabled; only the unloaded `.example.json` template shows the
simulated values), so in every deployed environment the account endpoints report online payment unavailable
and every checkout route answers 404.

| Endpoint | Auth | Rate limit | Behaviour |
|---|---|---|---|
| `GET /api/account/payments/methods` | signed in | none (read) | Enabled methods only, with the test label; `available: false` and a message when none. |
| `POST /api/account/appointments/{id}/payment-attempts` `{method}` | signed in | `payments-user` | Starts or resumes an attempt; returns `checkoutPath` (`…/checkout/{reference}#token=…`). Amount and currency always from the appointment. |
| `GET …/payment-attempts/current` | signed in | none (read) | The open attempt, else the newest. Read only: no provider call, never the checkout link. |
| `POST …/payment-attempts/{paymentId}/verify` | signed in | `payments-user` | Asks the provider; only its answer can confirm (the app's return confirms nothing). |
| `POST …/payment-attempts/{paymentId}/cancel` | signed in | `payments-user` | Abandons the open attempt and closes its checkout. |
| `GET /api/payments/simulated/checkout/{reference}` | anonymous | `payments-checkout` | Same static page for every reference; validates nothing. 404 when the simulator is disabled. |
| `POST …/checkout/{reference}/describe` `{token}` | anonymous | `payments-checkout` | Method, server amount and currency, expiry, test label. Unknown reference, wrong token, disabled: identical 404. |
| `POST …/checkout/{reference}/submit` `{token, action}` | anonymous | `payments-checkout` | `Pay`/`Decline`/`Cancel` (exact names). The simulator's signed callback goes in-process through `HandleCallbackAsync`; the answer never states a payment result. |
| `POST /api/payments/callbacks/{provider}` | anonymous | `payments-callback` | 204 (applied, no change, replay, unverified, not found: same empty answer), 400 rejected, 404 unknown provider, 503 + Retry-After when verification is unavailable. |

Account status codes: 401 not signed in; 403 not a regular user; 404 not found or not the user's appointment;
409 not awaiting a deposit, hold ended, settled, attempt limit; 400 invalid method; 503 + Retry-After when the
trusted database or the provider is unavailable.

- **Rate limits** (`Payments/PaymentRateLimits.cs`): fixed one-minute windows, no queue, 429 with Retry-After.
  `payments-user` 20 per user ID from the validated token; `payments-checkout` 30 and `payments-callback` 60 per
  connection peer address. No forwarded-for header is trusted (no forwarded-headers middleware). `UseRateLimiter`
  now runs after `UseAuthentication` (and before `UseAuthorization`); the existing per-IP auth limit is unchanged.
- **Input**: request types reject unknown JSON members (`JsonUnmappedMemberHandling.Disallow`), so a client
  amount, currency, user ID or any card or wallet credential is a 400, never ignored. Bodies are limited to 1 KB
  (account and checkout) and 4 KB (callbacks, also enforced while reading when no Content-Length is sent): 413.
- **Checkout page** (`Views/SimulatedCheckout/Index.cshtml`, `wwwroot/js/simulated-checkout.js`, `.css`): the
  token is in the URL fragment, which browsers do not send; the script reads it once, removes it from the
  address bar, and sends it only in POST bodies (`credentials: 'omit'`). Headers: `Cache-Control: no-store`,
  strict CSP (`default-src 'none'`, own script, style and fetch only, `frame-ancestors 'none'`),
  `X-Frame-Options: DENY`, `Referrer-Policy: no-referrer`, `nosniff`. After a choice the page shows a neutral
  message, then tries the fixed address `smartnutrition://payments/return`; when it cannot open (Expo Web, a
  desktop browser) the page stays on that message. The return address is never taken from the request.
- **Checkout providers**: `ISimulatedCheckoutProvider` (describe/submit) is implemented only by the simulator.
- **FR-063 guard**: while any simulated method is enabled, the isolated test deposit is refused, so the two
  deposit paths are never active together.

## Phase 5: background verification and reversal retries

No schema, migration, SQL or settings-file change. No new hosted service and no second hold sweeper.

### Architecture

- **One timer.** The FR-068 `AppointmentHoldSweeper` (the only one) runs a cycle every minute
  (`AppointmentHoldSweeper.RunCycleAsync`):
  1. the hold sweep, unchanged: one conditional `UPDATE` cancels expired PendingDeposit holds;
  2. then, only after the sweep has finished, `PaymentBackgroundProcessor.RunDueAsync`.
  A sweep failure is logged and the payment work still runs; a payment failure is logged and never affects the
  sweep. The sweep's SQL, its one-minute interval and the 30-minute hold rule are unchanged. The next cycle
  starts one minute after the previous one ends, as before; the payment work adds at most one bounded batch to
  a cycle.
- **`Payments/PaymentBackgroundProcessor.cs`** (singleton, not a hosted service):
  - verification first: `VerifyDueAttemptsAsync(VerificationBatchSize)` when its interval has passed;
  - then reversal retries: `RetryReversalsAsync(ReversalBatchSize)` when its interval has passed;
  - a new DI scope for each run, disposed at the end; `DepositPaymentService` is resolved from it;
  - runs of one instance never overlap (`SemaphoreSlim`, try-acquire): a run that finds the previous one still
    going is skipped, not queued;
  - no-op, without opening a scope, when no payment provider is registered (every method disabled, the
    deployed default) or the trusted connection is not configured;
  - each step's failure is logged (no connection details) and the step runs again at its next interval.
- **Per-record isolation** (`DepositPaymentService`): an unexpected error on one payment is logged and the rest
  of the batch continues. Its transaction was rolled back, so the payment is unchanged and is picked up again.
  Cancellation is never swallowed.

### Schedule and batch sizes (code defaults, `Payments:Background`, clamped, never rejected)

| Setting | Default | Allowed |
|---|---|---|
| `VerificationInterval` | 1 minute | 1–30 minutes (runs on the sweeper's one-minute tick) |
| `ReversalInterval` | 5 minutes | 1–60 minutes |
| `VerificationBatchSize` | 25 | 1–200 |
| `ReversalBatchSize` | 10 | 1–100 |

No settings file sets these; the defaults apply.

### Rules (unchanged from Phase 3, now scheduled)

- **Verification:** a Pending attempt is checked with its provider when it is past `AttemptExpiresAt` or has had
  no result for 60 seconds (`CallbackBackupDelay`). Only the provider's own status is applied; a callback or the
  app's return never replaces it. Unpaid and past expiry → Failed / Expired. Paid within the hold → Succeeded,
  then Booked. Paid after the hold, or for a cancelled or already-settled appointment → RefundPending (with
  the reason) and an immediate reversal attempt; the appointment is never booked. Provider unreachable → stays
  Pending, checked again next run.
- **Ordering with hold expiry:** the sweep of the same cycle has already cancelled expired holds before any of
  that cycle's payments is verified. Correctness does not depend on this order: the payment path rechecks the
  hold under the appointment lock and the database trigger refuses a late confirmation (`deposit_hold_expired`),
  so an expired hold is never booked either way.
- **Reversal retries:** RefundPending deposits without `RecordLostAt`, oldest `UpdatedAt` first (a failed
  attempt updates it, so the backlog rotates). Reversed only with a reversal reference; any other answer keeps
  RefundPending, adds one to `ReversalAttempts` and keeps the original `StatusReason`. Payments with
  `RecordLostAt` are never sent to the provider again. No UserID or Users row is read.
- **Several API instances:** each instance runs its own sweeper. The in-process lock does not protect across
  instances; duplicate work is made safe by the database: every change locks the appointment, then the payment,
  re-reads both and applies only from Pending (or RefundPending for a reversal), plus the unique indexes and
  triggers. A provider can still receive the same status check or reversal request twice; status checks are
  read-only, and reversal requests rely on the provider treating a repeated reversal of the same reference as
  the same reversal (the simulator does; a real provider needs an idempotency key in Phase B). **Not verified
  on PostgreSQL across sessions** (limitation 1 below).

### Tests (2026-12-14, no database access)

| Suite | Result |
|---|---|
| `PaymentBackgroundWorkerTests` (new) | 22 / 22 passed |
| Payment, appointment, availability and dietitian suites | 419 / 419 passed |
| Full .NET suite (excluding the live-database `FoodPhotoConfirmConcurrencyPostgres` test) | 1,293 / 1,293 passed |
| API build | 0 warnings, 0 errors |

Covered: a missed callback recovered by the background check and applied exactly once (also by a second
instance and a late callback); only the provider's status is applied; an expired unpaid attempt closed as
Expired after the sweep; a late payment never books and is reversed; the sweep completes before verification in
the same cycle (observed from the provider call); a failing sweep does not stop the payment work; provider
outage keeps Pending and a later run settles; failed reversals retried on the reversal interval with count and
reason kept; a "reversed" answer without a reference is not recorded; RecordLostAt payments never sent for
reversal; only two hosted services exist and Program registers one sweeper and no payment hosted service;
overlapping runs skipped; both batch limits; reversal backlog rotation; settings clamped; cancellation mid-run
leaves the attempt unchanged and releases the lock; host shutdown ends the sweeper; one failing payment (verify
and reverse) does not stop the batch; one scope per run, disposed, none when nothing is due; disabled methods and
missing trusted connection are no-ops; the production registrations build with no `Payments` section.

### Phase 5 limitations

- Verification picks the oldest due attempts first. Quiet unpaid attempts stay Pending until they expire, so
  with more than `VerificationBatchSize` of them, newer ones can wait until the older ones expire (at most the
  30-minute hold). There is no "last checked" column; adding one would be a schema change.
- The sweeper's cycle now includes the payment work, so a slow provider lengthens that cycle (bounded by the
  batch sizes); the hold rule itself never depends on the sweep's timing (API and trigger both refuse expired holds).
- Without `TrustedConnection` the sweeper does not start, so neither the sweep nor the payment work runs (as before).
- **The simulator supports one API instance only.** Its records live in the process's memory. A second
  instance with the simulator enabled would find none of the first instance's attempts, so its background
  check would close them as Failed / ProviderRecordLost and its reversal retries would mark them `RecordLostAt`.
  The simulator is allowed only in the single-instance Fr060Isolated environment; never run more than one API
  instance there with simulated methods enabled. Real providers (Phase B) keep their records themselves.

## Phase 6: Expo payment screens

Frontend only. No backend, schema, settings or service change; the simulator stays disabled.

### Flow

1. The pay screen (`src/app/appointments/pay.js`) mounts `src/components/OnlineDepositPayment.js`, which reads
   `GET /api/account/payments/methods` and then `GET …/payment-attempts/current`. A Pending attempt is
   verified once when the screen opens.
2. The user picks one of the methods the server returned (never assumed on the device) and taps
   "Continue to payment". The app sends `POST …/payment-attempts` with `{ method }` only. The same method
   resumes the open attempt (original expiry); the amount, currency and expiry shown always come from the
   response.
3. The returned `checkoutPath` is accepted only as `/api/payments/simulated/checkout/{reference}#token=…`, joined
   to the configured API base URL exactly as returned, opened once and dropped. It is never stored, logged or
   moved into a query string.
   - Native: `WebBrowser.openAuthSessionAsync(url, "smartnutrition://payments/return")`, as for Google sign-in.
     The returned URL is discarded.
   - Expo Web: a new tab (`opener` cleared). A blocked pop-up is reported; otherwise the app verifies when its
     tab becomes active again.
4. Whatever the browser result (return link, closed, cancelled, error), the app calls
   `POST …/payment-attempts/{paymentId}/verify`. Only a verified `Succeeded` with appointment `Booked` leads to
   the confirmation (`/appointments/{id}?confirmed=1`). Foreground events verify only after a checkout was
   opened, once, and never start a payment. One action runs at a time, so double taps send one request.
5. `src/app/payments/return.js` handles the fixed return link: it goes back to the pay screen (or the
   appointments list after a cold start) and reads nothing from the link.
6. The appointment screen shows the current attempt read-only (pending, declined, cancelled, being returned,
   manual check, returned), using the current-attempt endpoint.

States come from `src/lib/paymentUi.js` (`describeAttempt`). `RefundPending` with `recordLost` shows the
server's manual-check notice and is never called refunded or reversed. 503 and 429 show a retry message
(with `Retry-After`); 409 shows the server's reason (expired hold and attempt limit offer "Book again").
Payment POSTs are not retried automatically (`retry: false` in `src/api/http.js`).

**FR-063 compatibility:** when the methods endpoint reports no online method (the deployed default), the pay
screen shows the server's "not available" notice and keeps the existing isolated test deposit unchanged.
While online methods are enabled the test deposit is not offered (and the backend refuses it).

### Tests (2026-12-14, mocked API, no device)

| Check | Result |
|---|---|
| `src/lib/paymentUi.test.js` (new, scenarios 1–21) | 25 / 25 passed |
| Full frontend suite (`npm test`, includes FR-063/065/066/067/068 tests) | 578 / 578 passed |
| `npx expo export` Android, iOS, Web (to a temporary folder) | all three bundled, exit 0 |
| Lint / TypeScript | not configured in this project |

### Phase 6 limitations (for Phase 7)

- Not run on a phone or browser at the end of Phase 6 (Phase 7 later ran it on an iPhone; see "Phase 7"). The screen code (React components, `AppState`, the browser session) is
  covered by source checks and by the flow tests, not by rendering tests (no React test renderer in the project).
- The Metro fallback API address (`:8081`) forwards only `/api`; the checkout page's `/js` and `/css` files
  would not load through it. Use the direct API address (or the 5228 proxy) for the phone test.
- In Expo Go the `smartnutrition://` return link does not return to the app; closing the browser still
  verifies. A development build handles the link.
- iOS may show its "wants to use … to sign in" prompt before the auth session, as for Google sign-in.

### PostgreSQL verification limitations (Phase 3, still open)

The rollback-only PostgreSQL verification passed every planned scenario, but three things could not be verified
that way:

1. **Cross-session concurrency**: synthetic rows exist only in an uncommitted transaction, so no second session
   can race on them. Covered instead by the unique indexes, the triggers, the lock-then-recheck path and the
   observed `FOR UPDATE` order (appointment, then payment).
2. **Row-level security for user-scope reads**: ownership reads ran on the trusted connection in that harness.
3. **The public callback endpoint over HTTP against PostgreSQL**: callbacks were verified at the service level;
   the Phase 4 endpoint is covered by the in-memory endpoint tests only.

## FR-069 completion changes (2026-12-14)

| Gap | Change | Files |
|---|---|---|
| BR-059 method switching was possible only in the API; the app showed just "Continue payment" while an attempt was open | While an attempt is Pending, the pay screen offers **Pay with another method** (only other enabled methods, only while the hold runs). It starts an attempt with the new method; the server closes the open checkout first (Superseded) and never extends the hold. If the open attempt was paid meanwhile, the server refuses with "already confirmed" and the app shows the verified Succeeded deposit instead of opening anything. | `src/lib/paymentUi.js` (`canSwitchMethod`), `src/lib/paymentFlow.js` (`switchMethod`), `src/components/OnlineDepositPayment.js` |
| No way to give up an open attempt from the app (the backend `…/cancel` endpoint was not used) | **Cancel this payment** (after a confirmation dialog) calls `POST …/payment-attempts/{id}/cancel`. The server closes the checkout with the provider and applies the provider's status, so a payment completed just before is kept. Not retried automatically. | `src/api/payments.js` (`cancelPaymentAttempt`), `src/lib/paymentFlow.js` (`cancelAttempt`), `src/components/OnlineDepositPayment.js` |
| Clarification 5: `GET …/payment-attempts/current` returned the newest attempt, so a later failed or Refund pending payment could hide the settled deposit | The current attempt is now the open one, otherwise the settled deposit (Succeeded, or Refunded after a dietitian cancellation), otherwise the newest. Every attempt response carries `OtherPaymentsBeingReturned` (Refund pending deposits of the same appointment other than the one shown), so a payment being returned stays visible (BR-060). The app shows a note for it on the pay and appointment screens. No schema change. | `Payments/DepositPaymentService.cs`, `Payments/DepositPaymentModels.cs`, `Models/Payments/PaymentAttemptDtos.cs`, `src/lib/paymentUi.js` (`otherPaymentsNote`), `src/app/appointments/[appointmentId].js` |
| The simulated checkout offered only Pay / Decline / Cancel buttons | Method-specific simulated pages. **Card:** a test-only form (cardholder name, card number, expiry MM/YY, CVV) with formatting and validation in the page; only the listed test cards are accepted (4242 4242 4242 4242 and 5555 5555 5555 4444 approve, 4000 0000 0000 0002 declines), any other number, including a valid real card, is refused. The values are cleared before the choice is sent, after every outcome and when the page is left; the inputs have no `name`, autofill is off, the CVV is masked, there is no `<form>` and the CSP keeps `form-action 'none'`. Only `{ token, action }` is sent, and the backend rejects any other field (400, nothing changes). **Whish:** a simulated approval request (Approve / Reject / Cancel), no login, password or PIN. **OMT:** a display-only test payment reference with "Agent received the payment" / "Not paid" / Cancel. Persistence is unchanged: the choice goes through the same simulator, signed callback and provider verification, so a Succeeded deposit is recorded with the server amount, currency and method, and the appointment is confirmed only after verification. See the proposed BR-061 clarification in the business-rules addendum. | `Views/SimulatedCheckout/Index.cshtml`, `wwwroot/js/simulated-checkout.js`, `wwwroot/js/simulated-checkout-form.js` (new), `wwwroot/css/simulated-checkout.css`, `src/components/OnlineDepositPayment.js` (hint text); tests `src/lib/simulatedCheckoutForm.test.js` (new, 14: rules and the real page script on a fake DOM), `SimulatedCheckoutEndpointTests` (card and wallet fields refused; page markup rules), `CheckoutStaticAssetsTests` (new script served) |

Requirement check (Phase A), with the covering automated tests:

| Area | Where | Tests |
|---|---|---|
| Methods per environment; simulator only in verified Fr060Isolated | `PaymentMethodPlan.Resolve`, `SimulatedPaymentProvider` constructor | `SimulatedPaymentProviderTests`, `PaymentEndpointsTests` |
| Server amount and currency, Pending attempt, unique reference | `StartAttemptAsync`, `PlanAttemptAsync`, unique index, trigger | `DepositPaymentServiceTests`, `PaymentAttemptsSchemaTests` |
| Hold and expiry | FR-068 sweeper, attempt expiry = hold deadline | `DepositPaymentServiceTests`, `PaymentBackgroundWorkerTests` |
| Provider-authoritative verification; signed callbacks, replay, idempotency | `ApplyAsync`, `HandleCallbackAsync`, `PaymentCallbackEvents` | `DepositPaymentServiceTests`, `PaymentCallbackEndpointTests` |
| 10 attempts; retry, cancel, abandon, switch | `MaxAttemptsPerAppointment`, `CancelAttemptAsync`, Superseded path | `DepositPaymentServiceTests`, `paymentUi.test.js` 22–25 |
| One Pending attempt, one settled deposit; settled deposit kept | unique indexes, trigger, `SettledFirst`, current-attempt order | `DepositPaymentServiceTests` (settled-deposit tests), `paymentUi.test.js` 26 |
| Outage, background verification and reversal schedule | `PaymentBackgroundProcessor`, `AppointmentHoldSweeper.RunCycleAsync` | `PaymentBackgroundWorkerTests`, `paymentUi.test.js` 15, 25 |
| Late, duplicate, cancelled-appointment, wrong-amount payments; reversal | `ApplyPaidAsync`, `RetryReversalsAsync` | `DepositPaymentServiceTests` |
| Lost provider record, manual review | `PaymentRecordLoss`, database rules | `PaymentRecordLossTests`, `DepositPaymentServiceTests` |
| Status labels; never "booked" before a verified Succeeded | `describeAttempt`, `paymentStatusLabel` | `paymentUi.test.js` 11, 18, 27 |

## Phase 7: phone testing (iPhone, Expo Go, isolated project, 2026-12-14)

Setup: simulated Card, Whish and OMT enabled temporarily in `appsettings.Fr060Isolated.json` only (backup and SHA-256 checked; restored byte-for-byte afterwards, `c2d47cfe…`). `.env` unchanged throughout (`cba0fa14…`). One API in Fr060Isolated, the LAN proxy on 5228, Expo on 8081.

Fix made during Phase 7 (approved): in Fr060Isolated, `MapStaticAssets` answered gzip requests for the checkout page's JS and CSS with empty bodies, so the page stayed on "Loading the checkout…". `Program.cs` now calls `builder.WebHost.UseStaticWebAssets()` in Fr060Isolated only; covered by `CheckoutStaticAssetsTests` (6 tests).

Results. "User-confirmed" means the user reported the result on the phone; "database" means the isolated database showed the stated rows (read-only checks, no record changed).

| Scenario | Result | Evidence |
|---|---|---|
| A. Methods and labels | Passed (user-confirmed) | Card, Whish, OMT shown with "Test payment – no money moved" |
| B. Card success | Passed (user-confirmed, database) | `8e43a4a7…` Card Succeeded, appointment `59f58d9c…` Booked, callback Applied |
| C. Whish and OMT | Whish passed (user-confirmed, database); OMT user-confirmed only | `dfec470d…` Whish Succeeded, appointment `f9287d20…` Booked. No OMT payment row exists in the database |
| D. Declined | Passed (user-confirmed, database) | `e2e89fc4…` and `8873e46b…` Failed / Declined; a new attempt succeeded on the same appointment within its hold (`8e43a4a7…`) |
| E. Checkout cancelled | Passed (user-confirmed, database) | `bc3d1870…`, `51aa70e0…`, `ef852073…` Failed / Abandoned, callbacks Applied |
| F. Method switching | First run: user reported passed, **not evidenced** (no Superseded row; the app then had no switching control). Retested with the new control: **passed (user-confirmed, database)** | See "Simulated payment pages and switching" below: `aeb5b345…` and an earlier Card attempt on `4f025a6c…` Failed / Superseded when the method was changed |
| G. Hold expiry | Passed (user-confirmed, database) | `fe64c747…` and later `4289defc…`, `f48aee48…`, `3df68d56…` Cancelled by the sweeper at their deadlines and released; open attempt `1b01a83f…` closed Failed / Expired |
| Lost Pending attempt after an API restart | Passed (database) | `9e97cef9…` Failed / ProviderRecordLost after the API restart; its appointment was never Booked |
| H. Provider unavailable | Not tested on the phone | No approved outage switch; covered by automated tests only |
| X. Late payment after the hold (appointment `bd01ed04…`) | **User reported passed; not evidenced in the database** | See the note below: no payment attempt exists for that appointment |
| I. Late payment and lost reversal record | **Intentionally skipped by the user's decision (2026-12-14)** | See the note below |

Scenario I note: with the late window and forced reversal failure enabled, appointment `bd01ed04…` was booked at 18:59:42 UTC (hold until 19:29:42). The user reported the late-payment step as passed (late-payment message, appointment Cancelled, RefundPending / LateAfterHold, no reversal reference). The read-only check at 19:34:48 UTC (after the late window closed) found **no payment attempt for that appointment**: still 20 payments and 7 callback events, and the proxy log shows no start-attempt request for it. The appointment was Cancelled by the sweeper and never Booked. RefundPending / LateAfterHold, the forced reversal failure, RecordLostAt and manual review were therefore **not observed on a device**; they are covered by automated tests (`DepositPaymentServiceTests`, `PaymentRecordLossTests`, `PaymentBackgroundWorkerTests`) and the Phase 3 rollback-only PostgreSQL verification. The user cancelled Scenario I; no further attempt was made.

### Simulated payment pages and switching (second phone session, 2026-12-14, 20:10–20:33 UTC)

Setup: the same temporary settings change (simulated Card, Whish and OMT; `LatePaymentWindowEnabled` and `ForceReversalFailure` both **off**), only the API restarted (new pid; proxy and Expo kept running), Fr060Isolated with the isolated project `oyfkgluxjnflnppkijyb`. A read-only check before the restart found no Pending attempt and no appointment awaiting its deposit, so the restart could not lose an open checkout. Settings restored byte-for-byte afterwards.

"User-confirmed" means the user reported the result on the phone. "Database" means the read-only checks showed the stated rows. The credential scan covered each appointment's payment rows, callback events and the API and proxy logs. It searched for the test and refused card numbers, any 13–19-digit number, expiry `12/30`, CVV/CVC, card-number or cardholder keys, the test name, PIN, password, login or username keys, and phone-like numbers. **0 matches** everywhere. The `Payments` table has no card or wallet column.

| Test | User-confirmed (phone) | Database evidence |
|---|---|---|
| Card form: refused number `4111 1111 1111 1111` | Error shown in the page; nothing sent | Appointment `ca0d0c03…` has exactly one attempt, so the refused submission created none |
| Card form: decline test card `4000 0000 0000 0002` | Not reported | **No Failed / Declined attempt in this session.** The decline path through the new form is covered by automated tests only (`simulatedCheckoutForm.test.js` page 3); declines through the simulator were phone-tested earlier (scenario D) |
| Card form: approve test card `4242 4242 4242 4242` | Passed; appointment shown as Booked | `f71c2443…` Card / Simulated **Succeeded**, 27.50 USD, verified 20:18:39; callback Applied; appointment `ca0d0c03…` **Booked** |
| Whish simulated approval | Passed | `a16a6b3f…` Whish / Simulated **Succeeded**, 27.50 USD, verified 20:26:24; callback Applied; appointment `97b116ee…` **Booked** |
| OMT simulated agent payment | Passed | `6ad254b3…` OMT / Simulated **Succeeded**, 27.50 USD, verified 20:30:26; callback Applied; appointment `6ae55bab…` **Booked**. The Card attempt `aeb5b345…` opened first on the same appointment closed Failed / **Superseded** when the method was changed to OMT |
| Method switching and cancelling an open attempt | Passed | Appointment `4f025a6c…` (19:52–19:55 UTC): Card `15b95f54…` Failed / **Superseded**, Whish `da6d7658…` Failed / **Abandoned**, then OMT `aa17f7d2…` **Succeeded**, appointment Booked. Plus `aeb5b345…` Superseded above. The database cannot tell whether an Abandoned attempt came from the app's "Cancel this payment" or the checkout page's Cancel; the user reported the app control |

Each successful appointment has exactly one Succeeded deposit. No payment was attempted on an appointment that was already Booked, and no record was changed or deleted.

Observed behaviour worth keeping: cancelling iOS's "wants to use … to sign in" prompt leaves the attempt Pending (the checkout never opened); "Continue payment" reopens the same attempt and creates no duplicate.

All Phase 7 test appointments and payments are kept in the isolated database as evidence; none was deleted or edited.

## UC-10 and traceability (proposed SRS text; the SRS is not edited)

Numbering checked against SRS v0.2: it defines UC-01 to UC-09 only, so **UC-10** is free. The v0.1 draft's traceability table listed "UC-21 – Make Payment", which was never written as a use case and was dropped when v0.2 rebuilt the table; UC-10 replaces it. Suggested revision-history line: "UC-10 — Pay Appointment Deposit added; replaces the payment use case planned as UC-21 'Make Payment' in v0.1."

**UC-10 — Pay Appointment Deposit.** Primary actor: Regular User. Secondary actors: payment provider; System (background verification). Goal: pay the 50% deposit so the appointment is confirmed. Preconditions: the appointment was booked through UC-07, is awaiting its deposit and its hold has not ended. Trigger: UC-07 step 6, or the user opens an unpaid appointment from My appointments.

Main flow:
1. System shows the deposit (50% of the saved price, in its saved currency), the time the hold ends and the enabled methods.
2. User selects Card/Visa, Whish or OMT.
3. System creates a Pending attempt with a server-set amount and currency and a unique provider reference, and opens the provider's checkout.
4. User pays on the provider's checkout. No payment details are entered in SmartNutrition.
5. User returns to the app; the system asks the provider for the status.
6. The provider confirms payment of the correct amount and currency; the system records the deposit as Succeeded and books the appointment.
7. System shows the confirmation; reminders follow FR-066.

Alternative flows:
- A1 No method enabled: the system says online payment isn't available; no attempt is created.
- A2 Declined: Failed (Declined); the appointment stays unpaid; the user may retry with any enabled method while the hold runs (up to 10 attempts).
- A3 User cancels on the checkout, or with "Cancel this payment" in the app: Failed (Abandoned); continue as A2.
- A4 User leaves without finishing: the attempt stays Pending; "Continue payment" reopens the same attempt and the system re-checks it automatically.
- A5 Method changed: the open attempt is closed (Superseded) before a new one opens; a paid open attempt is kept.
- A6 Hold expires: the appointment is cancelled and the slot released; the open attempt is closed as Failed (Expired); no new attempt can start.
- A7 Provider unavailable: an error with a retry option; a Pending attempt is re-checked automatically and nothing recorded is lost (NFR-008).
- A8 Payment that can't confirm the appointment (late, duplicate, after cancellation, wrong amount or currency): Refund pending with that reason; never confirms the appointment; a void or refund is requested: Reversed when the provider confirms, otherwise it stays Refund pending, is retried and is shown to the user.
- A9 Provider record lost: a Pending attempt becomes Failed (provider record lost) and the user may retry while the hold runs; a Refund pending payment keeps its reason, records the time of loss, automatic reversal stops and it is kept for manual review, with no refund claimed.

Postconditions: success, exactly one successful deposit and the appointment is Booked; failure, the appointment is not booked and every attempt ends with a status and reason; always, no card or wallet data is stored. Business rules: BR-019, BR-020, BR-050 to BR-063. Prototype note: in Phase A the provider is simulated ("Test payment – no money moved") and runs in the isolated environment only; FR-070 records and receipts are not implemented.

UC-07 step 6 becomes: "User pays the required 50% deposit (UC-10)."

Traceability (SRS section 6 columns):

| Requirement ID | Related Use Case / Feature | Related Requirement (if any) | Verification Method |
|---|---|---|---|
| FR-069 | Payment Methods (use case: UC-10 — Pay Appointment Deposit; UC-07 — Book Dietitian Appointment) | FR-063, FR-068, FR-070; NFR-004, NFR-005, NFR-006, NFR-008; BR-019, BR-020, BR-050–BR-063 | Functional Test; Payment Integration Test (server-side verification, signed callbacks and replay, reversal); Failure/Integration Test (provider unavailable, lost provider record); Security Test (no card or wallet data) |
| FR-070 | Payment History and Receipts (use case: UC-10 — Pay Appointment Deposit, postcondition; history/receipt use case [To be completed]). **Status: CV, complete and verified for the isolated prototype scope (2026-12-15; `payment-history-fr070.md`).** | FR-068, FR-069; NFR-004, NFR-005; BR-061 | Functional Test; Access-control Test. To be defined when FR-070 is implemented. |

Proposed FR-069 clarification (not current SRS wording): "Card details are entered only on the payment provider's hosted checkout or through the provider's official mobile SDK. SmartNutrition does not collect, transmit or store card numbers, expiry dates, card security codes (CVV/CVC) or wallet credentials. A payment is treated as successful only after the SmartNutrition server confirms its status, amount and currency directly with the provider."

## Real payment provider dependencies (Phase B, not started)

The repository has no real gateway: no provider SDK in `package.json`, no gateway package in `SmartNutrition.csproj`, no merchant configuration or keys, and `PaymentMethodPlan.Resolve` refuses every provider value except `Simulated` and `Disabled` (tests check that `Stripe`, `Areeba` and other names are refused). Real Card/Visa entry therefore does **not** work. The app itself has no card form (BR-061); the simulated provider's checkout page shows a test-only card form that accepts only test card numbers and never sends or stores them (proposed BR-061 academic clarification).

To enable real Card/Visa entry later:
1. **Choose a card acquirer or gateway** that settles in Lebanon for the clinic's merchant account and offers a hosted checkout page or an official React Native/Expo SDK (for example a local acquirer's hosted payment page). This is a business decision.
2. **Open the merchant account** and obtain sandbox credentials: API key or merchant ID, webhook signing secret, and the sandbox hosted-checkout URLs. They go in server configuration or a secret store, never in the app, `.env` or the database.
3. **Implement one `IPaymentProvider`** for it (create checkout with server amount, currency, merchant reference = PaymentID, expiry = hold deadline; status lookup; cancel; void/refund; webhook signature check), allow its name in `PaymentMethodPlan.Resolve`, and test against the sandbox only.
4. **Whish:** needs Whish merchant onboarding and its official merchant API documentation (payment request or redirect, status lookup, callback signing).
5. **OMT:** stays disabled until OMT publishes official merchant documentation and a reliable verification method; its typical confirmation time may also need a business decision on the 30-minute hold (BR-052).

## Limitations (Phase A)

- The simulator keeps its records in memory: an API restart loses every open checkout (handled as ProviderRecordLost / manual review).
- The simulated Card form (refused and approved cards), Whish approval, OMT agent payment, method switching and cancelling were phone-tested on 2026-12-14 (see above). The decline test card on the new form and the returned-payment note were not phone-tested; they are covered by automated tests.
- The test card form exists only on the simulated provider page, in the isolated test environment. It is a demonstration, not card processing.
- Scenario H (provider outage) was not exercised on a device. Scenario I (late payment, lost reversal record) was intentionally skipped. Scenario X (late payment) was reported passed by the user, but the database has no attempt for it, so late-payment handling is evidenced by automated tests only.
- No real payment provider is integrated: no money can be collected, and real Card/Visa, Whish and OMT need the Phase B provider work listed above.
- The three PostgreSQL verification limitations above remain open.
- FR-070 (payment history, receipts, confirmation email) is CV for the isolated prototype scope (2026-12-15; `payment-history-fr070.md`).

## Deployment order and rollback

**Order:** `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` (base), `Scripts/ApplyAppointmentHoldTimestamp.sql` (FR-068), then `Scripts/ApplyPaymentAttempts.sql` (FR-069), each with separate approval, before deploying code that uses the new columns (including the FR-004 anonymise statement). `DatabaseMigrationRunner.TargetMigration` stays at `20261114105432_AddMealCatalogSeed`; migration history is not edited.

**Companion script safeguards:** one transaction; stops before any change if a provider reference is duplicated, an appointment has more than one Pending deposit, a status is unknown, or the FR-068 column is missing; fingerprints all appointments and exactly the 13 original payment columns before and after; on first application fails if any existing payment received a value in a new column; checks the trigger is still attached and the function kept its owner rights and `search_path`.

**Rollback (EF migration `Down`)** runs in one transaction and is **refused, changing nothing**, when any of these is true:

1. `public.protect_payment_write()` still contains the FR-069 rules. Restore the base function from `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` first: `Down` cannot restore triggers, and the FR-069 function reads the columns `Down` removes, so every payment write would otherwise fail.
2. Any payment is Pending, RefundPending or Reversed.
3. Any payment has a value in `StatusReason`, `AttemptExpiresAt`, `VerifiedAt`, `UpdatedAt` or `ReversalReference`, or a `ReversalAttempts` other than 0.
4. `PaymentCallbackEvents` contains any row.

So rollback is only possible before FR-069 has recorded anything, and payment history is never lost. When allowed, `Down` drops the callback table, the two new indexes and the new checks, restores the original status check, and drops the new columns.

## Tests (Phase 1)

`SmartNutrition.Tests/PaymentAttemptsSchemaTests.cs` (offline, no database), plus additions to `SmartNutrition.Tests/DeletionDatabaseTests.cs`. They check the model, indexes and checks; that the migration `Up` schema statements are identical to the companion script; the rollback guard; the live header and each existing rule block word for word; the new rules; the fingerprint columns; and the FR-004 statements. The database rules themselves are only proven by the later rollback-only PostgreSQL check on the isolated project.
