# FR-001 – FR-082 implementation status (canonical)

**Baseline:** full FR/NFR inspection of 2026-12-15 on `master` (HEAD `54995a1` plus the uncommitted FR-069/FR-070 work), reconciled against the 53-CV audit of 2026-12-14. Earlier: SRS numbering alignment and the independent FR-001–040 verification.  
**SRS source of truth:** `Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_v0.2_Merged_2026-12-12.docx` (82 FRs, 12 NFRs; checked 2026-12-15). [`srs-numbering-baseline.md`](../requirements/srs-numbering-baseline.md) still names the older Desktop tables and is stale on that point.  
**FR-001–040 evidence matrix:** [`fr-verification-fr001-fr040.md`](fr-verification-fr001-fr040.md) — do not trust older Complete claims without that matrix.  
**Repo SRS `.docx`:** outdated copy; do not use its FR-037+ summary numbering.  
**Related feature docs:** files under `Docs/implementation/`.

**Status meanings**

| Status | Meaning |
|---|---|
| **CV** | Complete and verified — AC satisfied in code and covered by tests that assert those criteria. |
| **IT** | Implemented but insufficiently tested. |
| **P** | Partially implemented — one or more AC or system-level criteria unmet. |
| **M** | Missing. |
| **B** | Blocked by product decision, data, or external dependency. |
| **Out of Scope** | Explicitly removed (not a live FR id). |
| **Pending Approval** | Scripts/code ready; shared/production apply needs approval. |

**Pinned migration (do not change):** `DatabaseMigrationRunner.TargetMigration` = `20261114105432_AddMealCatalogSeed`. Later migrations/scripts for quotas, retention, and FoodLog uniqueness are **not** auto-applied by `migrate-database`.

**Numbering note:** Approved detailed tables: Allergies **FR-037**, Photo Analysis **FR-040**, Confirmation **FR-041**. Ingredient-level Budget Planning is not a live FR id; restaurant budgets remain **FR-028**.

**Approved product decisions (preserve)**

| Topic | Decision |
|---|---|
| FR-004 | 30-day deletion waiting period. Permanent deletion processing **disabled** outside approved isolated hosts. |
| FR-006 | Simulated body-assessment AI provider is intentional (no real composition estimates). |
| Guest | Limited guest experience (landing/auth/intro); no full dietitian booking. |
| FR-023 | Free: **5** AI questions per calendar month. Premium unlimited. |
| FR-024 | Free: **3** Food Photo Analyses per calendar month (`PendingConfirmation` \| `Confirmed`). Premium unlimited. |
| Quotas | No `FeatureUsageEvents`. Restaurant recommendations have no numeric monthly Free cap. |

---

## Executive summary

### Status totals (82 FRs) — updated 2026-12-23 (FR-010, FR-012, FR-021, FR-061 and FR-062 IT → CV; FR-052 and FR-054 P → CV; later FR-003 IT → CV; 2026-12-26: FR-006 P → CV and FR-023, FR-024, FR-058 IT → CV)

| Status | Count | FRs |
|---|---:|---|
| **CV** | 82 | FR-001–FR-082 |
| **IT** | 0 | — |
| **P** | 0 | — |
| **M** | 0 | — |
| **Total** | **82** | 82 + 0 + 0 + 0 = 82; each FR appears exactly once |

*2026-12-26 (owner-approved status update: FR-006, FR-023, FR-024, FR-058 → CV; FR-083 → CV, addendum):*
- **FR-023, FR-024, FR-058 IT → CV.** Owner phone tests on the isolated project (2026-12-25/26): AI assistant and food photo analysis, including the Free-plan limits (5 questions, 3 analyses a month), off-topic refusals not counted, the Get Premium button at the limit, and a non-food photo rejected without using the allowance. The OFF_TOPIC and no-food fixes are covered by automated tests (`NutritionAssistantRefusalMarkerTests`, `FoodPhotoAnalysisServiceTests.NoFood`). Limitations kept: the Free limits rely on `UsageLimit` values on each host (SQL still Pending Approval for other hosts); a real AI provider with credits is required.
- **FR-006 P → CV.** Owner phone test (2026-12-25) after AI credits were added: the real vision provider (Option A, approved 2026-12-22) returned the assessment as expected. Limitation kept: the simulated provider remains the fallback when no provider is configured, and it does **not** produce body-composition estimates.
- **FR-083 IT → CV** (addendum, outside the 82 totals). Owner phone tests of registration and subscription flows, plus the redesigned Choose Plan screen and Plan Building screen, checked and approved by the owner on 2026-12-26. Items marked Not Device-Tested, Blocked or Deferred in [`fr083-acceptance-test-matrix.md`](fr083-acceptance-test-matrix.md) stay as recorded there.
- Automated results on 2026-12-26: backend safe suite 2,576/2,576; frontend 962/962.

*2026-12-24 (FR-083 added as an addendum requirement, IT):*
- **FR-083 Subscription Management → IT** (implemented; device acceptance pending). It is outside the 82-FR SRS v0.2 baseline, so it is tracked separately (see "Addendum requirements" below) and the 82-FR totals above are unchanged.
- **Evidence so far:** related backend tests 551/551; frontend 913/913; isolated PostgreSQL verifier all checks PASS (2026-12-23); owner iPhone checks for email onboarding, Card purchase, purchase terms, meal-change and weekly-report upgrade prompts.
- **Not CV:** remaining device checks and environment-blocked items are listed in [`fr083-acceptance-test-matrix.md`](fr083-acceptance-test-matrix.md). Final acceptance remains pending the owner's decision.

*2026-12-23 (FR-010 IT → CV, with an owner-accepted verification exception):*
- **FR-010 → CV.** The SRS wording is unchanged: user-level "The user shall be able to generate a personalized nutrition and meal plan based on their needs."; system-level "The system shall generate a plan using the user's nutritional assessment, goals, allergies, preferences, dislikes, medical-condition requirements, activity information, budget, meal frequency, and other applicable profile information."; acceptance criterion "The system produces a personalized plan consistent with the user's recorded nutritional requirements and restrictions."
  - **Verified implementation:** plan generation uses the nutritional assessment, goals, allergies, preferences, dislikes, medical requirements, activity, budget and meal frequency. Budget-aware ranking (soft, after the hard rules, only when every eligible meal of a slot type is priced) is used in first-plan generation, adaptive plan generation and meal swaps (FR-021). The core acceptance criterion, a personalized plan consistent with the recorded nutritional requirements and restrictions, is satisfied.
  - **Automated (re-run 2026-12-23):** backend meal-plan, generator, adaptive and budget tests 156/156 (0 skipped); budget-specific backend tests 37/37; frontend `mealPlanUi` + `budgetUi` 24/24.
- **Accepted verification exception — real-price budget ranking (owner-accepted, 2026-12-23):** the budget-aware ranking is implemented in first-plan generation, adaptive plan generation and meal swaps, and covered by automated tests, but it has **not** been verified against real prices: the isolated `FoodPrices` table has **0** records (read-only aggregate check 2026-12-23: 0 rows; 0 of the 66 foods used by active meals priced; the 2 saved profile budgets are USD). The automated budget tests use in-memory test prices. Budget ranking is a **soft preference, not a hard spending cap**: the application does **not** guarantee that a full day's meals cost less than or equal to the user's daily budget. Real-price budget ranking is not claimed as verified. The project owner accepts this outstanding limitation and approves CV on the core SRS acceptance criterion and the completed implementation and testing.
- **Rationale:** the acceptance criterion is met and tested; budget is one system-level input whose logic is implemented and tested, and its only missing evidence is real price data, which is not available and must not be invented.
- **Totals:** CV 77 · IT 4 · P 1 · M 0.

*2026-12-23 (FR-054 verified on the phone, P → CV, under the owner-accepted deviation):*
- **FR-054 → CV** because the owner-approved behaviour (recorded in the deviation note below) is implemented and phone-verified, and the deviation is explicitly accepted. The original SRS wording is unchanged, and the SRS full main-application access lock is **not** claimed as implemented.
  - **Phone (owner, isolated project, 2026-12-23), all five checks passed:** (1) app launch opened Home with the renewal reminder, with no forced lock or redirect; (2) opening Plan redirected to the planning review; (3) Food Log, AI Assistant, Appointments and Progress remained accessible; (4) Profile and Settings remained accessible; (5) after completing the questionnaire and generating the next plan, Plan opened the new plan normally.
  - **Automated:** frontend 37/37 and backend 18/18.
  - FR-052 is unchanged (CV, with its own deviation).
- **Totals:** CV 76 · IT 5 · P 1 · M 0.

*2026-12-23 (FR-054 owner-accepted deviation recorded; stays P):*
- **Owner-accepted deviation (2026-12-23):** The project owner explicitly approves the current FR-054 behaviour, although it differs from the SRS access-lock requirement: the owner has chosen to keep the main application accessible after period completion. The SRS is **not** rewritten; the original wording stays the reference and the difference is recorded here.
  - **Original SRS requirement (unchanged):** user-level "The user shall complete the required planning questionnaire before accessing the main application after a planning period ends." System-level "The system shall restrict access to the main application after a planning period ends until the required next-plan questionnaire has been completed. The user shall retain access to profile and application settings." Acceptance criterion: "A user with an expired planning period cannot access the main application until completing the required questionnaire but can still access profile and application settings." UC-06 restriction: "The user cannot access the main application until the required planning questionnaire is completed, but profile and application settings remain accessible." BR-014: "After a planning period ends, the user must complete the required next-plan questionnaire before accessing the main application." BR-015: "Profile and application settings remain accessible while the main application is locked by the planning review requirement."
  - **Approved behaviour:** (1) after the planning period ends, Home remains accessible and displays the renewal reminder; (2) the Plan screen redirects the user to the planning review; (3) other main screens remain accessible, including Food Log, AI Assistant, Appointments and Progress; (4) Profile and Settings remain accessible; (5) generating the next meal plan restores normal planning access; (6) the app does not force a full-screen planning lock and does not redirect the user automatically on launch.
  - **Difference:** the SRS locks the whole main application until the questionnaire is completed; the approved behaviour restricts only the Plan screen (until the next plan is generated) and keeps every other main screen open. The SRS lock is **not** implemented and is not claimed as implemented. The server still reports `mainAppLocked`; `src/lib/mainAppLock.js` and its tests remain in the repository, unused by the layout.
  - **Rationale:** the owner has chosen to keep the main application accessible after period completion, consistent with the 2026-12-08 product decision, its reaffirmation when the restored lock was reverted on 2026-12-22, and the FR-052 owner-accepted deviation of 2026-12-23.
  - **Verification still outstanding (FR-054 stays P until done):** a phone test on the isolated project with a plan whose period has ended: (1) on launch the app opens Home with the renewal reminder, with no forced lock or redirect; (2) opening Plan redirects to the planning review; (3) Food Log, AI Assistant, Appointments and Progress open normally; (4) Profile and Settings open normally; (5) after the questionnaire and generating the next plan, Plan opens the new plan normally. Automated evidence so far (re-run 2026-12-23): frontend 37/37 (`mainAppLock`, `adaptivePlanUi`, `homeToday`) and backend 18/18 (adaptive plan, plan expiry, next-plan tests); these cover the review status and the reminder, not access restriction.
  - **Scope:** FR-054 only. FR-052 (CV, with its own owner-accepted deviation) is unchanged.
- **Totals unchanged:** CV 75 · IT 5 · P 2 · M 0.

*2026-12-23 (FR-052 verified on the phone, P → CV, under the owner-accepted deviation):*
- **FR-052 → CV** because the owner-approved behaviour (recorded in the deviation note below) is fully implemented and verified, and the deviation is explicitly accepted. The original SRS wording is unchanged, and the SRS acceptance criterion (planning review presented automatically on the next app open) is **not** claimed as implemented.
  - **Phone (owner, isolated project, 2026-12-23), all six checks passed:** (1) the period-completion notification was received; (2) Home displayed "Time to renew your meal plan"; (3) Renew opened the planning-review screen; (4) opening Plan opened the planning review; (5) closing and reopening the app returned to Home without a forced planning lock; (6) completing the questionnaire generated the next meal plan.
  - **Automated:** frontend 41/41 and backend 24/24.
  - FR-054 is unchanged.
- **Totals:** CV 75 · IT 5 · P 2 · M 0.

*2026-12-23 (FR-052 owner-accepted deviation recorded; stays P):*
- **Owner-accepted deviation (2026-12-23):** The project owner explicitly approves the implemented FR-052 behaviour, although it differs from the SRS acceptance criterion. The SRS is **not** rewritten; the original wording stays the reference and the difference is recorded here.
  - **Original SRS requirement (unchanged):** user-level "The user shall be notified when their current planning period is complete and it is time to prepare the next plan." System-level "After the final day of the selected planning period, the system shall activate the next-planning process when the user next opens the application." Acceptance criterion: "After the planning period ends, the planning-review screen is presented when the user next accesses the main application."
  - **Approved behaviour:** when the planning period ends the user receives a notification ("Your planning period is complete", 09:00 local the morning after the last day, when notifications are allowed). Home shows the renewal reminder "Time to renew your meal plan"; selecting **Renew** opens the planning review. Opening the Plan screen also opens the planning review. The app does **not** force the user into the planning-review screen on the next launch; the forced planning lock and redirect stay removed.
  - **Difference:** the review is offered and reached in one tap (Renew, or Plan) instead of being presented automatically on the next app open.
  - **Rationale:** the owner's product decision of 2026-12-08, reaffirmed when the restored lock was reverted on 2026-12-22: on period end the user is reminded and guided to the review rather than taken out of the main app automatically.
  - **Verification still outstanding (FR-052 stays P until done):** a phone test on the isolated project with a plan whose period has ended: (1) the period-end notification appears; (2) tapping it opens the app, and Home shows "Time to renew your meal plan"; (3) Renew opens the planning review; (4) opening Plan opens the planning review; (5) the app does not force the review on launch; (6) the questionnaire leads to the next plan. Automated evidence so far: frontend 41/41 (`planPeriodReminder`, `adaptivePlanUi`, `homeToday`, `mainAppLock`) and backend 24/24 (adaptive plan, plan expiry, assessment review, next-plan tests), re-run 2026-12-23.
  - **Scope:** FR-052 only. FR-054 is not changed or decided by this deviation.
- **Totals unchanged:** CV 74 · IT 5 · P 3 · M 0.

*2026-12-23 (FR-021 verified on the phone, IT → CV):*
- **FR-021 → CV** (isolated prototype scope, with the accepted budget exception below). The SRS acceptance criterion is "A Premium user can replace more than one meal on the same day"; replacements must respect the user's restrictions.
  - **Trigger fix first:** the second swap of a day returned 500 (`42703 could not identify column "TimeZone" in record data type`) because `enforce_meal_swap()` read the loop record as `(quota_row)."…"`. Corrected to `quota_row."…"` in `Scripts/ApplyMealSwapQuotaTrigger.sql` and `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`; the approved minimal `Scripts/FixMealSwapQuotaRecordFields.sql` (function body only, pre/postconditions) was applied once to the isolated project and the live body re-checked. Script invariant tests guard the syntax and the quota rules (static checks; the in-memory tests do not run PostgreSQL triggers).
  - **Phone (owner, isolated project):** a Premium user replaced Lunch, Dinner and Drinks on the same day; the selected replacements persisted after closing and reopening the app; the options respected the user's dietary restrictions; Breakfast and Snack correctly showed the no-eligible-alternatives message.
  - **Free user:** after the Breakfast change used the daily allowance, Lunch was blocked with the Premium subscription message.
  - **Automated:** related backend (script invariants, FR-017, FR-021 swap, allowance, restriction and budget tests) 34/34; frontend `mealPlanUi` + `mealSelectionUi` 29/29.
