# FR-083 Subscription Management (Free and Premium): business rules

**Status (updated 2026-12-24): business rules OWNER-APPROVED; implemented on the isolated prototype; FR-083 tracked as IT, final acceptance pending.** See the approval record (section 8) and [`subscription-management-fr083.md`](subscription-management-fr083.md).

> **Historical text.** The status bullets below and section 2 ("Current state") describe 2026-12-23, before implementation. They are kept as recorded. The business rules in sections 4 and 5 are unchanged.

**Original status (2026-12-23): business rules OWNER-APPROVED; implementation NOT approved and NOT started.**

- D1–D15, M1–M7 and clarifications C1–C8 below were approved by the project owner (Sarah) on 2026-12-23 after the decision review. This is approval of the **business rules only**.
- Implementation, schema changes, SQL execution and the SRS addendum each still need their own explicit approval. The technical blockers in section 6 remain open.
- FR-083 is **not implemented** and is not tracked as CV, IT or P. The SRS has not been changed.
- "FR-083" is a working label: SRS v0.2 ends at FR-082, so Subscription Management must be introduced as a new requirement through an SRS addendum, subject to approval (section 3).
- History: first prepared 2026-12-23 as an unapproved proposal with no prices; updated the same day with the owner's decisions and with corrections found in the decision review (marked *Corrected*).

## 1. Scope

One purchasable subscription: **Premium, one calendar month, USD 25**, paid through the existing **simulated** payment provider. A user moves from Free to Premium after a confirmed successful payment, keeps Premium for the paid month, may renew manually, and returns to Free when it ends. Platform administrators can grant, cancel and view subscriptions.

Out of scope: real-money payments, automatic renewal or recurring charges, other tiers or durations (no 3-month or annual plans), discounts, promotional banners, free trials.

**Simulated payment is never described as real-money payment** in the app, the reports or the SRS addendum.

## 2. Current state (verified in the code on 2026-12-23)

### Already implemented

| Area | Behaviour | Where |
|---|---|---|
| Plans | `SubscriptionPlans` seeded with **Free** and **Premium** only. No price, currency or billing-period column. | `Data/Model/BillingModel.cs`, `Data/Entities/BillingEntities.cs` |
| Entitlements | 13 `PlanEntitlements` per plan (e.g. AI assistant Free 5/month, food photos Free 3/month, one daily meal swap, weekly report Premium only). | `BillingModel.FeatureSeed` |
| Subscriptions | Columns: `UserID`, `SubscriptionPlanID`, `StartDate`, `EndDate` (dates only), `Status`. Statuses allowed: **Active, Expired, Cancelled** (`CK_Subscriptions_Status`). `StartDate <= EndDate`. At most **one Active** row per user (`IX_Subscriptions_OneActive`). | `BillingModel.cs`, `DomainRules.SubscriptionStatuses` |
| Plan resolution | A user is Premium when an **Active** row covers **today in the user's own time zone**; otherwise Free. Free users have **no** row. Access ends by date; nothing marks rows Expired, so an ended row stays `Active`. | `Billing/PlanAccess.cs`, `UserLocalCalendar.cs` |
| Access checks | Every gated feature reads `PlanAccess` per request; Free over-limit answers 402 and the app shows "Premium feature" prompts (budget, grocery, AI, photos, swaps, multi-day editing). | `Billing/`, controllers |
| Status API | `GET /api/account/subscription` returns plan code, `isPremium` and features; Profile shows a "Your plan" card. | `Billing/SubscriptionService.cs`, `src/api/subscription.js` |
| Development override | `DevelopmentPremium` (disabled by default; Development environment and an allowlist only) makes listed test accounts Premium without a row. | `Billing/DevelopmentPremiumOptions.cs`, `PlanAccessLoader.cs` |
| Payments | `Purpose` allows `Subscription`, and `CK_Payments_PurposeTarget` requires a `SubscriptionID` (and no appointment or clinic) for it. Payment statuses, provider reference uniqueness and reversal (`RefundPending` → `Reversed`) come from FR-069. | `BillingModel.cs` |
| Provider | FR-069 **simulated** provider for Card, Whish and OMT (`IPaymentProvider`, `SimulatedPaymentProvider`): checkout, provider status check, cancel checkout, reversal. **No real money.** FR-069 lists "Premium subscription payments" as out of scope. | `Payments/` |
| Payment rules in the database | `protect_payment_write` requires the trusted backend for payment writes and enforces deposit-specific rules (50% amount, appointment hold); there are no subscription-payment rules. | FR-069 report |
| History | *Corrected:* the payer's FR-070 history already lists their own payments of every purpose, labelled "Subscription" for subscription payments; details and receipts are built around appointments and fees, so there is no subscription period detail. Dietitians see only deposits for their appointments; clinic administrators only their clinic's records. | `Payments/PaymentHistoryService.cs` |
| Admin audit | `AdminAuditService` records action, resource and before/after values. *Corrected:* there is no separate reason field. | `Admin/AdminAuditService.cs` |
| Deletion | FR-004 anonymises subscriptions and payments (references cleared). *Corrected:* unresolved deposits do not block a deletion **request**; the billing step fails with `payment_reversal_pending` and is retried on later runs until the payments are settled. | `Docs/implementation/deletion-fr004.md`, `Deletion/` |
| Currencies | Clinic platform fees and the payment default are **USD**. | `PlatformFees/PlatformFeeService.cs`, `BillingEntities.cs` |

