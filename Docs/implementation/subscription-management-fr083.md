# FR-083 — Subscription Management (Free and Premium)

**Status: CV (owner-accepted 2026-12-26).** Earlier status: IT (implemented; device acceptance pending). Final acceptance remains pending the owner's decision after the remaining device checks (see [`fr083-acceptance-test-matrix.md`](fr083-acceptance-test-matrix.md)).
- **Requirement and rules:** [`../requirements/srs-addendum-fr083.md`](../requirements/srs-addendum-fr083.md) and [`fr083-business-rules-proposal.md`](fr083-business-rules-proposal.md) (D1–D15, M1–M7, C1–C8, approved 2026-12-23).
- **Scope:** isolated prototype only (Supabase project `oyfkgluxjnflnppkijyb`). The shared project was not used.
- **Payments are simulated.** No real money is charged.
- **Not committed:** all work is uncommitted; commits need owner approval.

## Architecture

- **Server is the source of truth.** The app shows only what `GET /api/account/subscription/premium` returns (status, end date, `canRenew`, `renewalCancelled`, price, Paid/Granted periods) and offers only the actions the server allows.
- **Checkout:** `POST /api/account/subscription/checkout` (or `/renew`) creates a Pending subscription and a Pending payment, and returns a simulated checkout link (FR-069 provider). One open checkout per user; it expires after 15 minutes (`SubscriptionCheckoutSweeper`).
- **Activation:** `POST …/checkout/{paymentId}/confirm` asks the provider about the payment. Only a provider-confirmed success activates Premium, through the trusted backend login. The succeeded payment is saved before activation (`SaveSucceededPaymentFirstAsync`), and a second confirm is idempotent (`AlreadyApplied`).
- **Periods:** each month is a `SubscriptionPeriods` row with `Source` Paid (linked to its payment) or Granted (administrator and reason, no payment).
- **Cancellation:** `POST …/cancel` and `…/undo-cancel` set or clear the separate user-cancellation field; the subscription stays Active until its end date (C2).
- **Administration:** `api/admin/users/{userId}/subscription` (view, `grant`, `cancel`), platform administrators only, mandatory reason, admin audit entries.
- **Deletion:** a Pending subscription payment blocks anonymisation; periods and subscriptions are removed in the RetainedRecords step, which runs as the trusted backend login.

## Files

| Area | Files |
|---|---|
| Backend (new) | `Billing/SubscriptionManagementService.cs`, `Billing/SubscriptionOperations.cs`, `Billing/SubscriptionCheckoutSweeper.cs`, `Controllers/PremiumSubscriptionController.cs` (user and admin controllers), `Deletion/RetainedRecordsDatabase.cs` |
| Backend (changed) | `Data/ApplicationDbContext.cs`, `Data/DomainRules.cs`, `Data/Entities/BillingEntities.cs`, `Data/Model/BillingModel.cs`, `Deletion/DeletionSql.cs`, `Deletion/PostgresDeletionStepExecutor.cs`, `Payments/DepositPaymentService.cs`, `Program.cs` |
| Database | Migration `20261223184551_AddSubscriptionManagement` (+ Designer, model snapshot); `Scripts/ProposedFr083SubscriptionManagement.sql` (applied to the isolated project); `Scripts/RollbackProposedFr083SubscriptionManagement.sql` (not run against data; its guard refused, see below). `TargetMigration` stays `20261114105432_AddMealCatalogSeed`. |
| Frontend (new) | `src/app/profile/subscription.js`, `src/app/choose-plan.js`, `src/app/admin/user-subscription.js`, `src/api/premiumSubscription.js`, `src/api/adminSubscription.js`, `src/lib/premiumSubscriptionUi.js`, `src/lib/adminSubscriptionUi.js`, `src/lib/planChoiceUi.js`, `src/lib/newRegistration.js` |
| Frontend (changed) | `src/app/sign-up.js`, `src/app/sign-in.js`, `src/session.js`, `src/app/profile/edit.js`, `src/app/profile/index.js`, `src/app/admin/users.js`, `src/app/home.js`, `src/app/plan.js`, `src/app/assistant/index.js`, `src/app/food-photo/index.js`, `src/app/weekly-report/index.js`, `src/api/assistant.js`, `src/api/foodPhoto.js`, `src/lib/assistantUi.js`, `src/lib/foodPhotoUi.js`, `src/lib/mealPlanUi.js`, `src/lib/profileReturn.js`, `package.json` |
| Backend tests | `SubscriptionManagementServiceTests`, `SubscriptionOperationsTests`, `SubscriptionPaymentIntegrationTests`, `SubscriptionActivationOrderTests`, `SubscriptionManagementSchemaTests`, `AdminSubscriptionViewTests`, `DeletionTrustedRetainedRecordsTests`; updated schema and deletion tests |
| Frontend tests | `premiumSubscriptionUi`, `adminSubscriptionUi`, `planChoiceUi`, `newRegistration`, `premiumUpgradePrompts`, `premiumRenewalDisclosure` (new); `authUi`, `mealPlanUi`, `profileReturn` (updated) |

Some changed frontend files (for example `home.js`, `plan.js`, `profile/index.js`) also carry earlier, non-FR-083 uncommitted work.

## Frontend behaviour added during device testing (2026-12-24)