- **Accepted verification exception — budget-aware ranking:** the budget-aware swap ranking is implemented and covered by automated tests, but it has **not** been verified against real prices: the isolated database has no usable current `FoodPrices` data. Real-price budget ranking is not claimed as verified; it stays blocked on data together with FR-010.
- **Totals:** CV 74 · IT 5 · P 3 · M 0.

*2026-12-23 (FR-061 verified, IT → CV):*
- **FR-061 → CV** (isolated prototype scope). The SRS acceptance criterion is "A dietitian can access the permitted information of their assigned clients"; the system-level requirement covers client information, nutrition, plans, appointments and progress according to access permissions.
  - **Phone (owner, isolated project):** Clients screen loaded. A test client with a Booked appointment appeared under Ready to assign. Add to my clients created an Active assignment, and the client moved to Active.
  - **Client detail:** showed the real client name. Overview showed the assignment, allergies, dietary preferences and cuisines. Nutrition, Plans and Progress showed correct empty states (no assessment, plans or progress records for this client). Appointments showed the Booked online appointment. No email was exposed.
  - **End assignment:** asked for confirmation and then ended it. The client returned to Ready to assign because the Booked appointment still exists.
  - **Automated:** `DietitianClientManagementServiceTests` 22/22 and `dietitianClientUi.test.js` 6/6. The script-location test needs the default build layout; it passes from a correctly placed build folder.
- **`ProposedAssignedClientPublicNames.sql` was not executed.** The real client name still appeared on the isolated project, so the script is not required for FR-061 acceptance. It stays an optional hardening step for hosts with the restrictive `users_select` policy, and needs separate approval.
- **Totals:** CV 73 · IT 6 · P 3 · M 0.