### Not implemented

- No application code creates, activates, renews or cancels a `Subscriptions` row (only tests insert them).
- No price, purchase screen, subscription checkout, cancellation, or administrator subscription screen.
- No `Pending` subscription status, no subscription source, no record of a user's cancellation.

## 3. SRS implications

1. **New requirement by addendum.** SRS v0.2 (2026-12-12) has 82 FRs and ends at FR-082 (Goal Modification). The older `…Premium_Original_Title_Style.docx` used FR-083 for Goal Modification, so that numbering is not valid for subscriptions (see `Docs/requirements/srs-numbering-baseline.md`). Subscription Management must be added as a new requirement through an SRS addendum, subject to approval; the SRS is not changed yet.
2. **SRS placeholders.** The addendum should also fill in "Free and Premium Access Levels" and "Premium Meal-Plan Editing" (both "[Rule statement pending team definition]") and the Subscription use case ("[To be completed]").
3. FR-016 to FR-030 already define what Free and Premium get; they do not change.

## 4. Owner-approved business decisions (2026-12-23)

| # | Decision (approved) | Affects |
|---|---|---|
| D1 | **Payment provider:** the existing simulated providers only: Card, Whish and OMT. No real-money transactions in this FYP; any real payment integration needs separate approval in a future phase. | Payment flow, docs |
| D2 | **Tier and price:** one Premium tier and one subscription option only: **one month, USD 25**. No 3-month or annual plans. | Database (price), backend, frontend |
| D3 | **Currency:** USD only. | Database, backend |
| D4 | **Duration:** one calendar month in the user's local dates; the end date is inclusive. Start = the local day payment is confirmed; end = the same day next month minus one, capped at that month's last day. | Backend |
| D5 | **Renewal:** manual only, no automatic charges. A user may renew during the **7 days before** the current subscription ends; early renewal **extends the existing subscription by one calendar month** (new payment linked to it). If the subscription has already ended, the old subscription is **closed** and a **new Pending** subscription is created, activated only after confirmed successful payment. | Backend, database |
| D6 | **Cancellation.** *User cancellation:* allowed at any time; it stops future renewal and does **not** remove Premium. Premium stays until the end of the paid period; nothing renews automatically. *Administrator cancellation (D9):* takes effect **immediately**, ending Premium on that day. The two are distinct actions. Neither gives a refund (D7). | Backend, database, frontend |
| D7 | **Refunds:** none once the period has started, except the automatic reversals of duplicate, late or invalid payments that the existing FR-069 flow supports. | Payment flow, docs |
| D8 | **Activation:** a **Pending** subscription is created at checkout. Premium is activated only when the payment provider confirms a successful payment, by the trusted backend. Activation is idempotent and protected against duplicate or untrusted activation; the app's return from checkout never activates Premium. | Database, backend, payment flow |
| D9 | **Administrator actions:** only **platform administrators** may grant or cancel Premium; clinic administrators and dietitians cannot. A grant lasts **one calendar month**. A **mandatory reason** is required for grants and cancellations. Every action is recorded in the admin audit log. The existing restriction against administrators acting on their own accounts is kept. Each subscription is marked **Paid** or **Granted**. | Database (source), backend, admin frontend, docs |
| D10 | **Upgrade during an active meal plan:** Premium features are available immediately after activation. The current meal plan is unchanged; advanced adaptation applies to the next generated plan. No forced regeneration, redirect or planning lock. When Premium ends, Free restrictions apply to new requests and previously generated plans stay readable. | Frontend wording |
| D11 | **Registration:** Premium is offered during registration; the user may skip it and start Free. | Frontend, backend (sign-up flow) |
| D12 | **Promotions:** no discounts, codes or promotional banners. The existing upgrade prompts stay. | Frontend |
| D13 | **Free trial:** none. | — |
| D14 | **Test accounts:** `fr081.premium@example.test` and the existing Free test accounts are preserved. The development Premium override stays development-only and off by default. User Secrets are not modified. The approved read-only count of existing subscriptions on the isolated project runs before implementation. All new subscription testing uses the isolated project. | Testing, docs |
| D15 | **History and deletion:** users see subscription payments in their existing payment history, with plan, period start and end, and Paid or Granted source. Platform administrators can view subscription records. Clinic administrators and dietitians cannot see subscription payments. Confirmation emails follow the existing FR-070 rules and email settings. No new checkout while account deletion is pending. Open checkouts are cancelled during deletion processing. Pending payments must be resolved before anonymisation. Active paid periods are not refunded on account deletion. | Backend (history, deletion), frontend, docs |

