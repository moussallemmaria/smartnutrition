# FR-083 — Acceptance criteria and test matrix

**Status: CV (owner-accepted 2026-12-26).** Owner phone tests of the registration and subscription flows, and the redesigned Choose Plan and Plan Building screens, were checked and approved by the owner on 2026-12-26. Rows below keep their recorded status; Not Device-Tested, Blocked and Deferred rows remain limitations. Rules: [`../requirements/srs-addendum-fr083.md`](../requirements/srs-addendum-fr083.md). Report: [`subscription-management-fr083.md`](subscription-management-fr083.md).

**Evidence types:** **Auto** = automated tests (backend 551/551 related; frontend 913/913, latest run 2026-12-24). **PG** = PostgreSQL verifier on the isolated project, 2026-12-23. **Device** = owner-confirmed iPhone check. **Proxy** = request and status in the dev proxy log (no response bodies).

**Status values:** **Passed** (all required evidence present) · **Partially Verified** (some device evidence; part of the criterion not seen) · **Not Device-Tested** (automated or database evidence only) · **Blocked** (environment, data or dates prevent the check) · **Deferred** (excluded by an approved decision).

| ID | Criterion | Expected result | Evidence | Status |
|---|---|---|---|---|
| AC-01 | Email registration (202, no session) offers the plan choice | First sign-in with the registered email opens "Choose your SmartNutrition plan"; later sign-ins go to Home | Auto (`newRegistration`, `planChoiceUi`); Device; Proxy | Passed (first sign-in); later sign-in for that account not recorded → **Partially Verified** |
| AC-02 | Email registration with an immediate session (201) offers the plan choice | The completion screen shows "Choose your plan" | Auto (`planChoiceUi`) | **Not Device-Tested** (the isolated project returns 202) |
| AC-03 | Continue with Free | Profile setup, then Profile; no subscription or payment | Auto (`planChoiceUi`) | **Not Device-Tested** |
| AC-04 | Get Premium during onboarding | Profile setup first, then the Premium screen | Auto (`planChoiceUi`, `profileReturn`); Device; Proxy | **Passed** |
| AC-05 | Checkout before profile setup | "Finish setting up your profile before buying Premium." with Set up profile; no checkout created | Auto (`premiumSubscriptionUi`); Proxy (404 `user_not_found` before the fix) | **Not Device-Tested** (new message) |
| AC-06 | Google sign-up and sign-in (Option B) | Go to Home; Profile → Premium available | Auto (`newRegistration`, `planChoiceUi`) | **Not Device-Tested** for FR-083 |
| AC-07 | Existing users are not sent through onboarding | Sign-in goes to Home | Auto; Proxy (Admin sign-in → admin hub) | **Passed** |
| AC-08 | Purchase disclosures (M6) | USD 25 per month, manual renewal, cancel keeps Premium to the end, no automatic refund, simulated payments; shown before checkout | Auto (`premiumRenewalDisclosure`); Device | **Passed** |
| AC-09 | Card purchase activates Premium only after confirmation | Pending until the server confirms; then Premium with "Premium until" | Auto; PG (check 1); Device; Proxy | **Passed** (Card) |
| AC-10 | Whish and OMT purchases | Same as AC-09 | Auto (methods selectable, `premiumSubscriptionUi`) | **Not Device-Tested** |
| AC-11 | Declined, cancelled or expired checkout | User stays Free; no Premium | Auto (service and confirmation tests); PG (check 5, reversal) | **Not Device-Tested** |
| AC-12 | Activation is idempotent and trusted-only | Second confirm `AlreadyApplied`; activation without a verified payment refused | Auto (`SubscriptionActivationOrderTests`); PG (check 1, extras) | **Passed** (database level) |
| AC-13 | Status and Paid/Granted period history | Premium screen shows status, end date and periods marked Paid or Granted | Auto; PG (checks 1, 2, 6) | **Not Device-Tested** (history section) |
| AC-14 | Subscription payment in payment history | Listed with amount, currency, method, "Subscription" and status | Auto (FR-070 suites) | **Not Device-Tested** |
| AC-15 | Plan, period and source on subscription payments (A2) | — | — | **Deferred** (excluded by the owner) |
| AC-16 | Manual renewal in the 7-day window | Renew offered only when the server reports `canRenew`; extends by one month | Auto (`InRenewalWindow`, service tests) | **Blocked** (no account in its window) |
| AC-17 | Home renewal reminder (A3, M5) | Shown with the end date and "manual" wording only while `canRenew`; gone after renewal or cancellation | Auto (`premiumRenewalDisclosure`) | **Blocked** (available account expired, outside the window) |
| AC-18 | Cancel renewal and undo | Premium kept until the end date; undo restores renewal | Auto (service, `premiumSubscriptionUi`) | **Not Device-Tested** |
| AC-19 | Expired subscription | Shown as Expired; Free limits apply; new purchase starts a new subscription (C7) | Auto (service tests) | **Not Device-Tested** |
| AC-20 | Admin grant with reason | Grant extends by one month; reason required; audit entry | Auto (`AdminSubscriptionViewTests`, service); PG (check 2); Proxy (grant 200) | **Partially Verified** (on-screen result and audit entry not recorded) |
| AC-21 | Admin cancellation | Ends Premium immediately, no refund; audited | Auto; PG (check 3); Proxy (cancel 200) | **Partially Verified** |
| AC-22 | Only platform administrators; not on their own account | Other roles refused; own account refused | Auto | **Not Device-Tested** |
| AC-23 | Daily meal-change limit prompt | Change refused; current message; Get Premium → Premium screen; meal unchanged | Auto (`mealPlanUi`); Device | **Passed** |
| AC-24 | AI Assistant monthly limit prompt | Question refused; current message; Get Premium → Premium screen | Auto (`premiumUpgradePrompts`) | **Blocked** (no AI provider or credits) |
| AC-25 | Food Photo monthly limit prompt | Analysis refused; current message; Get Premium → Premium screen | Auto (`premiumUpgradePrompts`) | **Blocked** (no AI provider or credits) |
| AC-26 | Weekly report Premium restriction | Report locked; Get Premium → Premium screen | Auto (`premiumUpgradePrompts`); Device | **Passed** |
| AC-27 | Meal change on another day (Premium) | Refused for Free; dialog offers Get Premium | Auto (`mealPlanUi`) | **Not Device-Tested** |
| AC-28 | Free day on another day (Premium) | Refused for Free | Device (enforcement) | **Partially Verified** (upgrade navigation not confirmed; no link exists) |
| AC-29 | Deletion safeguards | No checkout while deletion is pending; pending subscription payment blocks anonymisation | Auto (`DeletionTrustedRetainedRecordsTests`, service); PG (check 4) | **Passed** (database level) |
| AC-30 | Direct access to subscription records | Regular users and anon cannot read period rows directly; platform administrators can; clinic administrators and dietitians cannot see subscription payments | PG (check 6: regular user, anon, platform administrator); clinic administrator and dietitian visibility by code review of FR-070 history rules only | **Partially Verified** (clinic administrator and dietitian not tested) |
| AC-31 | Confirmation email for a subscription payment (FR-070 rules) | Queued for a verified successful payment | Auto (FR-070 suites, payment-agnostic) | **Blocked** (no real email delivery) |
| AC-32 | Suspended user cannot purchase (M3, C6) | Refused when suspension is enabled | Auto | **Blocked** (suspension gates off by decision) |
| AC-33 | No promotions or free trial (D12, D13) | No promotional offers or trial | Code review | **Deferred** (excluded by decision; nothing to test) |
| AC-34 | FR-001 sign-up re-verification (C5) | Registration and sign-in still meet FR-001 after the onboarding change | Auto (`authUi`) | **Not Device-Tested** |

## Remaining device checks (smallest set)

1. AC-34 / AC-03 / AC-01: one new disposable email registration → Continue with Free → profile setup → Profile; sign out and in → Home.
2. AC-10 / AC-11: one Whish and one OMT success; one decline and one cancel.
3. AC-18 / AC-13 / AC-14: cancel renewal, undo; open Subscription History and the payment history entry.
4. AC-20 / AC-21 / AC-22: grant and cancel with a reason; open the audit log entry; confirm a clinic administrator cannot reach the admin subscription screen.
5. AC-05 / AC-27: Premium checkout from a profile-less account (message and Set up profile); another-day meal change dialog.
6. AC-06: Google sign-in → Home; Profile → Premium opens.

Blocked until data, dates or environment allow: AC-16, AC-17, AC-24, AC-25, AC-31, AC-32.