*2026-12-23 (FR-062 verified, IT → CV):*
- **FR-062 → CV** (isolated prototype scope). The SRS acceptance criterion is "A dietitian can create, modify, and remove available appointment times".
  - Owner-confirmed on the phone, repeatedly during earlier feature testing: create, edit and remove availability, with the changes shown correctly.
  - Automated (re-run 2026-12-23): `DietitianAvailabilityServiceTests` + `AvailabilityEligibilityTests` 24/24 (create, update and remove own slot; other dietitians' slots, unauthenticated and regular users rejected; invalid, past and overlapping ranges rejected; booked appointments block edit and remove); `dietitianAvailabilityUi.test.js` 15/15.
- **Totals:** CV 72 · IT 7 · P 3 · M 0.

*2026-12-23 (FR-012 verified on the phone, IT → CV):*
- **FR-012 → CV.** On the phone (isolated project): Breakfast, Lunch, Snack, Dinner and Drink displayed; daily water target, calories and macros displayed.
  - Changing meals per day from 4 to 5 and back to 4 expired the active plan (profile-change expiry), a replacement plan could be generated, and it used the four-meal setting with Snack.
  - Automated evidence: `src/lib/dailyScheduleFr012.test.js` (1/1), `MealPlanServiceTests.DailySchedule.cs` (4 cases) and `MealPlanServiceTests.ProfileChangeExpiry.cs` (5 tests); related backend 227/227.
- **Limitation (optional, not an FR-012 blocker):** expired plans and their days, meals, FoodLogs and WaterLogs are preserved, but there is no Previous Plans screen or API to open one. Only the current plan is served (`GET /api/meal-plans/current`). Progress and weekly reports still count the expired plan's days up to the day it expired.
- **Totals:** CV 71 · IT 8 · P 3 · M 0.

*2026-12-22 (remaining IT/P pass: FR-021 P → IT; FR-052 / FR-054 stay P):*
- **FR-052 / FR-054 stay P** (owner decision). The root-layout planning-review lock was added and then **reverted on request**, so the 2026-12-08 product decision is kept: the app opens on Home with the renew-plan reminder, and Plan opens the review. The SRS acceptance criteria (review shown automatically; main app locked) are therefore not implemented. `src/lib/mainAppLock.js` is kept unchanged and unused by the layout.
- **FR-021 → IT / B.** Swaps now use the same saved budget and real `FoodPrices` ranking as FR-010 (`SuggestReplacements(..., budget)`: soft, after the hard rules, only when every candidate is priced). Blocked on real prices, like FR-010.
- **FR-012 stays IT.** A new `src/lib/dailyScheduleFr012.test.js` shows every day carries breakfast, lunch, snack, dinner, drink, the water target, calories and macros. Only a phone look at one full day remains.
  - *Phone check (2026-12-22):* breakfast, lunch, dinner, drink, water, calories and macros shown. No snack, which is **by design** for 3 meals a day (FR-011 meals-per-day; `MealPlanRules.LayoutFor`: Snack slots only at 4–6 meals).
  - New `MealPlanServiceTests.DailySchedule.cs` (4 cases: default and 3 → no snack; 4 → 1; 6 → 3, each with 3 options). Meal-plan tests 125/125.
  - **Remaining:** set 4+ meals a day, generate a new plan and confirm the Snack slot shows.
  - *2026-12-23:* a meals-per-day (or budget / cuisine) profile change now expires the active plan, so a new plan can be generated right away. See [`goal-modification-fr082.md`](goal-modification-fr082.md). No status change.
- **FR-003, FR-058, FR-061, FR-062 stay IT.** No code gaps found in this pass.
  - FR-003: a two-device check.
  - FR-058: provider credit (no AI calls made).
  - FR-061: dietitian device check plus `ProposedAssignedClientPublicNames.sql` (not applied; needs approval).
  - FR-062: dietitian device check.
- **Tests:** backend meal-plan, adaptive and grocery 140/140 (2 new); frontend 838/838 plus the new FR-012 file 1/1; backend build 0 errors, 0 warnings.
- **Totals:** CV 70 · IT 9 · P 3 · M 0.

*2026-12-22 (FR-010 budget ranking implemented, P → IT / B):*
- **FR-010 → IT**, blocked on data (**B**: no real `FoodPrices`). The SRS acceptance criterion (a personalized plan consistent with the recorded nutritional requirements and restrictions) was already met and tested. The one unmet system-level input, budget, is now implemented. Home plan generation (first plan, `MealPlanService.GenerateAsync`; and later Home plans, `AdaptiveMealPlanService`) passes the saved FR-002 budget (`UserProfiles.DailyBudget` / `BudgetCurrency`) into ranking. Meal cost is calculated from `MealIngredients` and the latest `FoodPrices` in the budget's currency effective on the plan's start date. Meals over their slot's share of the daily budget rank behind meals within it. This is a soft step after the hard restriction filter. It applies to a slot type only when every eligible meal is fully priced. Missing prices are never treated as zero, and there is no currency conversion.
- **Automated:** 7 new tests (`MealPlanServiceTests.BudgetRanking.cs`); meal-plan tests 120/120; planning, adaptive, grocery, budget, favorites, assessment, profile and analytics 283/283; frontend 838/838; backend build 0 errors, 0 warnings.
- **Blocker:** the catalog has no price data. No seed, migration data or import script writes `FoodPrices`; the table was previously found empty on the isolated project (not re-queried; no SQL run). With no prices, ranking is correctly not applied, so budget ranking is unverified with real data. **To close:** real, sourced per-100 g prices (`Source = Recorded`) in the user's budget currency for every catalog food, imported with approval; then one live plan check.
- **Totals:** CV 70 · IT 8 · P 4 · M 0. See [`meal-plan-fr010.md`](meal-plan-fr010.md).
- *Real-price check (same day):*
  - WFP Lebanon food prices (HDX, CC BY-IGO) are genuine but end on 2022-03-15, LBP only, and are raw or dry retail packs; the catalog is mostly cooked forms.
  - The MoET weekly supermarket PDFs found for 2026 return 404.
  - **Nothing imported; no SQL.** FR-010 stays **IT / B**.
  - The adaptive Home path now has its own budget test (138/138 meal-plan, adaptive and grocery).

*2026-12-22 (FR-004 verified, P → CV):*
- **FR-004 → CV** (isolated prototype scope, approved with the permanent-processing exception). Google-only accounts now re-confirm through the existing Google OAuth PKCE flow; email/password accounts re-enter their password; the server still requires a token issued within 5 minutes.
- **Automated:** frontend 73/73 (new `deletionReauth.test.js`, 12 tests); backend deletion and auth suites 114/114; `DeletionJwtPipelineTests` 8/8 (3 added); backend build 0 errors.
- **Live phone (iPhone, isolated project):** email/password request (30-day schedule), usable while pending, pending kept after restart, cancel, cancel kept after restart; Google re-confirmation created the request, cancel succeeded, still signed in and still cancelled after force-close.
- **Exception:** permanent deletion processing is implemented but has **not** been executed or verified against PostgreSQL, Supabase Storage or Supabase Auth; it stays disabled outside the dedicated deletion lab. No permanent deletion has been performed.
- **Totals:** CV 70 · IT 7 · P 5 · M 0. See [`deletion-fr004.md`](deletion-fr004.md).

*2026-12-22 (FR-002 verified, P → CV):*
- **FR-002 → CV** (isolated prototype scope). Approved scope: budget entry, storage, display and editing are FR-002; budget use for restaurant recommendations is FR-028; home-plan budget ranking is FR-010 and not an FR-002 blocker.
- **Automated:** new `ProfileServiceFr002Tests` (9 tests, 11 cases) and `ProfileApiFr002Tests` (8 tests, 10 cases), 21/21; related backend 172/172; frontend profile tests 27/27; test project build 0 errors, 5 existing warnings. Both new files are untracked.
- **Live phone (Android, existing Google test account):** setup required on first use; sections shown; weight edit; dislike added; temporary condition shown Awaiting Review with the dietitian warning, cleared on removal; invalid height rejected; outdated assessment and recalculation; three-day plan with three meals a day; Peanuts allergy added and absent from the refreshed plan; session and profile kept after force-close. Observed behaviour for this account; not every field or allergy type was tested individually on the phone.
- **Earlier gaps resolved for the isolated scope:** `UserConnection` (required by the `Fr060Isolated` startup guard) and `SeedProfileLookups` (migration #8 of the 13 recorded up to the pinned target). Shared/production only.
- **Limitations kept:** no PostgreSQL row-level-security test; the applicant refusal simulates the trigger; concurrent saves untested; no unit test for the app's `validateProfile`.
- **Totals:** CV 69 · IT 7 · P 6 · M 0. See [`profile-fr002.md`](profile-fr002.md).

*2026-12-22 (FR-001 verified, IT → CV):*
- **FR-001 → CV** (isolated prototype scope). Automated: `AuthJourneyFr001Tests` (6), `authSession.test.js` (10) and the existing auth and OAuth suites. Live phone 2026-12-22 (16 checks passed): a new Regular User registered on the sign-up screen (mismatch rejected, confirmation email delivered and confirmed), signed in, own identity on Profile, session restored after force-close, sign-out to Welcome and kept after reopening, the existing university account signed in again with its data, a wrong password rejected, and Google sign-in and sign-out with an existing Google account (new Google registration not tested).
- **Scope:** administrator accounts are provisioned and do not self-register; dietitian registration evidence stays under FR-076. After sign-out an access token stays technically valid until it expires, while the app clears its session.
- **Totals:** CV 68 · IT 7 · P 7 · M 0. See [`register-sign-in-fr001.md`](register-sign-in-fr001.md).

*2026-12-22 (FR-082 verified, IT → CV; FR-079 exception resolved):*
- **FR-082 → CV** (isolated prototype scope). Automated: FR-082 29/29, related 147/147, frontend 838/838, both builds 0 errors. PostgreSQL (isolated project): migration `AddMealPlanExpiry` applied and verified, rollback and concurrency tests passed, disposable data removed. Live phone: goal change, outdated assessment, old plan Active until recalculation, recalculation, expiry with its notice, replacement from the latest assessment, goal history, Premium without the adaptive questionnaire, four goals only, Home and Plan current. Personal meal/water history not visually verifiable (no entries on the tested account); automated tests only. A frontend bug found live (automatic retry of a timed-out plan creation, then an overlap error) was fixed and regression-tested.
- **FR-079 stays CV**; its owner-accepted exception is resolved: the Premium weekly progress notice was verified live with `fr081.premium@example.test` (arrived; opened the Weekly Nutrition Report).
- **Totals:** CV 67 · IT 8 · P 7 · M 0. See [`goal-modification-fr082.md`](goal-modification-fr082.md) and [`notifications-fr079.md`](notifications-fr079.md).

*2026-12-22 (FR-082 plan expiry implemented, stays IT):* FR-082 **stays IT**, now pending database verification.
- **Approved behaviour implemented:** saving a new goal keeps the plan Active; a successful recalculation, when the current goal differs from the goal the plan was built with (from `GoalChanges`; changed-and-changed-back keeps the plan), sets the plan to the new status **`Expired`** (with `ExpiredAt`, `ExpiredOn`, `ExpiredByAssessmentID`) in the assessment transaction. The app shows the expiry message and **Generate new plan** (assessment screen, Home, plan screen).
- **Rules:** expired plans are read-only and never deleted; the replacement starts today, or tomorrow if meals were logged on the expiry day; it must use the latest assessment; expired days from the expiry day on are not counted as missed; Premium's end-of-period questionnaire never opens for an expired plan.
- **Migration `20261222131339_AddMealPlanExpiry`:** applied 2026-12-22 to the isolated project through `Scripts/ApplyMealPlanExpiry.sql` (guarded runner, approved hash); schema verified, existing rows and all other schema unchanged.
- **Tests:** backend FR-082 22/22 (expiry, changed-back goal, weekly report); related classes 190/190; frontend 837/837; both builds 0 errors. Rollback and concurrent exactly-once expiry are **not** proven (in-memory only).
- **PostgreSQL verified:** rollback and concurrent exactly-once expiry passed on the isolated project (`MealPlanExpiryIsolatedPostgresTests`, two disposable users, data removed).
- **Open:** live phone check.
- **Totals unchanged:** CV 66 · IT 9 · P 7 · M 0.

*2026-12-22 (FR-082 tests added, stays IT):* FR-082 **stays IT**.
- **Already existed:** goal editing on Profile; the `GoalChanges` record; the assessment becoming outdated and plan generation blocked until recalculation; the new assessment and new plan.
- **Added, tests only (no application code changed):**
  - 7 backend tests (`MealPlanServiceTests.FR082_*`): the `GoalChanges` record, no row for an unchanged goal, history across changes, unsupported goals refused, user isolation, and the full goal → outdated → recalculate → new plan journey;
  - 2 frontend tests (`goalModificationUi.test.js`).
- **Results:** 7/7; related classes 122/122; frontend 81/81; build 0 errors.
- **Superseded the same day:** the "active plan follows the current period" limitation no longer applies; see the plan-expiry note above.
- **Not CV yet:** no live phone check of the goal-change journey.
- **Totals unchanged:** CV 66 · IT 9 · P 7 · M 0. See [`goal-modification-fr082.md`](goal-modification-fr082.md).

*2026-12-22 (FR-081 verified):* FR-081 moved **IT → CV** for the isolated prototype scope.
- **Live phone checks:** all passed (owner-confirmed, isolated API).
  - **Free Account A:** the current goal Lose weight since 12 Dec 2026; the earlier goal Maintain until 11 Dec 2026 with its recorded 62.3 kg; the current period correctly without weights.
  - **Free Account B:** "Since you started" and the empty Earlier-goals state.
  - **Synthetic Premium account** `fr081.premium@example.test` (real Premium subscription, no override): the Goal tab, an empty progress state, and the existing Overview and Detailed analytics loading without errors.
  - **On every account:** no invented values.
- **Acceptance criterion:** the SRS criterion (current and historical progress toward the goal) is met.
- **No verification exception.** Limitations unchanged: weight-based only, no target weight, the first period has no start date.
- **Previous totals:** CV 65 · IT 10 · P 7 · M 0. **Now:** CV 66 · IT 9 · P 7 · M 0. See [`goal-progress-fr081.md`](goal-progress-fr081.md).

*2026-12-22 (FR-081 implemented):* FR-081 moved **P → IT**.
- **Added:** current and historical progress toward the selected goal, for **Free and Premium**.
  - `ProgressAnalyticsResponse.GoalProgress` has the current goal period and earlier periods from `GoalChanges`, newest first, each with start → latest recorded weight, the change and the interpretation.
  - The Progress screen has a new **Goal** tab.
- **No schema change:** no new endpoint, table or migration. Premium Detailed is unchanged.
- **Tests:** backend 18/18 (`ProgressAnalyticsServiceTests` with 5 new FR-081 tests) and 92/92 in related classes; frontend 47/47; build 0 errors.
- **Not CV yet:** no live phone check.
- **Totals:** CV 65 · IT 10 · P 7 · M 0. See [`goal-progress-fr081.md`](goal-progress-fr081.md).

*2026-12-22 (FR-080 closed by owner acceptance):* FR-080 moved **IT → CV** on the project owner's explicit acceptance, for the isolated prototype scope.
- **Passed live (owner-confirmed, phone, isolated API):**
  - upload from the library and the camera; the gallery with correct dates, newest first;
  - full-size view;
  - comparison: Before on the left, After on the right, the correct gap, a third selection replaces the older choice;
  - delete with cancel and confirm, and the photo stays gone after reopening;
  - unsupported-type and over-5-MB files rejected and not saved;
  - no cross-user visibility;
  - Dietitian, Clinic Administrator and System Administrator refused.
- **Acceptance criterion:** the SRS criterion (save, view, compare) is met live.
- **Owner-accepted exception (2026-12-22):** the body-assessment preservation check is **NOT VERIFIABLE** (not passed, not failed). It was an additional regression check, not an SRS criterion. No existing assessment data was available, and none was manufactured. Automated body-assessment tests are supporting evidence only, not live verification.
- **Limitations unchanged:** no dietitian view, a 100-photo limit, no per-photo notes, and signed URLs that expire after 15 minutes.
- **Previous totals:** CV 64 · IT 10 · P 8 · M 0. **Now:** CV 65 · IT 9 · P 8 · M 0. See [`progress-photos-fr080.md`](progress-photos-fr080.md).

*2026-12-22 (FR-080 live checks, stays IT):* FR-080 **stays IT**.
- **Passed live (owner-confirmed, phone, isolated API):**
  - library and camera upload; gallery dates and newest-first order;
  - full-size view;
  - comparison: Before on the left, After on the right, the correct gap, and a third selection replacing the older choice;
  - delete with cancel and confirm, and the photo stays gone after reopening;
  - unsupported-type and over-5-MB files rejected and not saved;
  - no cross-user visibility;
  - Dietitian, Clinic Administrator and System Administrator refused.
- **Acceptance criterion:** the SRS criterion (save, view, compare) is met live.
- **NOT VERIFIABLE** (not failed, not passed): existing body-assessment photos, retention and history unchanged. The account had no body assessment or assessment photo, and no test data was manufactured. Automated regression coverage only.
- **For CV:** explicit owner acceptance of this as an exception, or a live check on an account with existing body-assessment data.
- **Totals unchanged:** CV 64 · IT 10 · P 8 · M 0. See [`progress-photos-fr080.md`](progress-photos-fr080.md).

*2026-12-22 (FR-079 closed by owner acceptance):* FR-079 moved **IT → CV** on the project owner's explicit acceptance, for the isolated prototype scope.
- **Passed live (owner-confirmed, 2026-12-21 and 2026-12-22):**
  - all four categories, the defaults, and saving that is kept after reopening and after signing out and in;
  - Regular User access, while a Dietitian gets no new category settings;
  - the new-plan notice: one per plan, the tap opens the plan, no duplicate;
  - the meal reminder at 08:00 and the drink reminder at 10:30, with tap navigation;
  - water, appointment (a 24-hour reminder was received) and planning-period reminders unaffected.
- **Owner-accepted exception (2026-12-22):** the Premium weekly progress notice is **NOT VERIFIED by hand** (not failed), because no eligible completed Premium weekly report was available. It is covered by automated tests only, which are not live verification.
- **Limitations unchanged:** device-local delivery only (no remote push), fixed reminder times per slot type, and progress notices only from completed weekly reports.
- **Previous totals:** CV 63 · IT 11 · P 8 · M 0. **Now:** CV 64 · IT 10 · P 8 · M 0. See [`notifications-fr079.md`](notifications-fr079.md).

*2026-12-22 (FR-080 implemented):* FR-080 moved **M → IT**.
- **Added:** Regular Users save, view, compare side by side and delete their own private progress photos, from Progress → Progress photos.
- **Storage:** the existing `MediaFiles` table with `MediaType = 'ProgressPhoto'`, and the existing private `nutrition-photos` bucket with the user's JWT (Storage RLS). Only short-lived signed URLs are returned.
- **No schema or storage change:** no table, migration, bucket or policy.
- **Rules:** existing image rules (JPEG, PNG or WebP, 5 MB, content check); owner from the token; another user's photo answers 404; 100-photo limit.
- **FR-006/007 unchanged:** body-assessment photos and their retention are untouched.
- **Tests:** backend `ProgressPhotoServiceTests` 16/16; regression 62/62 and 42/42; frontend 53/53; build 0 errors.
- **Not CV yet:** no live phone check.
- **Totals:** CV 63 · IT 11 · P 8 · M 0. See [`progress-photos-fr080.md`](progress-photos-fr080.md).

*2026-12-22 (FR-079 live checks complete except weekly progress):* FR-079 **stays IT**.
- **Passed live on 2026-12-22 (owner-confirmed):**
  - a meal reminder received at 08:00 and a drink reminder received at 10:30;
  - tapping either one opened the expected screen.
- **Passed live earlier:** every 2026-12-21 check listed below.
- **Weekly progress notice: NOT VERIFIED, not failed.** No eligible completed Premium weekly report was available, and it was not tested by hand.
- **Why it stays IT:** closing with this limitation needs the owner's explicit acceptance, as with the FR-075 exception, and none is recorded. See [`notifications-fr079.md`](notifications-fr079.md).
- **Totals unchanged:** CV 63 · IT 11 · P 8 · M 0.

*2026-12-21 (FR-079 live progress):* FR-079 **stays IT**.
- **Passed live (owner-confirmed):**
  - the settings screen with all four categories, the correct defaults, and saving that is kept after reopening the screen and after signing out and in;
  - Regular User access, while a Dietitian sees only appointment reminders;
  - the **new plan ready** notice: exactly one after a successful generation, the tap opens the new plan, no duplicate on reopening;
  - water, appointment (a real 24-hour reminder was received) and planning-period reminders unaffected;
  - meal and drink syncing started.
- **Pending for 2026-12-22:** actual meal and drink reminder delivery and tap navigation.
- **Weekly progress notice:** not yet checked by hand (Premium only; needs a completed weekly report), not failed.
- **Limitations unchanged:** device-local delivery only, with no remote push. See [`notifications-fr079.md`](notifications-fr079.md).

*2026-12-21 (FR-079 implemented):* FR-079 moved **P → IT**.
- **Added:** meal reminders, drink reminders, a one-time new-plan notice and a one-time weekly progress-report notice. All are device-local Expo notifications from the current plan, with no push service, schema change or migration.
- **Preferences:** `api/account/notification-preferences`, using the existing `NotificationPreferences` types Meal, Drink, PlanGenerated and Progress. Regular Users only. Defaults: meal and drink off, notices on.
- **Notification IDs:** each category has its own identifier prefix, so water (FR-046), plan-period (FR-052) and appointment (FR-066) reminders are untouched.
- **Tests:** backend 40/40 (new class plus the water and appointment reminder classes); frontend 42/42 plus 194/194 in the other tests that read the edited screens.
- **Not CV yet:** no live phone check.
- **Totals:** CV 63 · IT 10 · P 8 · M 1. See [`notifications-fr079.md`](notifications-fr079.md).

*2026-12-21 (FR-078 verified):* FR-078 moved **IT → CV** for the isolated prototype scope.
- **Live checks:** the owner's phone checks on the isolated API passed: approval, rejection, directory visibility, non-admin refusal and the audit log.
- **Final read-only database check:**
  - the verify test account is Verified and the reject test account is Rejected (both Dietitian, Active, `ClinicID` NULL);
  - there are exactly 2 `dietitian.*` audit entries (log 23 → 25);
  - the earlier Users, Dietitians and Auth users match their pre-test fingerprints;
  - the directory filter returns only the 4 Verified dietitians.
- **Known environment-dependent test failure:** `DietitianDirectoryFr060Tests.Name_function_script…` uses a fixed relative script path from the default build folder. It is not an FR-078 defect.
- **Totals:** CV 63 · IT 9 · P 9 · M 1. See [`dietitian-verification-fr078.md`](dietitian-verification-fr078.md).

*2026-12-21 (FR-078 implemented):* FR-078 moved **P → IT**.
- **Added:** a System Administrator dietitian verification screen and API, `api/admin/dietitian-verification`.
  - It lists dietitians with their stored status, Pending first.
  - The only transitions are Pending → Verified and Pending → Rejected (BR-117 to BR-119).
  - The stored Admin role is checked on the server, and decisions take no request body.
  - Each decision is saved with an audit entry (`dietitian.verify` / `dietitian.reject`) in one trusted transaction.
- **Unchanged:** the directory and booking still show Verified dietitians only. No database change was made.
- **Tests:** `AdminDietitianVerificationTests` 16/16, plus FR-076 `DietitianApplicationTests` 65/65 together with it; targeted frontend 38/38.
- **Not CV yet:** no live check on the isolated API.
- **Totals:** CV 62 · IT 10 · P 9 · M 1. See [`dietitian-verification-fr078.md`](dietitian-verification-fr078.md).

*2026-12-21 (FR-077 verified):* FR-077 moved **IT → CV** for the isolated prototype scope.
- **Live checks:** the owner tested on a phone as the System Administrator against the isolated API. Everything passed: admin access and navigation, role restrictions, foods, meals/recipes (BR-115, BR-116), restaurants and dishes, AI settings and the audit log. The suspension controls are hidden, because the gates are off.
- **Database:** the AI client-write probe passed and rolled back, and all six scripts are applied to the isolated project.
- **Automated checks after the safety preflight:** 298/298 across 7 named classes, the startup guard 18/18, and `authSignIn` 8/8.
- **Scope, owner-approved:** reports are the overview statistics; payments are the status counts plus FR-075 fees; notifications are the sent/unsent monitoring, with delivery in FR-079.
- **Accepted exceptions:** live suspension actions were not tested (gates off; automated and database safeguards only), paging over several pages was not tried (23 entries fit on one page), and there is no user detail screen.
- **Totals:** CV 62 · IT 9 · P 10 · M 1. See [`system-administration-fr077.md`](system-administration-fr077.md).

*2026-12-21 (FR-077 implemented):* FR-077 moved **M → IT**. All 14 roadmap parts are implemented: Part 10 foods and meals/recipes frontend, Part 12 AI settings (backend, database write protection, frontend), Part 13 read-only audit log (backend and frontend), Part 14 integration review and regression. Evidence: 27 named backend classes 623/623 (the two User-Secrets classes and the Postgres classes excluded), backend build 0 warnings/0 errors, frontend 803/803, Expo web export with all 11 admin route bundles; audit-log SQL translation checked on the Npgsql provider (offline); AI settings write path, RLS protection and TRUNCATE revoke rehearsed on disposable PostgreSQL 17.12. Not CV: no live System Administrator check yet. All six FR-077 database scripts are applied on the isolated project only: 1–3 were found already applied; 4 (catalog retirement), 5 (AI settings write protection) and 6 (PlatformSettings TRUNCATE revoke) were applied on 2026-12-21 with owner approval, in that order, on PostgreSQL 17 with migrations at the pinned `20261114105432_AddMealCatalogSeed`. Each script's built-in verification and a separate read-only verification passed, existing data hashes are unchanged, and no production/shared project was contacted. Suspension gates stay off (owner decision). Scope interpretation for payments, reports, notifications and platform activity owner-approved 2026-12-21. Totals: CV 61 · IT 10 · P 10 · M 1. See [`system-administration-fr077.md`](system-administration-fr077.md).

*2026-12-19 (FR-076):* FR-076 moved **P → IT**. Application flow, System Administrator review, Verified gate, professional profile and directory label implemented; backend 1,689/1,689 and frontend 673/673 pass; the isolated-database script was applied on owner approval; database-login probes 24/24 and HTTP checks 44/44 pass. Not CV until the iPhone scenario passes ([`independent-dietitian-accounts-fr076.md`](independent-dietitian-accounts-fr076.md)). Totals: CV 60 · IT 10 · P 10 · M 2.

*2026-12-20 (FR-076 verified):* FR-076 moved **IT → CV**. iPhone steps 1–15 passed (owner-confirmed); optional step 16 not performed (covered by automated tests). Backend 1,697/1,697, frontend 680/680, iOS export 2,117 modules, database-login probes 25/25, HTTP 44/44 (run before BR-105; the BR-105 removal behaviour is covered by the backend regression and iPhone steps 12–15). Final read-only database check: Verified, role Dietitian, `ClinicID` NULL; exactly two membership-history entries (add and removal, by the Clinic Administrator); the independent booking unchanged. Totals CV 61 · IT 9 · P 10 · M 2.

*2026-12-19 (FR-076, BR-105):* iPhone steps 1–10 passed. BR-105 (owner-approved) lets independent appointments not block clinic removal; backend 1,697/1,697. FR-076 stays **IT** until steps 11–15 pass.

*2026-12-16 (FR-075 closed by owner acceptance):* FR-075 moved **IT → CV** on the project owner's approval. Totals: CV 60 · IT 9 · P 11 · M 2 (previously CV 59 · IT 10 · P 11 · M 2). **Owner-accepted exception (2026-12-16):** The implementation, database protections, backend, frontend, HTTP integration and the disposable iPhone payment lifecycle have been tested. The January 2027 live billing cycle has **not yet occurred and has not been tested against the actual isolated project**. That verification is deferred to January 2027 and is accepted by the project owner as a post-submission task; it is not passed or completed. The procedure is preserved unchanged in [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md) ("January 2027 verification procedure": first fee generation; 30.00 USD, period 2027-01-01 to 2027-01-31, due 2027-01-10; simulated payment; receipt and payment history; transition and deletion protection on the real fee payment). Separate open issues stay open: payment-history latency (FR-070, NFR-002) and the `TRUNCATE` grants on `Payments` and `Clinics` (deployment blocker).

*2026-12-16 (FR-075 integrated):* FR-075 moved **M → IT**. Implemented and tested end to end up to January 2027: approved rules BR-077–BR-094; schema, transition and deletion protection applied to the isolated project; initial price 30.00 USD from January 2027 (no December fee). Evidence: backend 1,605/1,605, frontend 657/657, API build 0 warnings/0 errors, Android/iOS/Web exports; 38/38 HTTP security checks against the isolated API; data fingerprint unchanged. iPhone checks before January: 21/21 PASS (user-confirmed: Clinic Administrator 7, System Administrator 8, Dietitian 3, Regular User 3). It is not CV because the live January path (first fee, simulated payment, receipt, D1–D6/D12/R5 on a real fee payment) can only run from 2027-01-01. See [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md).

*2026-12-16 (FR-075 disposable billing test environment):* FR-075 stays **IT**. A real December 2026 fee was exercised end to end on a local, disposable PostgreSQL 17 copy of the isolated schema, not on the isolated project. Evidence: parity gate 1,476 objects with 0 real differences (all 234 functions, 28 triggers, 144 policies); backend services 8/8 through the real trusted and API logins, including the full fee-payment transition, deletion and immutability matrix; HTTP 116/116 through the real API, including the System Administrator routes; iPhone 11/11 (user-confirmed, matched against the request log and database). Backend 1,630/1,630, frontend 657/657. NFR-002 against the isolated project on a stable connection: FR-075 fee endpoints PASS (every call under 2 s, 2 × 30 calls); payment history (FR-070) still exceeds 2 s on 5–12 of 30 calls (separate open issue). The isolated project was unchanged afterwards (price, BillingStartMonth, 0 fees, fingerprints). The test-only guard `Fr075DisposableTestMode` is disabled by default.

*2026-12-16 (FR-074 verified):* FR-074 moved **P → CV** for the approved isolated university-project prototype scope.
- **Implemented:**
  - read-only clinic statistics and financial information for one managed clinic and a selected period (current month by default, earlier months, custom range, all time; `Asia/Beirut` boundaries);
  - appointment counts by status, with "Past Booked — completion not confirmed";
  - distinct clients, and per-dietitian figures with Former marked;
  - booked consultation value, labelled as not collected;
  - deposits received, refunded and being returned by currency, plus counts only for Reversed, Failed and Pending;
  - test-payment notice, and a link to FR-070 Payments.
- **Rules:** approved business rules BR-064 to BR-076 and the clarifications of 2026-12-15. No schema, migration, RLS or configuration change.
- **NFR-002:** the endpoint makes one query, and its data rows are gated on clinic ownership inside the database. Over HTTP against the isolated project: median about 0.9–1.0 s, p95 up to 1.6 s, none of 60 calls over 2 s.
- **Phone:** all 17 iPhone checks passed for the Clinic Admin (user-confirmed 2026-12-16).
- **Final read-only database verification:** passed. Independent SQL matched the endpoint for 11 periods, every listed figure and rule check passed, and the database was unchanged (70 table counts, content hashes, auth sessions).
- **Automated tests:** backend 1,553 / 1,553, frontend 644 / 644.
- **Not claimed as passed on PostgreSQL:**
  - LBP and unexpected-currency separation, refund/failed/reversed/pending amounts and platform-fee exclusion are **NOT VERIFIED** on PostgreSQL, because the isolated database has USD Succeeded deposits only and no fee records. They are covered by automated tests.
  - The platform Admin actor is **NOT TESTED** on the phone.
- FR-070 to FR-073 stay CV. FR-075 stays **M**.
- Totals: CV 59 · IT 9 · P 11 · M 3 (previously CV 58 · IT 9 · P 12 · M 3).
- See [`clinic-statistics-financial-fr074.md`](clinic-statistics-financial-fr074.md).

*2026-12-15 (FR-073 verified):* FR-073 moved **M → CV** for the approved isolated university-project prototype scope.
- **Implemented:** stored appointment ownership with historical attribution; read-only clinic appointments with former dietitians marked; clinic availability management; append-only membership history and availability audit; stored-ownership RLS policies; reschedules keep the original's clinic, attribution, price and deposit; FR-070/FR-071 clinic views read the stored ownership.
- **Database:** the schema was applied to the isolated project `oyfkgluxjnflnppkijyb` only (migration not recorded, pinned target unchanged, shared/production not applied). The rolled-back database verification passed 168 / 168.
- **Phone:** iPhone checks passed for the Clinic Admin, Regular User and Dietitian accounts (user-confirmed).
- **Final read-only database verification:** passed (reschedule ownership, no second charge, simulated Card deposit, former-dietitian appointment and deposit, membership history, availability audit, 29 legacy appointments unchanged and hidden from the clinic).
- **Automated tests:** backend 1,513 / 1,513, frontend 637 / 637. Two earlier FR-063/FR-065 issues found on the phone were fixed with approval and new tests: the appointment lists' query count, and the reschedule list offering the original time.
- **Not claimed as passed:** RLS policy byte-for-byte identity (**NOT VERIFIED**, no snapshot of the applied text) and the platform Admin actor (**NOT TESTED**, no Admin account). The 29 legacy appointments stay Unresolved with NULL `ClinicID` by approved decision; nothing was backfilled.
- FR-070, FR-071 and FR-072 stay CV.
- Totals: CV 58 · IT 9 · P 12 · M 3 (previously CV 57 · IT 9 · P 12 · M 4).
- See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).

*2026-12-15 (FR-073, not applied; superseded by the note above):* FR-073 stays **M**; totals are unchanged (CV 57 · IT 9 · P 12 · M 4). The clinic appointments (read-only) and clinic availability implementation, stored appointment ownership, membership history, availability audit, and the FR-070/FR-071 cross-clinic fixes are written and tested in code: backend 1,475 / 1,475, frontend 637 / 637. Their schema (`Scripts/ApplyAppointmentClinicOwnership.sql`, EF migration `20261215122420_AddAppointmentClinicOwnership`) has **not** been applied to any database, and this API build needs it before it can run. FR-073 moves to IT only after the script is applied with approval and integration has been verified, and to CV only after the manual checks are confirmed. FR-070 and FR-071 stay CV on the condition that their regression and iPhone checks pass after apply ([`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md)).

*2026-12-15 (FR-072 verified):* FR-072 moved **IT → CV** for the approved isolated university-project prototype scope. All 10 checks passed. The iPhone checks were user-confirmed: roster view; removal blocked for the demo dietitian with upcoming appointments; search-length validation; successful add of a temporary Verified test dietitian (dashboard count 1 → 2); duplicate prevention; cancelled removal; confirmed removal (count 2 → 1); FR-071 and FR-070 regression. The database checks were database-confirmed: the test account was kept with no clinic and no related records, and the original data was unchanged. The temporary account (Auth user plus one `Users` and one `Dietitians` row) was created with approval, then removed with a guarded cleanup. The final read-only check matched the pre-seed baseline: Auth users 6, and Users, Dietitians, Appointments, Payments, ClientAssignments and Clinics counts and fingerprints. Business rule recorded: removal is blocked while the dietitian has upcoming Booked or PendingDeposit appointments, with no automatic cancellation, refund or reassignment. Limitation kept for later requirements (FR-073/FR-074): after removal, the clinic's views no longer show that dietitian's history. FR-071 stays CV. Totals: CV 57 · IT 9 · P 12 · M 4.

*2026-12-15 (FR-072):* FR-072 moved **M → IT**: the clinic administrator's Dietitians tile now opens the clinic's dietitian roster (name, specialization, visit modes, languages, verification status, upcoming appointment count; no contact details), with add (search among Verified dietitian accounts that belong to no clinic) and remove (after confirmation). Only `Dietitians.ClinicID` changes; no account, appointment, assignment or payment is created, cancelled, moved or deleted. A dietitian with upcoming Booked or PendingDeposit appointments cannot be removed (interim rule; decision pending, see `dietitian-management-within-clinic-fr072.md`). Role and ownership checked on every call (`ClinicDietitianService`); other clinics, unknown and ineligible dietitians answer 404 without saying why; other roles 403; duplicates 409; the dietitian row is locked during add and remove. No schema change. 26 backend and 7 frontend tests; backend 1,421 / 1,421 and frontend 632 / 632 (run 2026-12-15); Android, iOS and Web exports succeed. Not CV until the iPhone checks are confirmed. FR-071 stays CV. Totals: CV 56 · IT 10 · P 12 · M 4.

*2026-12-15 (FR-071 verified):* FR-071 moved **IT → CV** for the approved isolated university-project prototype scope. iPhone checks passed (user-confirmed): clinic administrator dashboard with clinic card and overview counts, no Regular User Today screen; FR-072–FR-075 tiles labelled and not openable; invalid name refused; name edit saved and the original name restored (database check: name, address and manager identical to the pre-test baseline); clients list without contact or health data; FR-070 payments scoped to the clinic; clinic administrator Profile; Dietitian and Regular User Home and Profile unchanged. Backend 1,395 / 1,395, frontend 625 / 625. FR-072–FR-075 unchanged (M, M, P, M). Previous totals: CV 55 · IT 10 · P 12 · M 5 (FR-071 was already counted under IT, so Missing stays 5).

*2026-12-15 (FR-071):* FR-071 moved **M → IT**: clinic administrator dashboard (Home no longer shows the Regular User Today screen to this role), clinic information view and edit, read-only clinic clients list, Profile view, and backend role and ownership checks on every call (other clinics answer 404, other roles 403). No schema change. 31 backend and 14 frontend tests; backend 1,395 / 1,395, frontend 625 / 625; Android, iOS and Web exports succeeded. CV after the iPhone checks in [`clinic-management-fr071.md`](clinic-management-fr071.md). FR-072–FR-075 have labelled dashboard entry points only. Previous totals: CV 55 · IT 9 · P 12 · M 6.

*2026-12-15 (full inspection):* every FR was re-checked against SRS v0.2, the current code, the automated tests (backend 1,364 / 1,364, frontend 611 / 611, both run 2026-12-15), the implementation documents and the recorded manual evidence. Baseline: the audit of 2026-12-14 (CV 53 · IT 9 · P 12 · M 8). Changes:

| FR | Baseline | Now | Reason |
|---|---|---|---|
| FR-069 Payment Methods | P | **CV** | Simulated Card, Whish and OMT flows, processing, verification, status handling, background workers and Expo screens complete; automated tests; iPhone checks with database evidence. Approved scope: the simulated university prototype; real merchant integrations are not implemented and no real money is collected ([`payment-methods-fr069.md`](payment-methods-fr069.md)) |
| FR-070 Payment History and Receipts | M | **CV** | History, details, receipts, role access for Regular User, Dietitian and Clinic Administrator, confirmation email and duplicate prevention; automated tests; iPhone checks for all three roles; one delivered email. Isolated project only; SMTP needs sender credentials ([`payment-history-fr070.md`](payment-history-fr070.md)) |
| FR-074 Clinic Statistics and Financial Information | M | **P** | New evidence, not a correction. The SRS acceptance criterion is "the clinic administrator can access the permitted clinic statistics and financial records". Since FR-070, a clinic administrator can list and open the payment records of their own clinic (deposits on appointments with its dietitians), scoped in the backend (`PaymentHistoryService` clinic filter; `PaymentHistoryTests` clinic-admin and cross-clinic cases) and checked on an iPhone 2026-12-14. Clinic statistics, totals and other financial information do not exist, so FR-074 is Partial, not CV |

All other 79 FRs keep their baseline category. The only code changed since the baseline is FR-069/FR-070 work (payments, the pay and appointment screens, the hold sweeper now also running the payment background work, profile links); every test the baseline cites still exists and the full suites pass. Resulting totals: CV 55 · IT 9 · P 12 · M 6 (without the FR-074 change it would be P 11 · M 7).

**Why this document's earlier totals differed.** Before this audit the table here still showed CV 45 · IT 5 · P 14 · M 18 because the FR-051–FR-066 and FR-076–FR-079 rows had not been updated after the 2026-12-14 audit (for example FR-060, FR-064–FR-066 were listed as Missing though implemented and verified, and FR-058/FR-059/FR-082 as Partial). Those rows are corrected below to the audited categories; they are corrections of this document, not changes to the requirements.

### Complete and verified (82)

FR-001 (isolated prototype scope), FR-002 (isolated prototype scope; home-plan budget ranking excluded by the approved scope decision), FR-003 (two-device live verification 2026-12-23, regular user; restaurant picks device-local by design), FR-004 (isolated prototype scope; permanent processing implemented but disabled and not live-verified, approved exception), FR-005, FR-007, FR-008, FR-009, FR-010 (real-price budget ranking unverified: `FoodPrices` empty, owner-accepted exception 2026-12-23; budget is a soft preference, not a spending cap), FR-011, FR-012 (phone-verified 2026-12-23), FR-013 (default three / BR-007), FR-014, FR-015, FR-016 (app), FR-017–FR-020, FR-021 (isolated prototype scope; phone-verified 2026-12-23; real-price budget ranking unverified, accepted exception), FR-022, FR-025–FR-050, FR-051, FR-052 (owner-accepted deviation 2026-12-23; owner-approved behaviour phone-verified 2026-12-23; SRS automatic-review criterion not implemented), FR-053, FR-054 (owner-accepted deviation 2026-12-23; owner-approved behaviour phone-verified 2026-12-23; SRS full access lock not implemented), FR-055, FR-056, FR-057, FR-059, FR-060, FR-061 (isolated prototype scope; phone-verified 2026-12-23), FR-062 (isolated prototype scope; owner phone-verified), FR-063, FR-064, FR-065, FR-066, FR-067, FR-068, FR-069 (simulated prototype scope), FR-070 (isolated prototype scope), FR-071 (isolated prototype scope), FR-072 (isolated prototype scope), FR-073 (isolated prototype scope), FR-074 (isolated prototype scope), FR-075 (owner-accepted; January 2027 live billing verification deferred), FR-076 (isolated prototype scope), FR-077 (isolated prototype scope; owner-accepted verification exceptions), FR-078 (isolated prototype scope), FR-079 (isolated prototype scope; weekly progress notice verified live 2026-12-22, earlier exception resolved), FR-080 (isolated prototype scope; owner-accepted exception: body-assessment preservation check not verifiable), FR-081 (isolated prototype scope), FR-082 (isolated prototype scope).

### Implemented but insufficiently tested (0)

None. *(2026-12-26: FR-023, FR-024, FR-058 → CV.)*

### Partial (0)

None. *(2026-12-26: FR-006 → CV.)*

### Missing (0)

None. FR-080 moved M → IT on 2026-12-22.

### Earlier status history (dated notes, kept as recorded)

*2026-12-13:* FR-068 moved **M → CV** (30-minute deposit hold, expiry for all users, background sweeper and database protections; companion script `Scripts/ApplyAppointmentHoldTimestamp.sql` applied to the isolated project only, rollback-only PostgreSQL check passed, manual phone verification by the project team 2026-12-13; [`deposit-fr068.md`](deposit-fr068.md)). Deposits remain test settlements; real charging is FR-069. Previous totals: CV 42 · IT 5 · P 14 · M 21.

*2026-12-15 (FR-070):* FR-070 moved **P → CV** for the approved isolated university-project prototype scope: iPhone checks passed for the Regular User, Dietitian and Clinic Administrator; one confirmation email delivered (USJ Outlook classified it as Junk); duplicate prevention confirmed (one `PaymentConfirmationEmails` row, Sent, Attempts 1, unchanged after repeat access). Backend 1,364 / 1,364, frontend 611 / 611. Limitations: the table is applied to the isolated project only, its migration is not recorded and the pinned target is unchanged, the shared/production schema is not changed, trusted-connection query filters (no RLS for ordinary-user reads) remain, and email needs configured SMTP sender credentials ([`payment-history-fr070.md`](payment-history-fr070.md)). Previous totals: CV 44 · IT 5 · P 15 · M 18.

*2026-12-14 (FR-070):* FR-070 moved **M → P**: payment history, details, receipts, role-based access and confirmation email processing implemented and tested; database script applied to the isolated project only, no email provider configured, no phone check yet ([`payment-history-fr070.md`](payment-history-fr070.md)). Previous totals: CV 44 · IT 5 · P 14 · M 19.

*2026-12-14 (scope correction):* FR-069 moved **P → CV**. The approved FR-069 project scope is the simulated university prototype, not real-money payment processing; within that scope the acceptance criteria are met in code, covered by automated tests (1,309 backend, 600 frontend) and verified on an iPhone with database evidence. Real Card/Visa, Whish and OMT merchant integrations are **not implemented** and **no real money can be collected**; these are outside the approved simulated prototype scope (Phase B, `payment-methods-fr069.md`). Scenario I was intentionally skipped; Scenario X was reported passed by the user but has no database evidence (late-payment handling is evidenced by automated tests). Previous totals: CV 43 · IT 5 · P 15 · M 19.

*2026-12-14 (earlier):* FR-069 moved **M → P**: Phase A (simulated provider, isolated environment only) is complete and tested; real Card/Visa, Whish and OMT collection needs a provider that has not been selected. FR-070 stays **M** (Not Implemented).

*2026-12-13:* FR-067 moved **M → CV** (implementation 2026-12-12, automated tests and manual Android verification 2026-12-13; [`dietitian-pricing-fr067.md`](dietitian-pricing-fr067.md)). FR-063 moved **M → CV** the same day, confirmed complete by the project team after the duplicate-protection and deposit-screen correction ([`appointment-booking-idempotency-fr063.md`](appointment-booking-idempotency-fr063.md)). Previous totals: CV 40 · IT 5 · P 14 · M 23. FR-060–FR-062 and FR-064–FR-066 have code from the 2026-12-09 to 2026-12-12 work but were **not re-audited** in this pass, so they stay counted under M.

*2026-12-10:* FR-050 moved **IT → CV** after the device chart pass. Previous totals: CV 39 · IT 6 · P 14 · M 23 (the summary below previously also listed FR-047/FR-048 as Missing, contradicting their CV rows; corrected to match the per-requirement table).

### Blocked / Pending Approval

- BR-008 custom option counts (undefined).  
- FR-010 home-plan budget ranking: implemented 2026-12-22, unverified with real data until real `FoodPrices` exist (accepted exception; FR-010 is CV). FR-021 budget-aware swaps also unverified with real prices (accepted exception; FR-021 is CV).  
- FR-016 durable swap trigger (shared/production only; applied, enabled and fixed on the isolated project 2026-12-23); FR-023/024 UsageLimit SQL on hosts; UserConnection / SeedProfileLookups (resolved on the isolated project 2026-12-22; shared/production only).  
- FR-073 schema (`Scripts/ApplyAppointmentClinicOwnership.sql`) on the shared and production projects (applied to the isolated project only; the FR-073 API build needs it).
- In-app Premium purchase unspecified. *(2026-12-24: now specified by the FR-083 addendum and implemented on the isolated prototype; FR-083 is IT.)*

### Out of Scope (not a live FR id)

Ingredient-level Budget Planning (historical old FR-037). **Current FR-037 is Allergies.**

---

## Per-requirement status (FR-001 – FR-036)

See [`fr-verification-fr001-fr040.md`](fr-verification-fr001-fr040.md) for AC text, files, and tests.

### FR-001 — Register & Sign In — **CV**
`AuthController`, Supabase Auth, sign-in/up UI. *2026-12-10:* automated gaps closed — `AuthJourneyFr001Tests` (6, HTTP + real JwtBearer: register → sign in → own `/api/sync` → sign out → refresh refused → sign in again; per-user isolation; wrong password/duplicate/validation; email confirmation; missing/forged/expired tokens) and `authSession.test.js` (runs real `session.js`: sign-out clears storage before remote revoke, offline sign-out, revoked refresh → sign in, account switch). *2026-12-22:* live phone verification passed (16 checks; [`register-sign-in-fr001.md`](register-sign-in-fr001.md)), IT → CV. Google verified with an existing account only; administrators do not self-register. Note: a Supabase access token stays valid until it expires (stateless JWT); sign-out revokes the refresh session and the app deletes the token.

### FR-002 — Profile — **CV**
Profile APIs/UI + plan restriction re-apply. Gap: UserConnection/SeedProfileLookups; weak Profile API integration tests. *2026-12-22:* P → CV. Setup gaps resolved for the isolated scope; `ProfileServiceFr002Tests` and `ProfileApiFr002Tests` added (21/21); Android phone checks passed ([`profile-fr002.md`](profile-fr002.md)). Home-plan budget ranking belongs to FR-010.

### FR-003 — Data — **CV**
`GET /api/sync` + force refresh (`56d591d`). ~~Gap: no automated two-device proof.~~ *2026-12-23 (two-device live test, wording corrected the same day):* on an Android phone and an iPhone signed into the same Premium account, 7 owner-observed synchronization tests passed, demonstrating synchronization in both directions across the tested data categories: 6 direct scenarios (water, meal completion, undo of meal completion, profile, workout, steps) and the notification-preference test. 2 supplementary checks also passed: nutrition assessment compared on both devices (existing data only, no update or recalculation) and independent sessions (signing out on Android did not sign out the iPhone). Restaurant dish selections stay device-local by design (FR-034). Not every data type was tested; only a regular user. Report: `fr003-two-device-live-test.md`. **IT → CV** on owner approval (2026-12-23).

### FR-004 — Deletion — **CV** *(approved exception: permanent processing)*
Request/cancel + 30-day wait; permanent processing off by default. *2026-12-22:* P → CV. Google-only re-confirmation added (existing Google OAuth PKCE flow); frontend 73/73, backend 114/114, `DeletionJwtPipelineTests` 8/8; iPhone request, pending, cancel and restart checks passed for email/password and Google accounts. **Exception:** permanent processing is implemented but disabled outside the dedicated deletion lab and has **not** been executed or verified against PostgreSQL, Storage or Auth; no permanent deletion has been performed ([`deletion-fr004.md`](deletion-fr004.md)).

### FR-005 — Assessment — **CV**
Calculator + assessment service/controller tests.

### FR-006 — AI Assessment — **CV** *(2026-12-26, owner phone test with the real vision provider)*
Upload/analyze works with the real vision provider (Option A, 2026-12-22). The simulated fallback (`SimulatedBodyAssessmentAiProvider`) still gives **no** body-composition estimates when no provider is configured.

### FR-007 — Body Private Assessment — **CV**
`BodyPhotoRetentionTests` + retention API.

### FR-008 — Comparison — **CV**
`BodyAssessmentComparisonTests` (text summaries).

### FR-009 — Review — **CV**
Readiness/recalc + dietitian blocker tests.

### FR-010 — Personal Plan — **CV**
Targets and restrictions in the generator (tested). *2026-12-22:* saved FR-002 budget ranks Home options from real `FoodPrices` only (soft, after restrictions; all-or-nothing per slot type; no zero prices, no FX). 7 new tests. Blocked: `FoodPrices` has no real data, so ranking is unverified live. See [`meal-plan-fr010.md`](meal-plan-fr010.md). *2026-12-23:* IT → CV on the core acceptance criterion and completed implementation and tests (backend 156/156, budget 37/37, frontend 24/24). **Accepted exception:** real-price budget ranking not verified (`FoodPrices` 0 rows); budget is a soft preference, not a spending cap.

### FR-011 — Plan Period — **CV**
Periods 3/7/14 + coverage tests.

### FR-012 — Daily Schedule — **CV**
Slots/drink/water target present; full-day schedule tests added and phone-verified 2026-12-23 (all meal types incl. Snack at 4 meals a day, drink, water target, calories, macros). Occasions = **FR-044**. Limitation: no Previous Plans screen for expired plans (data preserved; optional).

### FR-013 — Meal Options — **CV** (default three)
BR-008 custom counts **Blocked**.

### FR-014 — Meal Selection — **CV**
Selection + Plan `FoodLog`; uniqueness/concurrency tests.

### FR-015 — Meal Swapping — **CV**
Restriction-safe new-options. SL budget deferred. *2026-12-23:* the "SL budget deferred" wording is superseded. Replacement options are now budget-ranked with the same rules as FR-010: `MealPlanService.ReplaceOptionsAsync` passes the saved budget to `MealPlanGenerator.SuggestReplacements` (soft, after the hard rules, only when every candidate is priced). Real-price ranking is unverified because `FoodPrices` is empty; this is covered by the owner-accepted real-price exception recorded for FR-010 and FR-021 (2026-12-23).

### FR-016 — Free Modification — **CV** (app) / trigger **Pending Approval**
*2026-12-23:* the durable trigger is **applied, enabled and fixed on the isolated project** (`oyfkgluxjnflnppkijyb`): `meal_changes_enforce_swap` on `public."MealChanges"` calls `public.enforce_meal_swap()`, `DailyMealSwapQuotas` exists, and the record-field fix (`Scripts/FixMealSwapQuotaRecordFields.sql`) leaves 0 `(quota_row).` references (read-only catalog check 2026-12-23). It remains **Pending Approval on the shared and production projects** only.

### FR-017 — Subscription — **CV**
HTTP 402 + UI prompt. No in-app purchase.

### FR-018 — Nutrition Assessment Access — **CV**
### FR-019 — Basic Meal Plan Access — **CV**
### FR-020 — Daily Meal Swap — **CV**
### FR-021 — Multiple Meal Swaps — **CV**
Multi-swap AC verified. *2026-12-22:* swaps rank by the saved budget from real `FoodPrices` (same rules as FR-010); tests: generator swap test plus a Premium two-swaps-same-day service test. Unverified with real data: `FoodPrices` is empty. *2026-12-23:* IT → CV after the `enforce_meal_swap()` record-field fix and owner phone verification (Lunch, Dinner and Drinks replaced on one day as Premium; selections persisted; restrictions respected; Free allowance enforced). **Accepted exception:** real-price budget ranking not verified.
### FR-022 — Multi-Day Plan Editing — **CV**
### FR-023 — AI Nutrition Assistant Access — **CV** *(2026-12-26, owner phone test)*
Free 5/month when `UsageLimit` seeded; refusals not counted; host NULL-limit risk until SQL applied on other hosts.
### FR-024 — Food Photo Analysis Access — **CV** *(2026-12-26, owner phone test)*
Free 3/month when seeded; non-food photos not counted; same host risk; vision provider required.
### FR-025 — Adaptive Meal Plans — **CV**
### FR-026 — Smart Grocery Lists — **CV**
**Phone verification (owner-confirmed, isolated project, 2026-12-23):** the Free user received the basic grocery list and the Premium user received the optimized grocery list.
**Owner-accepted limitation (2026-12-23):** Premium Optimized grocery lists cannot display item costs or a total until real `FoodPrices` data exists (the isolated project has 0 `FoodPrices` rows; costs stay null with an explanation, and the optimized ordering still applies). This is accepted under the existing FR-010 / FR-021 real-price exception (2026-12-23). No prices are invented or imported; the SRS wording is unchanged.
### FR-027 — Restaurant Recommendations — **CV**
### FR-028 — Budget-Based Restaurant Meal Recommendations — **CV**
### FR-029 — Progress Analytics — **CV**
### FR-030 — Weekly Nutrition Report — **CV**
### FR-031 — Favorite Meals — **CV**
### FR-032 — Home Cooking — **CV**
### FR-033 — Grocery — **CV**
### FR-034 — Restaurant Mode — **CV**
### FR-035 — Recommendations — **CV**
### FR-036 — Analysis — **CV**

---

## Per-requirement status (FR-037 – FR-046)

### FR-037 — Allergies — **CV**
Hard exclude in plan, recipes, restaurants. Tests: generator + `PlanRestrictionsFr038To040Tests` + restaurant allergen tests.

### FR-038 — Preferences and Filtering — **CV**
Prefs/dislikes; restaurant Veg/Vegan/Pescatarian when provable.

### FR-039 — Medical Consideration — **CV**
Pending conditions block generate/new-options (`AutomaticPlanningAllowed`).

### FR-040 — Photo Analysis — **CV**
Analyze-only API; items + nutrition; `PendingConfirmation`. **No FoodLog until FR-041.**

### FR-041 — Confirmation — **CV** (complete)
Confirm API + UI writes AI `FoodLog`/`FoodLogItems`, sets `Confirmed`/`FoodLogID`/`ConfirmedAt`, links items. Idempotent; ownership enforced. Hardening: PostgreSQL `FOR UPDATE` + `UX_FoodPhotoAnalyses_FoodLog`; missing/invalid AI grams refused (no `1 g` invent). Docs: `food-photo-confirm-fr041.md`. Tests: confirm suite + `FoodPhotoConfirmConcurrencyPostgresTests` + `foodPhotoUi.test.js`. Companion SQL / migration `20261203210000_AddFoodPhotoAnalysisFoodLogUniqueIndex`; `TargetMigration` unchanged. *2026-12-23 (isolated project):* `Scripts/ApplyFoodPhotoAnalysisFoodLogUnique.sql` was applied once to the isolated project (`oyfkgluxjnflnppkijyb`) with owner approval, after a read-only check found 0 duplicate `FoodLogID` references (0 analyses). Verified afterwards: `UX_FoodPhotoAnalyses_FoodLog` exists, unique, valid and ready, with predicate `"FoodLogID" IS NOT NULL`. The PostgreSQL concurrency suite has **not** been run against the isolated project: it reads its connection from User Secrets (the shared project, refused by the test guard), so running it on the isolated project needs a test-code change that awaits separate approval. **Owner-accepted verification exception (2026-12-23):** `UX_FoodPhotoAnalyses_FoodLog` was applied and verified on the isolated project (unique, valid, predicate `"FoodLogID" IS NOT NULL`; 0 duplicates). Earlier concurrency evidence exists from the `FoodPhotoConfirmConcurrencyPostgresTests` run against the shared project. The isolated-project concurrency suite could **not** run: the isolated pooler connection was refused by the existing test safety guard (it cannot read the pooler username at connection time; the guard was intentionally left unchanged), and the direct host `db.oyfkgluxjnflnppkijyb.supabase.co` resolves only to IPv6 while this PC has no IPv6 internet route (one attempt, all 5 tests failed at connection; 0 test records created). **No isolated concurrency test is claimed as passed**, and no further attempts are authorized. The project owner accepts this verification limitation; the SRS wording and the CV status are unchanged.

### FR-042 — Food Correction — **CV**
Pending analysis item edit (name + grams) via `PUT …/items`; nutrition via catalog per-100g or proportional AI-portion scale; confirm uses corrected rows. Docs: `food-photo-correct-fr042.md`. No schema migration; `TargetMigration` unchanged.
### FR-043 — Tracking — **CV**
`PUT …/slots/{id}/status` sets `MealSlots.Status` Completed/Planned/Skipped; Plan FoodLog reused (no duplicate); consumed analytics count Plan logs only when Completed. Plan UI Mark as completed / Undo. Docs: `meal-tracking-fr043.md`. No migration; `TargetMigration` unchanged.
### FR-044 — Water Tracking — **CV**
Scheduled glasses seeded on plan generate + lazy backfill; `PUT …/days/{dayId}/water/{id}/status` completes/undos with linked `WaterLog`; plan UI Water today. Docs: `water-tracking-fr044.md`. No migration; `TargetMigration` unchanged.
### FR-045 — Target — **CV**
Weight × 35 ml/kg + documented activity extras; persisted on assessment + today/future `PlanDay.WaterTargetMl`; schedule reconcile with FR-044. Docs: `water-target-fr045.md`. No migration; `TargetMigration` unchanged. **2026-12-22 (FR-082):** unchanged for recalculations without a goal change. After a goal change the recalculation expires the active plan instead, so the sync no longer updates that plan (it only touches Active plans).
### FR-046 — Reminders — **CV**
Local water reminders via `expo-notifications`; prefs on `NotificationPreferences` + schedule payload; Profile → Water reminders. Docs: `water-reminders-fr046.md`. No migration; `TargetMigration` unchanged. Device OS banner not covered by unit tests alone. *2026-12-23:* **Device verification complete (owner-confirmed, phone, isolated project, 2026-12-23):** (1) an hourly water reminder notification was received at 2:00 PM on 2026-12-23; (2) disabling reminders stopped the notifications; (3) the reminder settings persisted after closing and reopening the app.
### FR-047 — Activity Tracking — **CV**
Phone step sync via `expo-sensors` Pedometer + `ActivityTrackingService` upsert into existing `ActivityLogs` (`ActivityType=Steps`); Profile/Progress → Activity tracking; contributes to existing progress analytics. Docs: `activity-tracking-fr047.md`. No migration; `TargetMigration` unchanged. **Manual iPhone / Expo Go verification 2026-12-04** (Asia/Beirut): real 636 steps saved as Phone/Steps, progress association, upsert without duplicates, disconnect + motion permission deny/restore. Android physical device and FitnessService/HealthKit **not** verified; client was Expo Go, not a custom iOS development build.
### FR-048 — Workout Tracking — **CV**
Manual workouts on existing `ActivityLogs` (`Source=Manual`, types Cardio/Legs/UpperBody/FullBody); create always inserts (multi same-day OK); Profile/Progress → Workout tracking; appears in workout history + progress activity; native date picker (`@react-native-community/datetimepicker`, Expo Go). Docs: `workout-tracking-fr048.md`. No migration; `TargetMigration` unchanged. Distinct from FR-047 Steps. **Manual iPhone / Expo Go verification 2026-12-04:** open screen, Cardio today, persistence, Legs past date, multi same-day, edit without duplicate, delete, progress integration, separation from phone steps, future-date rejection. **Native iOS date picker also physically verified:** day/month/year spinner opens, selection works, display correct, past dates OK, no timezone shift. Invalid workout type **not** manually tested (UI chips only); covered by automated backend tests.
### FR-049 — Progress Tracking — **CV**
Extends FR-029 progress analytics with a shared `tracking` history for Free + Premium (weight, measurements, body/nutrition assessments, steps vs workouts, meal adherence, nutrition intake, water + daily targets); 7/30/90 day windows; Progress screen sections + range chips. Docs: `progress-tracking-fr049.md`. No migration; `TargetMigration` unchanged. **Automated:** backend/frontend suites passed at implementation. **Manual iPhone / Expo Go verification 2026-12-04:** Progress opened; profile weight 50 kg; empty progress-weight/measurement history correct; November body-assessment history with private photos; 636 phone steps separate from 3 workouts; meal adherence; 355 kcal + macros; water 500/2000 ml with historical 1750 ml day targets; 7/30/90 ranges; navigation + refresh without duplicates. Acceptance criterion satisfied.
### FR-050 — Visualization — **CV**
View-based Expo Go charts on Progress Analytics (weight trend, per-measurement bars, steps, workouts, adherence stack, calories/macros, water vs daily targets); uses FR-049 `tracking` + `nutritionByDay`; no new native chart package. Docs: `visualization-fr050.md`. No migration; `TargetMigration` unchanged. **Automated tests pass. Device chart pass completed 2026-12-10** (checklist in `visualization-fr050.md`). Follow-up the same day: every daily chart uses one chronological date axis (one slot per calendar day of the 7/30/90-day window; days without records stay empty gaps), covered by `progressVisualization.test.js`.

---

## Per-requirement status (FR-047 – FR-082)

Audited 2026-12-15 (code, tests, documents and recorded manual evidence; see the change table in the summary).

| ID | Title | Status | Evidence | Remaining / limitations |
|---|---|---|---|---|
| FR-047 | Activity Tracking | CV | `ActivityTrackingServiceTests`; iPhone Expo Go 2026-12-04 (`activity-tracking-fr047.md`) | Android and fitness services not verified |
| FR-048 | Workout Tracking | CV | `WorkoutTrackingServiceTests`; iPhone 2026-12-04 incl. native date picker (`workout-tracking-fr048.md`) | — |
| FR-049 | Progress Tracking | CV | `ProgressAnalyticsServiceTests` (`FR049_…`); iPhone 2026-12-04 (`progress-tracking-fr049.md`) | — |
| FR-050 | Visualization | CV | `progressVisualization.test.js`; device chart pass 2026-12-10 (`visualization-fr050.md`) | — |
| FR-051 | Future Planning | CV | `NextPlanHistory` feeds `MealPlanGenerator`; `NextPlanFr051To053Tests` | Water, steps and weight give explanations and suggestions only; no device check recorded **Owner-accepted limitation (2026-12-23):** water intake, steps/workout counts and logged weight remain **advisory-only** inputs to the next plan: they produce reason lines and suggestions (use water reminders, update the profile activity level or weight) and do **not** directly modify nutritional targets, which stay with the nutrition assessment (FR-009 gate, BR-004). Completed and skipped meals and drinks, and the Premium workout-based protein emphasis, do change generation. The SRS system-level wording, which lists water intake, activity, workouts and progress among the inputs, is unchanged; the project owner accepts this limitation. |
| FR-052 | Period Completion | CV | Plan-period reminder (`planPeriodReminder.test.js`), Home renew tile, Plan redirects to review | **2026-12-22:** period completion (`Completed`) is separate from FR-082 early expiry (`Expired`); an expired plan never starts the review. **Intentional deviation (2026-12-08):** the app opens on Home, not on the planning review. Either show the review automatically or amend the SRS; check notification delivery on a device **2026-12-22:** a root-layout lock was added and reverted at the owner's request; the 2026-12-08 decision stands. **2026-12-23: owner-accepted deviation** recorded (notification + Home "Time to renew your meal plan" → Renew or Plan opens the review; no forced review on launch). The SRS criterion is unchanged; stays **P** until the phone verification is done. **2026-12-23: P → CV** after all six owner phone checks passed on the isolated project; CV for the owner-approved behaviour under the accepted deviation (the SRS automatic-review criterion is **not** implemented). |
| FR-053 | Next-Plan | CV | Core and dynamic questions one at a time; `NextPlanFr051To053Tests`, `adaptivePlanUi.test.js` | No device check recorded *2026-12-23 (owner-confirmed, phone, isolated project):* the next-plan questionnaire displayed one question at a time and was submitted successfully (same run as the FR-052 check 6 and FR-054 check 5, which generated the next plan). |
| FR-054 | Access Rule | CV | Server reports `mainAppLocked`; Plan redirects (`mainAppLock.test.js`) | **2026-12-22:** "one plan at a time" still holds, but a plan can now end early as `Expired` (FR-082); expired plans don't block a new plan. **Intentional deviation:** the main app is not locked; restore the lock or amend the SRS. The "locked" section in `next-plan-cycle-fr051-fr055.md` is stale **2026-12-22:** a root-layout lock was added and reverted at the owner's request; the 2026-12-08 decision stands. **2026-12-23: owner-accepted deviation** recorded (main app stays accessible after period completion: Home reminder, Plan → planning review, other main screens and Profile/Settings open, no forced lock or launch redirect). The SRS lock is unchanged and not implemented; stays **P** until the phone verification is done. **2026-12-23: P → CV** after all five owner phone checks passed on the isolated project; CV for the owner-approved behaviour under the accepted deviation (the SRS full access lock is **not** implemented). |
| FR-055 | Next Plan Generation | CV | `AdaptiveMealPlanServiceTests`, `adaptivePlanUi.test.js` | — |
| FR-056 | Review/Modifying | CV | Review & modify card (`describeDayModification`); `mealPlanUi.test.js`; actions from FR-014, FR-015, FR-034 | — |
| FR-057 | Free Day | CV | `PUT …/days/{id}/flexible`; `FreeDayFr057Tests`, `mealPlanUi.test.js` | Drinks on a free day only via food photos. Priority: Should |
| FR-058 | AI Assistant | CV | Ask AI on every tab; `bottomNav.test.js`, `AiAssistantServiceTests`, `NutritionAssistantUpstreamErrorTests`; owner phone test 2026-12-25/26 (with FR-023) | Provider and host checks as for FR-023 |
| FR-059 | AI Assistant Scope Restriction | CV | `NutritionAssistantScope`; `NutritionAssistantScopeFr059Tests` | Keyword-based classifier |
| FR-060 | Dietitian Search and Profiles | CV | Directory and browse filters; `DietitianDirectoryFr060Tests`, `DietitianBrowseServiceTests`, `dietitianUi.test.js`; used in the Android FR-067 check and the FR-069/FR-070 iPhone bookings | Only Verified dietitians listed; name SQL function status per host not recorded |
| FR-061 | Dietitian Client Management | CV | `DietitianClientManagementServiceTests` (22/22), `dietitianClientUi.test.js` (6/6; email never returned) | **2026-12-23:** phone-verified on the isolated project: assign, client detail (real name, overview, nutrition, plans, appointments, progress), no email, end assignment with confirmation. `ProposedAssignedClientPublicNames.sql` not executed and not required here (optional hardening). Isolated prototype scope |
| FR-062 | Dietitian Availability | CV | `DietitianAvailabilityServiceTests`, `AvailabilityEligibilityTests` (24/24), `dietitianAvailabilityUi.test.js` (15/15) | **2026-12-23:** owner-confirmed on the phone: create, edit and remove availability, changes shown correctly. Isolated prototype scope |
| FR-063 | Appointment Booking | CV | Booking service incl. duplicate-request and concurrency tests; Android 2026-12-13; iPhone bookings during FR-069/FR-070 (`appointment-booking-idempotency-fr063.md`) | When online methods are enabled the deposit is paid through the FR-069 simulated screens; otherwise the labelled isolated test deposit is offered |
| FR-064 | Appointments | CV | Online and in-person modes; `AppointmentBookingServiceTests` (mode cases), `appointmentBookingUi.test.js`; Android booking check | — |
| FR-065 | Appointment Cancellation and Rescheduling | CV | `AppointmentBookingServiceTests.Fr065`, rollback-only PostgreSQL checks; manual testing confirmed by the project team (`appointment-cancellation-fr065.md`) | `Refunded` is a record only; that document still has stale "not yet run" lines |
| FR-066 | Appointments Notifications | CV | `AppointmentReminderServiceTests`, `appointmentReminders.test.js`; manual testing confirmed by the project team (`appointment-notifications-fr066.md`) | Device-local reminders; that document still says the Android check is to do |
| FR-067 | Dietitian Pricing | CV | Own-price GET/PUT, USD/LBP rules BR-042–BR-049; 35 backend + 11 frontend tests; Android 2026-12-13 (`dietitian-pricing-fr067.md`) | Broad `dietitians_manage` RLS policy |
| FR-068 | Deposit | CV | 50% deposit, 30-minute hold, sweeper, database trigger; isolated SQL applied; rollback-only check; phone check (`deposit-fr068.md`) | Shared project not applied. Since FR-069 the sweeper cycle also runs the payment background work after the sweep; hold rules unchanged |
| FR-069 | Payment Methods | CV | Simulated Card (refused/approved), Whish and OMT, method switching and cancel; server amount and currency; provider verification; workers; Expo screens; automated tests; iPhone checks with database evidence 2026-12-14 (`payment-methods-fr069.md`) | **Approved scope: simulated university prototype.** Real Card/Visa, Whish and OMT merchant integrations not implemented; no real money collected; never collects real card or wallet details (BR-061). Schema on the isolated project only, migrations not recorded, pinned target unchanged, shared/production not applied; trusted-connection query filters instead of RLS for ordinary-user reads |
| FR-070 | Payment History and Receipts | CV | History, details, in-app receipts; backend role scoping (user: own; dietitian: own appointments; clinic administrator: own clinic; others refused; out of view = 404); one confirmation email per verified Succeeded payment; iPhone checks for all three roles; one email delivered (USJ Outlook: Junk); one `PaymentConfirmationEmails` row Sent, Attempts 1, unchanged after repeat access; backend 1,364 / frontend 611 (`payment-history-fr070.md`) | `PaymentConfirmationEmails` on the isolated project only (migration not recorded, pinned target unchanged, shared/production not applied); trusted-connection query filters, no RLS for ordinary-user reads; SMTP needs configured sender credentials (password auth only); iPhone only |
| FR-071 | Clinic Management | CV | Clinic administrator dashboard; clinic information view and edit; read-only clinic clients; Profile view; `api/clinic-admin/clinics` with role and ownership checks (`ClinicManagementService`); `ClinicManagementTests` (31), `clinicAdminUi.test.js` (14); iPhone checks passed 2026-12-15 (user-confirmed; edit and restore checked in the database) (`clinic-management-fr071.md`) | Isolated prototype scope. FR-075 entry point labelled, not built (FR-072, FR-073 and FR-074 now built). Clinics, managers and the ClinicAdmin role are still seeded (FR-077). Tab bar still shows user tabs to this role; no Google-linking section on this Profile |
| FR-072 | Dietitian Management Within Clinic | CV | Clinic dietitian roster, add (Verified dietitians in no clinic) and remove after confirmation; only `Dietitians.ClinicID` changes; removal blocked while upcoming Booked/PendingDeposit appointments exist; `api/clinic-admin/clinics/{id}/dietitians` with role and ownership checks (`ClinicDietitianService`); `ClinicDietitianTests` (26), `clinicAdminUi.test.js` (+7); iPhone checks passed 2026-12-15 (user-confirmed), test account removed and baseline restored (database-confirmed) (`dietitian-management-within-clinic-fr072.md`) | Resolved by FR-073 (2026-12-15): appointments booked with the clinic stay with it after removal, marked as a former dietitian; each add and remove is recorded in the membership history |
| FR-073 | Clinic Appointments and Availability | CV | Stored appointment ownership and attribution, read-only clinic appointments (former dietitians marked), clinic availability management, append-only membership history and availability audit, stored-ownership RLS, reschedule keeps ownership; schema applied to the isolated project; rolled-back database verification 168 / 168; iPhone checks for Clinic Admin, Regular User and Dietitian (user-confirmed); final read-only database verification 2026-12-15; `ClinicAppointmentsTests`, `ClinicAvailabilityTests`, `ClinicOwnershipSchemaTests`, `AppointmentBookingServiceTests.Fr073`/`.ListBatching`/`.RescheduleSlots`, `PaymentHistoryFr073Tests`, `DeletionProfessionalAuditTests`, `clinicAdminUi.test.js` (`clinic-appointments-availability-fr073.md`) | Isolated prototype scope; shared/production not applied, migration not recorded. RLS policy byte-identity **NOT VERIFIED** (no snapshot of the applied text); platform Admin actor **NOT TESTED** (no Admin account). The 29 earlier appointments stay Unresolved (NULL `ClinicID`) by approved decision, with no backfill. In-person address still from the dietitian's current clinic |
| FR-074 | Clinic Statistics and Financial Information | CV | Read-only statistics and financial information for one managed clinic by period (BR-064–BR-076); `api/clinic-admin/clinics/{id}/statistics`, one ownership-gated query (`ClinicStatisticsService`); `ClinicStatisticsTests` (40), `clinicAdminUi.test.js` (+7); isolated PostgreSQL: endpoint = independent SQL for 11 periods, all 60 timed calls under 2 s; iPhone checks passed 2026-12-16 (user-confirmed); final read-only database verification passed, database unchanged (`clinic-statistics-financial-fr074.md`) | Isolated prototype scope. LBP, unexpected currencies, refunds and other non-Succeeded deposits and platform-fee exclusion NOT VERIFIED on PostgreSQL (USD Succeeded data only; automated tests only). On-screen only (no CSV/PDF). The 29 pre-FR-073 appointments are not in any clinic's statistics |
| FR-075 | Platform Clinic Fee | CV | Monthly per-clinic fee (BR-077–BR-094): append-only price schedule, snapshot fee per clinic and month due on the 10th, simulated payment, waiver; `api/clinic-admin/clinics/{id}/platform-fees`, `api/admin/platform-fees`; `PlatformClinicFeeTests` (52), `platformFeeUi.test.js` (13); database protection applied to the isolated project; 38/38 HTTP checks; disposable PG17 environment: parity 0 differences, services 8/8, HTTP 116/116, iPhone 11/11 | iPhone pre-January 21/21 PASS. NFR-002 fee endpoints PASS on the isolated project. CV by owner acceptance 2026-12-16; deferred (not yet performed): live January 2027 fee path (`platform-clinic-fee-fr075.md`) |
| FR-076 | Independent Dietitian Accounts | CV | Register as a Dietitian (Pending application), System Administrator Approve & Verify / reject with reason, Verified independent account (`ClinicID = NULL`), Verified gate on provider tools, own professional profile, "Independent" directory label; `DietitianApplicationTests`, `DietitianApplicationSchemaTests`, `dietitianApplicationUi.test.js` ([`independent-dietitian-accounts-fr076.md`](independent-dietitian-accounts-fr076.md)) | Schema applied to the isolated project 2026-12-19 (owner-approved hash); backend 1,697/1,697, frontend 680/680, iOS export 2,117 modules, database-login probes 25/25, HTTP 44/44 (before BR-105); BR-105 (independent appointments do not block clinic removal) covered by 8 backend tests and iPhone steps 12–15; iPhone steps 1–15 owner-confirmed 2026-12-19; optional step 16 not performed |
| FR-077 | System Administration | CV | System Administrator module: overview, users and suspension (gate off), clinics and managers, dietitian applications, foods, meals/recipes (BR-115, BR-116), restaurants and dishes, AI settings, read-only audit log, platform fees; `api/admin/*` (12 controllers, all `[Authorize]`, stored Admin role checked server-side); 27 named backend classes 623/623, frontend 803/803, web export (`system-administration-fr077.md`) | CV 2026-12-21 (isolated prototype scope). The owner's live System Administrator phone checks passed, and the AI client-write probe passed. All six database scripts are applied to the isolated project only. The suspension gates are off (owner decision). Accepted exceptions: live suspension actions not tested; paging over several pages not tried; no user detail screen. Scope: reports are the overview statistics, payments the status counts plus FR-075 fees, notifications the sent/unsent monitoring (delivery belongs to FR-079) |
| FR-078 | Dietitian Verification | CV | Only Verified dietitians shown or bookable; dietitians see their status; System Administrator verification screen and `api/admin/dietitian-verification` (Pending → Verified / Rejected, stored Admin role, audited in one trusted transaction, BR-117–BR-119); `AdminDietitianVerificationTests` 16/16, `adminDietitianVerificationUi.test.js` (`dietitian-verification-fr078.md`) | CV 2026-12-21 (isolated prototype scope): owner's phone checks passed; final read-only database check matched (verify test account Verified, reject test account Rejected, 2 audit entries, other accounts unchanged). No rejection reason stored; Verified cannot be revoked; list capped at 500; booking of the newly verified test account not tried (no price) |
| FR-079 | Notifications | CV | Local water, planning-period and appointment reminders with preferences (FR-046, FR-052, FR-066); FR-079 meal and drink reminders from the current plan, one-time new-plan and weekly progress-report notices, `api/account/notification-preferences` (Meal, Drink, PlanGenerated, Progress); `NotificationCategoryPreferenceServiceTests`, `planNotifications.test.js` (`notifications-fr079.md`) | CV 2026-12-22 (isolated prototype scope): live checks passed (2026-12-21 and 2026-12-22), including settings, defaults, persistence, role access, the new-plan notice, actual meal (08:00) and drink (10:30) reminder delivery and tap navigation, and unaffected water, appointment and plan-period reminders. Premium weekly progress notice verified live 2026-12-22 with `fr081.premium@example.test` (arrived; opened the Weekly Nutrition Report), resolving the earlier owner-accepted exception. Device-local delivery only (no remote push); fixed reminder times per slot type (plans store no meal times); progress notices only from completed weekly reports (Premium). FR-070 payment emails are confirmations, not FR-079 notifications |
| FR-080 | Progress Photos | CV | `ProgressPhotoService`, `ProgressPhotosController`, `/progress-photos` screen; existing `MediaFiles` (`ProgressPhoto`) and private bucket, signed URLs | CV 2026-12-22 (isolated prototype scope): live checks 1–8 passed (upload, gallery, view, compare, delete, validation, cross-user and role refusal). Owner-accepted exception: existing body-assessment preservation NOT VERIFIABLE (not passed, not failed; no existing assessment data; automated regression tests are supporting evidence only). No dietitian view; 100-photo limit; no per-photo notes (Priority: Should) |
| FR-081 | Goal Progress | CV | `GoalProgress` on progress analytics for all tiers (current goal period plus earlier periods from `GoalChanges`); Progress → Goal tab; `ProgressAnalyticsServiceTests` (FR-081 tests), `goalProgressUi.test.js` (`goal-progress-fr081.md`) | CV 2026-12-22 (isolated prototype scope): live checks passed on two Free accounts and one Premium account (current goal, earlier goal history, empty states, no invented values, Premium Overview and Detailed unchanged). Limitations: weight-based only (no target weight in the model); the first period has no start date because GoalChanges begin at the first change |
| FR-082 | Goal Modification | CV | Profile goal change records `GoalChanges`; assessment outdated, then recalculation and new plan; `NutritionAssessmentServiceTests.Goal_change_marks_assessment_outdated` | Automated tests added 2026-12-22. Approved plan expiry added 2026-12-22: recalculation after a goal change sets the active plan to `Expired`, a replacement can be generated at once (`MealPlanServiceTests.PlanExpiry.cs`, `planExpiryUi.test.js`) (`goal-modification-fr082.md`). Migration `AddMealPlanExpiry` applied to the isolated project 2026-12-22 and verified (`Scripts/ApplyMealPlanExpiry.sql`). PostgreSQL rollback and concurrency verified 2026-12-22. CV 2026-12-22 (isolated prototype scope) after live phone verification; a live-found replacement-generation bug (automatic retry after a client timeout) was fixed and regression-tested. Personal meal/water history not visually verifiable on the tested account (automated tests only) |

## Non-functional requirements (NFR-001 – NFR-012) — audit of 2026-12-15

Not counted in the 82 FR totals. No NFR is CV: none has been measured or tested against its own criterion. NFR totals: IT 8 · P 2 · M 2 (unchanged categories from 2026-12-14). *2026-12-23:* NFR-004 **P → IT** on owner approval after the application-layer tests and the isolated-project RLS verification and TRUNCATE revocation (see its row); `ProposedSupabaseAuthRlsAndStorage.sql` now carries the same two TRUNCATE statements. NFR totals now: **IT 9 · P 1 · M 2**. *2026-12-23 (later):* NFR-004 **IT → CV** on owner approval (isolated prototype scope; owner-accepted second-clinic verification limitation; see `security-nfr004.md`), so the statement above that no NFR is CV no longer holds. NFR totals now: **CV 1 · IT 8 · P 1 · M 2** (12). *2026-12-24:* NFR-005 **P → IT** on owner approval, with the permanent-deletion exception (see `privacy-nfr005.md`). NFR totals now: **CV 1 · IT 9 · P 0 · M 2** (12). *2026-12-24 (later):* NFR-012 **M → P** on owner approval (see its row). NFR totals now: **CV 1 · IT 9 · P 1 · M 1** (12). *2026-12-24 (after the restore test):* NFR-012 **P → IT** on owner approval. NFR totals now: **CV 1 · IT 10 · P 0 · M 1** (12). *2026-12-24 (first backup kept):* NFR-012 **IT → CV** on owner approval. NFR totals now: **CV 2 · IT 9 · P 0 · M 1** (12). *2026-12-24 (NFR-006):* NFR-006 **IT → CV** on owner approval after the two-session PostgreSQL tests and the meal-log index on the isolated project (`data-integrity-nfr006.md`). NFR totals now: CV 3 · IT 8 · P 0 · M 1. *2026-12-26:* NFR-002 **IT → CV** on owner approval (Maria Moussallem), for the measured read requests; the parts not measured are listed in its row. NFR totals now: **CV 4 · IT 7 · M 1**. *2026-12-26 (later):* NFR-007 **M → P** on owner approval (Maria Moussallem), because monitoring now runs. NFR totals now: **CV 4 · IT 7 · P 1 · M 0**. *2026-12-26 (NFR-003):* NFR-003 **IT → CV** on owner approval (Maria Moussallem) after the automated tests, the web check and the iPhone check. NFR totals now: **CV 5 · IT 6 · P 1 · M 0**. *2026-12-26 (NFR-008):* NFR-008 **IT → CV** on owner approval (Maria Moussallem) after the failure tests and the iPhone check without a connection. NFR totals now: **CV 6 · IT 5 · P 1 · M 0**. *2026-12-26 (NFR-010):* NFR-010 **IT → CV** on owner approval (Maria Moussallem) after the inspection, the automated tests and the iPhone checks with large text and VoiceOver. NFR totals now: **CV 7 · IT 4 · P 1 · M 0**. *2026-12-27 (NFR-005):* NFR-005 **IT → CV** on owner approval (Maria Moussallem) after the privacy tests (394/394) and the body-photo deletion check on a phone; permanent account deletion stays an accepted exception. NFR totals now: **CV 8 · IT 3 · P 1 · M 0**. *2026-12-27 (NFR-011):* NFR-011 **IT → CV** on owner approval (Maria Moussallem) of the projected workload (1,000 accounts, 25 people active at once) and the local load test. NFR totals now: **CV 9 · IT 2 · P 1 · M 0**. *2026-12-27 (latest):* NFR-001 **IT → CV** on owner approval, with iOS 26 or newer and Android 10 or newer as supported versions. NFR totals now: **CV 10 · IT 1 · P 1 · M 0** (12).

| ID | Name | Status | Evidence | Remaining / verification gap |
|---|---|---|---|---|
| NFR-001 | Mobile Platform Compatibility | CV | Expo SDK 58; iOS and Android configured; Android checks (FR-063, FR-067, FR-068) and iPhone Expo Go checks (FR-047–FR-050, FR-069, FR-070); Android, iOS and Web bundle exports 2026-12-14 | iOS 26 or newer chosen and tested; Android 17 (2026-12-26) and Android 10 (2026-12-27) tested on virtual phones. Five Android problems (large photos, water and appointment reminders, keyboard, sheets) fixed, with tests. *2026-12-27:* **IT → CV**; "iOS 26 or newer" and "Android 10 or newer" and the status approved by the project owner (Maria Moussallem). Not covered: Android 11 to 16, an installed build outside Expo Go. See [`mobile-compatibility-nfr001.md`](mobile-compatibility-nfr001.md) |
| NFR-002 | Performance | CV | Caching, indexes, paged payment history (limit 1–50) | Measured 2026-12-16 against the isolated project: FR-074 statistics and FR-075 fee endpoints under 2 s on every call; payment history (FR-070) median 1.6–1.9 s with 5–12 of 30 calls over 2 s, so the target is not yet met overall. *2026-12-25:* payment history now makes 3 database trips instead of 5–7 (`PaymentHistoryPerformanceTests`, 9 tests; backend 2,601/2,601 without database tests, frontend 925/925). **The 2026-12-16 times are older than the suspended-account check of 2026-12-23, which adds about 5 trips to every signed-in request, so they no longer show today's speed.** **Measured live on the isolated project the same day (approved): target not met.** 3 of 343 calls on 20 read-only endpoints finished within 2 s; medians 2.6–12.2 s, with 6 calls at a time from the development computer to the database in Tokyo. **Measured again after the session change** (2 trips instead of 5 for the account check; tested on a local PostgreSQL 17): 32% of calls within 2 s with 6 at a time and 40% with 1 at a time, against 0.9% before; part of this comes from a faster connection. *2026-12-26:* **measured with the API in Azure India: 94.2% within 2 s with 6 at a time and 94.6% with 1 at a time.** Progress analytics (about 3.7 s) caused 15 of the 22 slow calls. **After reducing it from 29 to 7 database trips, measured again in Azure the same day: 98.8% (514 of 520) with 6 at a time and 99.5% (207 of 208) with 1 at a time, so the measured read requests meet the 95% target.** First calls are not counted; with them it is 94.7% and 97.9%. Not measured: saving actions and administrator pages. Maria checked the main screens on a phone against Azure by hand: "All worked". See [`performance-nfr002.md`](performance-nfr002.md) **2026-12-26, latest measurement (API in Azure, commit `ca3ae81`): 99.8% (519/520) and 99.0% (206/208) of the measured read requests within 2 s; 97.4% and 98.3% with first calls. Target met for these requests.** Not measured: saving, administrator pages, weekly reports, bookable times (`performance-nfr002.md`, section 19). **IT → CV on 2026-12-26, approved by the project owner (Maria Moussallem) with these parts accepted as not measured:** saving actions, administrator pages, weekly reports, bookable times and app screen times on a phone. The first request after a restart can still take over 2 s. |
| NFR-003 | AI Processing Feedback | **CV** | Every AI and planning screen shows a spinner with words; 7 automated tests; seen in the web version with fake data and confirmed by the owner on an iPhone (2026-12-26). See [`ai-feedback-nfr003.md`](ai-feedback-nfr003.md) | Accepted by the owner (2026-12-26): food photo and assistant messages not checked on a phone; no screen reader test |
| NFR-004 | Security | CV | JWT validation; roles from `Users.Role`; ownership and role checks; clinic administrators now have one scoped function (FR-070 clinic payments) and Admin is refused; payment endpoints rate-limited; callbacks verified; no card or wallet data collected | ~~No admin or clinic-management functions~~ (outdated: FR-071 clinic management and FR-077 system administration are CV). *2026-12-23 (NFR-004 application layer):* `EndpointAuthorizationCoverageTests` (4/4) checks every controller action: [Authorize] unless on an explicit anonymous allow-list (Auth sign-up/sign-in/refresh/sign-out/OAuth exchange/readiness, signed payment callbacks, simulated checkout, static Home web shell), and 182 protected actions answer 401 to an anonymous caller before touching any service (3 reviewed exceptions behind [Authorize]: static `MealPlan.GetSettings`, Admin Suspend/Reactivate gate-first). Existing role (Dietitian, ClinicAdmin, Admin 403) and other-user ownership tests cover meal plans, logs, progress, appointments and payments; security groups 1198/1204 passed (6 failures are stale migration-order schema tests expecting `AddCatalogRetirement` as last migration, unrelated). *2026-12-23 (NFR-004 database layer, isolated project only, owner-approved):* (1) `Scripts/VerifyNfr004RlsOwnershipIsolated.sql` (rollback-only, SHA-256 `2c099c99…4fce4213`, guarded runner): all 33 public tables with a `UserID` column have RLS on (1–4 policies each); acting as ordinary user A (`authenticated`, JWT sub = A), A sees all of its own rows and 0 of user B's rows on every table (including FoodLogs, MealPlans, MealChanges, NutritionAssessments, Users, UserProfiles, Subscriptions, WeeklyNutritionReports, GroceryLists where B owns rows), and UPDATE/DELETE of B's rows affects 0 rows on all 33; `anon` is denied on all 33 and holds no privilege on `Payments`. (2) Finding: `authenticated` held TRUNCATE (which bypasses RLS) on 63 of 73 public tables, `Payments` included. Owner-approved `Scripts/RevokeClientTruncatePublicTables.sql` (SHA-256 `36873194…da2f82c7`) applied: `REVOKE TRUNCATE ON ALL TABLES IN SCHEMA public FROM anon, authenticated;` and `ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public REVOKE TRUNCATE ON TABLES FROM anon, authenticated;`. In-transaction before/after digests: client TRUNCATE grants 63 → 0, postgres default client TRUNCATE entries 2 → 0; unchanged: client SELECT/INSERT/UPDATE/DELETE (257), service_role privileges (201), all other privileges (2,920), other default privileges (278), policies (147), functions (245), triggers (54), relations (73). The probe re-run afterwards gave the same ownership/anon results with `authenticated` TRUNCATE on 0 tables. *Role coverage (2026-12-23):* Admin family: 14 test files run User/Dietitian/ClinicAdmin and expect Forbidden. Clinic family: ClinicStatistics (service + HTTP), ClinicAvailability, ClinicManagement, ClinicAppointments, ClinicDietitians, ClinicPlatformFees refuse User, Dietitian and platform Admin and give another clinic's administrator NotFound. Dietitian family: pricing (FR-067 theory User/ClinicAdmin/Admin → 403), availability, client management, profile already covered; the one gap, dietitian appointment list/detail/cancel, is now covered by `AppointmentBookingServiceTests.Nfr004.cs` (User/ClinicAdmin/Admin → NotDietitian; another dietitian sees none of the appointment, the booked dietitian does). `SecurityScriptInvariantTests` now forbids any TRUNCATE command in the proposed script and requires the two TRUNCATE revocations. ~~Still open (optional, beyond the SRS criterion): DB-level checks for professional roles, inserts claiming another owner and child tables without `UserID` were not in the probe~~ (closed below); the shared project is untouched (out of scope); `ProposedSupabaseAuthRlsAndStorage.sql` now includes both TRUNCATE statements (file edit 2026-12-23, not executed). *2026-12-23 (professional roles, run 2, `VerifyNfr004ProfessionalIsolationIsolated.sql`, rollback-only):* raw 22 checks, 21 PASS, 1 FAIL, 2 skipped/inconclusive; unassigned dietitian sees 0 and assigned dietitian reads but cannot delete on 7 tables and PlanDays; WaterLogs/ActivityLogs cross-owner inserts refused 42501; the FoodLogs FAIL was a refusal by the intentional `food_logs_enforce_schedule` trigger (P0001) before RLS. *2026-12-23 (run 3, `VerifyNfr004RemainingGapsIsolated.sql`, rollback-only, run once, fingerprint verified, psql exit 0, ROLLBACK):* 2 of 2 owner-created FoodLogItems fixtures (removed by rollback); FoodLogItems own read, cross-user denial, assigned-dietitian read and unassigned denial PASS; FoodLogs insert claiming another owner refused 42501 after a successful control insert. Raw summary 8 checks, 5 PASS, 3 FAIL, 0 INCONCLUSIVE. **Correction (2026-12-23, documentation only):** the 3 clinic FAILs came from test cohorts built on the dietitian's current clinic; the live policy is the FR-073 stored-`ClinicID` policy. Against it, the administrator saw exactly the 4 stored-clinic appointments (3 + 1, the 1 being stored at their clinic after its dietitian left), 0 of the other 30, changed 0 rows outside their clinic, and saw only the payment of a stored-clinic appointment. Corrected interpreted summary: 8 checks, 8 PASS for the behaviours exercised. No post-rollback database check was run. **Owner-accepted verification limitation:** one clinic and one clinic administrator exist, so cross-clinic isolation with a second clinic administrator was not demonstrated (untested, not failed). **2026-12-23: IT → CV** on owner approval for the isolated prototype scope. Full evidence: `Docs/implementation/security-nfr004.md` |
| NFR-005 | Privacy | CV | Owner and role scoping; payment reference hidden from professionals; client email never returned; SMTP values and recipients never logged; test-recipient override. *2026-12-24:* `PrivacyAccessMatrixTests` (26/26) checks personal, medical, nutrition, progress and photographic data by role; with the existing privacy tests 358/358 (`privacy-nfr005.md`) | Permanent deletion disabled and never executed (a request removes nothing). ~~RLS unverified~~ (outdated: verified on the isolated project under NFR-004; not on the shared project). *2026-12-24:* direct database access narrowed on the isolated project (`ProposedNfr005PrivacyPolicies.sql`, applied; live check 24/24): photos are owner-only, administrators no longer read photo rows, body assessments or medical conditions, and assigned dietitians keep the last two; not applied to the shared project. **Owner-accepted exception (2026-12-24):** permanent deletion stays disabled and was never executed. The base RLS script carries the same policies (file edit only). iPhone check after the change passed 2026-12-24 (choose, view and delete a progress photo). Direct profile access is now owner-only on the isolated project (`ProposedNfr005ProfileNameOnly.sql`, applied 2026-12-24; live check 24/24): an assigned dietitian directly gets only the name, and an administrator no other person's `Users` or `UserProfiles` row; the API still sends the dietitian six care fields. My clients checked in the app after that change: all details show. ~~Open: body-assessment photos depend on FR-006.~~ Body-photo deletion checked on a phone 2026-12-26/27 with the simulated scan. P → IT 2026-12-24 on owner approval. *2026-12-27:* **IT → CV**, approved by the project owner (Maria Moussallem). Not covered: real AI provider, shared project |
| NFR-006 | Data Integrity | CV | Triggers, unique and exclusion indexes, conditional updates; rollback-only PostgreSQL checks (FR-068, FR-069); real simultaneous PostgreSQL writes for FR-041 (shared project, historical) and FR-082 (isolated project); email claim/mark prevents duplicate sends. *2026-12-24:* audit, then a per-user database lock for water completion, step sync and plan generation (`Data/UserWriteLock.cs`); two-session tests on a temporary local PostgreSQL 17, then on a local copy of the isolated project's structure including appointments and deposits: 28/28 after adding the missing meal-log index locally; backend without database tests 2,496/2,496 (`data-integrity-nfr006.md`, sections 7 and 8) | ~~Three gaps found 2026-12-24~~ (fixed the same day). ~~Meal-log index `UX_FoodLogs_PlanMealSlot` missing in the isolated project~~ (applied and verified there 2026-12-24, section 9); **CV 2026-12-24 on owner approval**, with these accepted limitations: dietitian cancellation, clinic fees, subscriptions and progress records not tested with two simultaneous sessions; choosing a meal while asking for new options not tested or fixed; not checked in the app; existing data not checked for old duplicates; shared project not applied |
| NFR-007 | Availability | P | API hosted in Azure with Always On; `/health`; UptimeRobot checks it every 5 minutes since 2026-12-26 and emails the owner (`availability-nfr007.md`) | *2026-12-26:* **M → P**, approved by the project owner (Maria Moussallem). A full measured month against the 99% target is missing (earliest 2027-01-26); alert email not confirmed; `/health` does not test the database |
| NFR-008 | Reliability of External Services | **CV** | Six problems fixed and 40 new failure tests for AI, restaurant, payment and notification failures; earlier records are kept (2026-12-26). See [`external-service-failures-nfr008.md`](external-service-failures-nfr008.md) | Checked on an iPhone without a connection and accepted by the owner (2026-12-26): payments are simulated; outside fitness service not connected (FR-047) |
| NFR-009 | Usability | IT | Labelled primary actions; status labels and receipts in plain language | No usability study with outside users: none are available, so the owner (Maria Moussallem) decided on 2026-12-27 to leave this at IT. The study plan is ready as future work (`usability-nfr009.md`) |
| NFR-010 | Accessibility | **CV** | Whole app inspected and problems fixed (2026-12-26): contrast, roles, labels, menu and sheets for screen readers, large text; 7 automated tests. See [`accessibility-nfr010.md`](accessibility-nfr010.md) | Large text and VoiceOver in the plan menu checked on an iPhone and accepted by the owner (2026-12-26): VoiceOver not checked on every page, TalkBack not checked, a few light colors below the recommended contrast |
| NFR-011 | Scalability | CV | Stateless API; indexes; paged queries | Per-instance rate limits. ~~No load test.~~ Local load test 2026-12-27 (`scalability-nfr011.md`): 0 failures up to 100 active users; the limit is the number of database connections. Pool size of the isolated project raised from 15 to 40 (2026-12-27). *2026-12-27:* **IT → CV**, workload and status approved by the project owner (Maria Moussallem). Not covered: a load test on the hosted server |
| NFR-012 | Data Backup and Recovery | CV | *2026-12-24:* recovery policy approved by the owner; photo files accepted as not backed up. **Controlled restore test passed** on the isolated project's database: one read-only dump restored into an empty local PostgreSQL 17, all 111 tables and 2,823 rows equal by content digest, with the same constraints, policies, functions, triggers and client permissions; ownership and rule checks passed on the copy; one deliberate change was detected (`backup-recovery-nfr012.md`, section 12). **First encrypted backup made and checked** (section 14; `Scripts/Backup-IsolatedDatabase.ps1`) | Backups are made by hand each week (by Maria; Maria and Sarah both hold the password; next due 2026-12-31). **Owner-accepted limitations:** photo files are not backed up; one copy, on Maria's laptop only. Not tested: a new Supabase project, sign-in or the app on a restored copy, the shared project. Supabase plan unknown. M → P → IT → CV 2026-12-24 on owner approval, isolated prototype scope |

---

## Operational & technical tasks

| Task | Status | Notes |
|---|---|---|
| PR #2 tip `debcf52` | Open — do not merge blindly | Cherry-pick provider quota message/tests; discard obsolete status numbering |
| AI / Food Photo provider credits | External | |
| UserConnection / SeedProfileLookups / RLS | Ops / Pending Approval | Resolved on the isolated project (2026-12-22, FR-002); shared/production only |
| Meal swap durable trigger | Pending Approval (shared/production; applied on the isolated project 2026-12-23) | FR-016 |
| Free AI/Photo UsageLimit SQL | Pending Approval if needed | FR-023/024 |
| TargetMigration | Locked | `20261114105432_AddMealCatalogSeed` |
| In-app Premium purchase | Blocked / unspecified | |

---

## Addendum requirements (outside the 82-FR SRS v0.2 baseline)

| ID | Title | Status | Evidence | Remaining / limitations |
|---|---|---|---|---|
| FR-083 | Subscription Management (Free and Premium) | **CV** (owner-accepted 2026-12-26) | Rules D1–D15, M1–M7, C1–C8 approved 2026-12-23; [`../requirements/srs-addendum-fr083.md`](../requirements/srs-addendum-fr083.md); [`subscription-management-fr083.md`](subscription-management-fr083.md). Backend related tests 551/551; frontend 913/913; isolated PostgreSQL verifier PASS (2026-12-23, `oyfkgluxjnflnppkijyb` only); owner iPhone: email onboarding → plan choice → profile → Premium, Card purchase confirmed by the server, purchase terms, meal-change and weekly-report upgrade prompts. Simulated payments only. | Not device-tested: Whish/OMT, decline/cancel, cancel and undo renewal, subscription and payment history, 201 registration path, Google path, admin audit view. Blocked: renewal window and Home reminder (no account in its window), AI and food-photo prompts (no AI provider), email delivery, suspension (gates off). Excluded: A2 payment-history detail, Google plan choice (Option B), promotions and trials. See [`fr083-acceptance-test-matrix.md`](fr083-acceptance-test-matrix.md). |

## Product decisions still required

3. BR-008 option counts.  
4. FR-010/021 home budget ranking vs FR-028-only.  
5. FR-006: keep simulated forever or require real composition AI. *(Decided 2026-12-22: Option A, real provider with simulated fallback; FR-006 CV 2026-12-26.)*  
6. Desktop SRS summary/traceability fix + replace outdated repo `.docx`.

---

## Consistency review

| Check | Result |
|---|---|
| FR-001–040 | Independently verified; several demoted from Complete → IT/P |
| FR-037 | Allergies (**CV**) |
| FR-040 | Photo Analysis (**CV** analyze-only) |
| FR-041 | Confirmation (**CV**) — confirm + concurrency/quantity hardening complete; isolated-project concurrency run is an owner-accepted exception (2026-12-23) |
| FR-023/024 | **CV** (2026-12-26, owner phone test); host UsageLimit SQL still Pending Approval for other hosts |
| FR-067 | Dietitian Pricing (**CV**) — no migration; existing appointment snapshots preserved; only the isolated Supabase project used |
| FR-069 / FR-070 | **CV** for the approved prototype scope; limitations kept in their rows |
| FR-068 | Deposit (**CV**) — migration `20261213120000_AddAppointmentCreatedAt` + companion SQL applied to the isolated project only (shared project **Pending Approval**); existing appointment and payment records verified unchanged; TargetMigration unchanged |
| Coverage | All 82 FRs listed exactly once (FR-001–FR-046 by section, FR-047–FR-082 in the table); totals 58 + 9 + 12 + 3 = 82 (2026-12-15, after FR-073 verification) |
| TargetMigration / app behavior | Unchanged in docs/verification passes |

---

*End of canonical FR-001–FR-082 status.*