### Additional decisions (approved)

| # | Decision (approved) |
|---|---|
| M1 | Only regular users can purchase Premium. |
| M2 | No purchases while an account-deletion request is pending. |
| M3 | Suspended users cannot purchase Premium; existing Premium time continues and is not paused or extended. |
| M4 | A subscription checkout expires after **15 minutes**. |
| M5 | In-app renewal reminder only, within the 7-day renewal window; no email reminder. |
| M6 | The upgrade screen clearly discloses: simulated payment, one-month duration, manual renewal, and the refund policy. |
| M7 | A valid real subscription takes precedence over the development-only Premium override. |

## 5. Clarifications (owner-approved 2026-12-23)

The decision review raised eight points from combining the approved decisions with the current code. The owner agreed with all eight recommended answers:

| # | Clarification (approved) | Affects |
|---|---|---|
| C1 | A user who cancelled may still **renew** during the 7-day renewal window, or **undo** the cancellation, before the subscription ends. | Backend, frontend |
| C2 | A user's cancellation is **recorded separately** (its own field); the subscription stays `Active`, with Premium, until its end date. | Database (new field), backend |
| C3 | An admin grant to a user who **already has Premium extends** the current subscription by one calendar month, recorded as **Granted**. | Database, backend, admin frontend |
| C4 | An admin cancellation **ends Premium immediately**, with **no refund** of a paid month (consistent with D7). | Backend, docs |
| C5 | The Premium offer appears **after the account is created, during onboarding**, with **Skip** leading to Free. FR-001 sign-up is CV, so its flow must be re-verified after the change. | Frontend, FR-001 re-verification |
| C6 | The suspended-user purchase restriction (M3) applies **when the suspension functionality is enabled**; the suspension gates stay off by the existing owner decision. | Backend |
| C7 | An ended subscription is marked **`Expired`** when it is closed before a new purchase (not `Cancelled`). | Backend |
| C8 | Granted months appear in a **separate Subscription History section** (they have no payment); paid months also appear in payment history (D15). | Backend, frontend |

## 6. Technical blockers and risks (open; not resolved by the business approval)

1. **FR-004 payment anonymisation (blocker).** Deletion runs its SQL through the API's default database login, but every payment write requires the trusted backend login (`payment_writes_require_trusted_backend`). Anonymising a user who has payment rows therefore fails and is retried indefinitely. Subscriptions add payment rows for many more users. This must be addressed (trusted login for billing statements, or a dedicated deletion role) before subscription deletion can work.
2. **Subscription payment validation and activation protection (blocker).** Database rules must be designed and reviewed for: the amount equal to the plan price in USD; allowed status changes; provider reference required; one open checkout per user; Pending → Active only through the trusted backend after a verified payment; and no Premium before payment. The Pending status, these rules and their tests must land together.
3. **Ended subscriptions and the one-Active constraint (blocker).** Ended rows stay `Active`, so a new purchase after a lapse would violate `IX_Subscriptions_OneActive` unless the old row is closed in the same transaction (D5).
4. **Schema changes by approved SQL script only.** Each schema change (Pending status, price, Paid/Granted source, user-cancellation record, payment rules) goes through an owner-approved SQL script on the isolated project only, shown before execution.
5. **Pinned migration.** `TargetMigration` stays `20261114105432_AddMealCatalogSeed`; EF model changes follow the FR-069 pattern.
6. **Price storage.** D2 fixes USD 25; where it is stored (a price column on the Premium plan, or server configuration) is a technical choice for the Phase 1 review. The plan column is recommended so the backend, receipts and database rules read one value.
7. **Simulated-payment wording.** Every screen, report and the SRS addendum must state that payments are simulated.
8. **Paid and Granted months in one subscription (C3, C8).** An extension can add a Granted month to a Paid subscription (and a paid renewal can extend a granted one), so a single Paid/Granted value on the subscription row cannot describe every month. The design must record the source per period (for example per extension record, linked to its payment or its audit entry) to support the Subscription History section. If that needs a new table, it requires approval before it is created.

