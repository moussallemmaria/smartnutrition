# SRS addendum: FR-083 Subscription Management (Free and Premium)

**Status:** business rules approved by the owner on 2026-12-23 (D1–D15, M1–M7, C1–C8); later scope decisions recorded below. Implementation in progress; **final acceptance pending** (see [`fr083-acceptance-test-matrix.md`](../implementation/fr083-acceptance-test-matrix.md)).
**Not yet in the SRS.** The SRS v0.2 baseline (`Software_Requirements_Specification_Smart_Nutrition_v0.2_Merged_2026-12-12.docx`, 82 FRs) has deliberately not been edited. FR-083 continues after FR-082.
**Rule identifiers:** the approved D, M and C identifiers from [`fr083-business-rules-proposal.md`](../implementation/fr083-business-rules-proposal.md) are kept as approved; they have not been renumbered into the BR series.
**Related FRs:** FR-017 (Subscription), FR-018–FR-024 (plan access), FR-001 (Register & Sign In), FR-004 (Deletion), FR-069 (Payment methods), FR-070 (Payment history), FR-077 (System administration).

## 1. Requirement

**FR-083 Subscription Management (Must, Regular User; Platform Administrator for management).**
- **User level:** the user shall be able to view their plan, buy Premium, renew it manually, cancel renewal and undo that cancellation.
- **Administrator level:** a platform administrator shall be able to grant or cancel Premium for a regular user, with a reason.
- **System level:** Premium is activated only after the payment provider confirms a successful payment, through the trusted backend.

**All payments are simulated.** In this final-year project the payment methods are the existing simulated providers (Card, Whish and OMT, FR-069). No real money is charged; every purchase screen says so.

## 2. Functional scope

| Area | Scope |
|---|---|
| Plans | Free, and one Premium tier: **USD 25 for one calendar month** (D2, D3). No other durations. |
| Registration (D11, C5) | After an **email** registration, the app offers "Choose your SmartNutrition plan": **Get Premium** or **Continue with Free**. The choice is optional; Free creates no subscription or payment. |
| Google sign-in (Option B) | Google sign-up and sign-in go **directly to Home**. Google users can upgrade later through **Profile → Premium**. Reason: Supabase Auth gives no reliable "new account" signal, and a timestamp guess was rejected. |
| Purchase | Profile → Premium shows status, price and terms, then a simulated checkout with Card, Whish or OMT. A checkout is Pending and expires after 15 minutes (M4). |
| Activation (D8) | Premium starts only when the trusted backend confirms a successful payment with the provider. Returning to the app never activates Premium. Activation is idempotent. |
| Renewal (D5, M5) | Manual only; no automatic charges. Allowed during the 7 days that end on the end date; it extends the subscription by one calendar month. After a lapse, a new purchase starts a new subscription. An in-app reminder appears during the renewal window; there is no email reminder. |
| Cancellation (D6, C1, C2) | The user may cancel renewal at any time; Premium stays until the end date. The user may undo the cancellation, or still renew in the window, before the end. |
| Administration (D9, C3, C4) | Only platform administrators may grant (one calendar month; extends existing Premium) or cancel (ends Premium immediately, no refund) a regular user's Premium. A reason is mandatory; each action is audited. Administrators cannot act on their own account. |
| History (D15, C8) | The Premium screen shows the subscription period history, each period marked **Paid** or **Granted**. Paid subscription payments also appear in the existing payment history (FR-070). Granted months have no payment and appear only in the subscription history. |
| Restrictions and upgrade navigation (D10, D12) | Free limits stay enforced by the server. Upgrade prompts link to the existing Profile → Premium screen; a blocked action never runs. |
| Deletion (D15, M2) | No checkout while account deletion is pending. A pending subscription payment blocks anonymisation until it is resolved. Paid periods are not refunded on deletion. |

## 3. Business rules (approved 2026-12-23)

The full text of D1–D15, M1–M7 and C1–C8 is in [`fr083-business-rules-proposal.md`](../implementation/fr083-business-rules-proposal.md) section 4–5. In summary:

| ID | Rule |
|---|---|
| D1 | Simulated providers only (Card, Whish, OMT); no real-money transactions. |
| D2 / D3 | One Premium tier, one month, USD 25; USD only. |
| D4 | One calendar month in local dates; end date inclusive. |
| D5 | Manual renewal in the 7 days before the end; early renewal extends by one month; after a lapse a new Pending subscription. |
| D6 | User cancellation stops renewal and keeps Premium to the end; administrator cancellation ends Premium immediately. |
| D7 | No refunds once a period has started, except FR-069's automatic reversals of duplicate, late or invalid payments. |
| D8 | Pending at checkout; Active only after a provider-confirmed payment, by the trusted backend; idempotent. |
| D9 | Platform administrators only; one-month grants; mandatory reason; audited; not on their own account; Paid or Granted source. |
| D10 | Premium applies immediately; the current meal plan is unchanged; advanced adaptation applies to the next plan. |
| D11 | Premium offered at registration; the user may skip it (see Option B for Google). |
| D12 / D13 | No promotions, discount codes or promotional banners; no free trial. Existing upgrade prompts stay. |
| D14 | Test accounts preserved; development Premium override development-only and off by default; isolated project for testing. |
| D15 | History, administrator visibility, emails per FR-070, and deletion safeguards as in section 2. |
| M1–M7 | Regular users only; no purchase while deletion is pending; suspended users cannot purchase (when suspension is enabled); 15-minute checkout; in-app reminder only; upgrade screen disclosures; a real subscription takes precedence over the development override. |
| C1–C8 | Renew or undo after cancelling; cancellation recorded separately while Active; grant extends; admin cancel immediate with no refund; offer after account creation with Skip; suspension restriction only when enabled; ended subscription marked Expired; Granted months in a separate history. |

## 4. Acceptance criteria

1. A new email registration is offered the Free/Premium choice; Free continues to profile setup without a subscription or payment; Premium leads to profile setup and then the Premium screen.
2. Google sign-up and sign-in go to Home; Profile → Premium remains available.
3. The Premium screen shows the price (USD 25 per month), manual renewal, cancellation and refund terms, and that payments are simulated, before checkout.
4. Premium becomes active only after a confirmed successful payment; a declined, cancelled or expired checkout leaves the user on Free.
5. The user sees status, "Premium until" and Paid/Granted period history.
6. Renewal is possible only in the 7-day window and extends by one month; a reminder appears in that window.
7. Cancelling renewal keeps Premium until the end date; undo restores renewal.
8. Platform administrators can grant and cancel with a mandatory reason, audited; other roles cannot.
9. Free limits stay enforced; upgrade prompts open Profile → Premium and never run the blocked action.
10. Deletion and pending-payment safeguards hold.

The per-criterion evidence and status are in [`fr083-acceptance-test-matrix.md`](../implementation/fr083-acceptance-test-matrix.md).

## 5. Exclusions and deferred items

| Item | Decision |
|---|---|
| Real payment provider | Excluded; needs a separate future approval (D1). |
| Promotions, discount codes, free trial | Excluded (D12, D13). |
| Automatic renewal or charging | Excluded (D5). |
| Plan choice for Google sign-up | Excluded by Option B. A reliable solution would need a stored server-side "plan choice offered" fact (backend and migration). |
| **A2** — plan, period and source details on subscription payments in payment history | **Excluded by the owner.** Payment history shows amount, currency, method, purpose ("Subscription") and status; the Premium screen's subscription history shows the periods and their Paid/Granted source. |
| Email renewal reminder | Excluded (M5). |
| Suspension purchase restriction | Implemented; inactive while the suspension gates stay off (C6). |