| Change | Reason |
|---|---|
| Plan choice after email registration; one-time device marker so the first sign-in after a 202 (no-session) registration opens the plan choice | A 202 registration has no session, so the choice could not be shown at sign-up. |
| Get Premium goes to profile setup first (`/profile/edit?returnTo=premium`), then the Premium screen; `user_not_found` shows "Finish setting up your profile before buying Premium." with **Set up profile** | Checkout needs the `Users` record created by the first profile save (device finding: 404 `user_not_found`). |
| Premium-specific "unavailable" wording; Card, Whish and OMT selectable for upgrade and renewal | The API had started with no payment methods configured. |
| Upgrade prompts with **Get Premium** → `/profile/subscription` for the daily meal change, AI assistant limit, food photo limit and weekly report; the outdated "Premium can't be bought in the app yet" is no longer shown | Device finding on the meal-change banner; audit of other restrictions. |
| A1: price, manual renewal, cancellation and refund terms above the pay buttons | M6. |
| A3: Home "Renew Premium" reminder while the server reports `canRenew` | M5. |

## Verification

### Automated

| Suite | Result |
|---|---|
| Related backend tests (FR-083 and affected suites; Postgres and User Secrets tests excluded by filter) | **551/551 passed** |
| Full frontend suite (latest run, 2026-12-24, after A1 and A3) | **913/913 passed** |

### PostgreSQL (isolated project `oyfkgluxjnflnppkijyb` only, 2026-12-23)

The approved script `ProposedFr083SubscriptionManagement.sql` was applied (COMMIT). A disposable-account verifier then ran with a fake provider:

| Check | Result |
|---|---|
| 1 Paid confirmation: Succeeded and verified payment; Active subscription; one Paid period linked to the payment; second confirm `AlreadyApplied` | PASS |
| 2 Admin grant: Active; one Granted period with administrator and reason, no payment; one audit entry | PASS |
| 3 Admin cancellation: Cancelled, Premium ended, scheduled end kept | PASS |
| 4 Deletion blocked by a Pending subscription payment (`payment_reversal_pending`) | PASS |
| 5 Refund reversal: payment Reversed (AmountMismatch), subscription Cancelled, no period | PASS |
| 6 Direct `SubscriptionPeriods` read denied to a regular user and anon; platform administrator and API history work | PASS |
| Extra: activation without a verified payment refused (`subscription_activation_requires_verified_payment`) | PASS |
| Extra: Paid period for an unpaid payment refused (`paid_period_requires_verified_payment`) | PASS |
| Extra: Active subscription without a period refused (`active_subscription_requires_period`) | PASS |
| Preserved data: non-test subscriptions 1 → 1 (Active 1 → 1); only the 5 disposable accounts added | PASS |

The rollback script's guard correctly refused to run while `SubscriptionPeriods` holds rows (history would be lost); it was not forced.

### Device (owner, iPhone, isolated API, simulated payment methods enabled at API startup)

Evidence types: **owner-confirmed** (reported by the owner) and **proxy log** (request and status only; the log has no response bodies or method names).

| Check | Evidence | Result |
|---|---|---|
| Email registration (202, no session) → first sign-in → plan choice → Get Premium → profile setup → Premium screen | Owner-confirmed; proxy log (sign-up 202, sign-in 200, `PUT /api/profile` 200, Premium overview 200) | Passed |
| Card checkout and server confirmation | Owner-confirmed Card selection; proxy log (3 checkouts 200, 3 simulator submits 200, 3 confirms 200) | Passed for at least one Card purchase; outcomes of each attempt not recorded |
| Purchase terms (A1) on the Premium screen | Owner-confirmed | Passed |
| Daily meal-change limit: blocked, updated message, Get Premium → Premium screen, meal unchanged | Owner-confirmed | Passed |
| Weekly report: Get Premium → Premium screen | Owner-confirmed | Passed |
| Free day on another day refused for Free | Owner-confirmed | Passed (enforcement); upgrade navigation **not confirmed** |
| Admin grant and admin cancel | Proxy log (`grant` 200, `cancel` 200) | Requests succeeded; on-screen result and audit entry not recorded |
| Existing account sign-in goes to Home | Proxy log (Admin account sign-in, admin hub loaded) | Passed |

## Limitations and environment-blocked checks

- **Renewal window and Home reminder (A3):** not device-verified. The available account is expired and outside the 7-day window; testing it needs dated test data, which requires a separately approved database change.
- **AI Assistant and Food Photo upgrade prompts:** automated only. Device checks are blocked because no AI provider or credits are configured.
- **201 immediate-session registration path:** automated only; the isolated project's sign-ups return 202.
- **Whish and OMT** purchases, declined, cancelled and expired checkouts, user cancel and undo, and payment history for a subscription payment: not device-verified.
- **Emails:** confirmation emails follow FR-070 for any verified successful payment; real delivery was not tested (no real emails).
- **Suspension (M3):** implemented; not verifiable while the suspension gates are off.
- **Google (Option B):** no plan choice for Google sign-ups, by decision.
- **A2 (excluded):** payment history does not show plan, period or source for subscription payments.
- **Backend wording:** some server texts still end with "Premium can't be bought in the app yet."; the app removes or replaces that sentence. The adaptive personalisation text with that sentence is not displayed by the app.
- **Simulator side effects:** enabling the simulated methods also enables simulated appointment deposits and refuses the FR-063 isolated test deposit; simulated checkouts are kept in memory (single API instance; a restart closes open checkouts).
- **Optional, not done:** upgrade links for free days on other days, budget and grocery.