## 7. Implementation sequence (each step needs its own approval)

| Step | Work |
|---|---|
| 0 | Resolve the FR-004 trusted-login question (blocker 1) and the per-period source design (risk 8); write the SRS addendum |
| 1 | Approved read-only count of existing subscriptions on the isolated project (D14) |
| 2 | Phase 1 SQL script, shown before any run: Pending status, price, Paid/Granted source per period, user-cancellation field, one-open-checkout rule, subscription payment and activation rules; EF model and script invariant tests |
| 3 | Backend: checkout (15-minute expiry), provider-confirmed activation, expiry of unpaid checkouts, renewal in the window and after a lapse, user cancellation, admin grant and cancellation with reason and audit, purchase refusal for non-users, suspended users and pending deletion, deletion steps |
| 4 | Payment history subscription detail and receipts (D15); separate Subscription History section including granted months (C8) |
| 5 | Mobile: onboarding offer after account creation with Skip (then FR-001 re-verification), upgrade screen with the M6 disclosures, checkout and return, "Premium until" with renewal and cancellation, in-app reminder, existing prompts |
| 6 | End-to-end checks on the isolated project and on devices; documentation; status decision |
| B | Real payment provider: separate future approval |

## 8. Approval record

| Item | Status |
|---|---|
| D1–D15 business decisions | **Approved** by the owner, 2026-12-23 |
| M1–M7 additional decisions | **Approved** by the owner, 2026-12-23 |
| C1–C8 clarifications | **Approved** by the owner, 2026-12-23 |
| Section 6 technical blockers | *Original (2026-12-23):* open. *Update (2026-12-24):* addressed in the implementation — blocker 1 by the trusted-login RetainedRecords deletion step; blocker 2 by the database payment and activation rules; blocker 3 by closing a lapsed subscription as Expired (C7); risk 8 by per-period Paid/Granted source. Verified by automated tests and the isolated PostgreSQL verifier (2026-12-23). |
| SRS addendum | *Original:* not written. *Update (2026-12-24):* written as [`../requirements/srs-addendum-fr083.md`](../requirements/srs-addendum-fr083.md); pending owner review. The SRS `.docx` is not edited. |
| Implementation (section 7) | *Original:* not approved. *Update:* steps approved and carried out one at a time by the owner during 2026-12-23 and 2026-12-24 (isolated project only); the Phase 1 SQL script was applied to `oyfkgluxjnflnppkijyb` with owner approval on 2026-12-23. |
| FR-083 status | *Original:* not implemented. *Update (2026-12-24):* **IT** — implemented; device acceptance pending ([`fr083-acceptance-test-matrix.md`](fr083-acceptance-test-matrix.md)). Not CV. |

### Later owner decisions (2026-12-24)

These add to the approved rules above; they do not change D1–D15, M1–M7 or C1–C8.

| Decision | Effect |
|---|---|
| **Option B — Google sign-in** | Google sign-up and sign-in go directly to Home. Google users upgrade later through Profile → Premium. The registration offer (D11, C5) applies to email registration. Reason: no reliable new-account signal exists for Google, and a timestamp heuristic was rejected. |
| **A1 — purchase disclosures** | Approved and implemented (M6 wording on the Premium screen). |
| **A2 — plan, period and source on subscription payments in payment history** | **Excluded** by the owner. Not implemented. Payment history keeps amount, currency, method, purpose and status; the Premium screen's subscription history shows periods with their Paid or Granted source (C8). |
| **A3 — in-app renewal reminder** | Approved and implemented (M5, Home reminder driven by the server's `canRenew`). |
| **Upgrade prompts** | Approved and implemented: meal change, AI assistant limit, food photo limit and weekly report link to Profile → Premium. |
