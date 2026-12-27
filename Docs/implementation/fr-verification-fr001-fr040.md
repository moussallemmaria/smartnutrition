# FR-001 – FR-040 independent verification (new SRS)

**Date:** 2026-12-03  
**Branch:** master @ post-206e730 (verification docs commit follows)  
**SRS:** Desktop detailed tables (authoritative). Extract used for AC text.  
**Scope:** FR-001 through **FR-040 inclusive** (Photo Analysis). **FR-041 Confirmation excluded.**  
**Method:** Read SRS AC + inspect Controllers/Services/UI/tests. Status docs were **not** trusted as evidence.

**Status key**

| Code | Meaning |
|---|---|
| **CV** | Complete and verified — AC satisfied in implementation **and** covered by tests that assert the AC |
| **IT** | Implemented but insufficiently tested |
| **P** | Partially implemented |
| **M** | Missing |
| **B** | Blocked (product decision, data, or external dependency) |

---

> **FR-001 update (2026-12-22, supersedes the FR-001 row below):** the gaps were closed on 2026-12-10 (`AuthJourneyFr001Tests`, `authSession.test.js`), and live phone verification passed on 2026-12-22. FR-001 is **CV**; see [`register-sign-in-fr001.md`](register-sign-in-fr001.md). The row below is kept as the 2026-12-03 record.

> **FR-002 update (2026-12-22, supersedes the FR-002 row below and item 6 of the remaining list):** the `UserConnection` and `SeedProfileLookups` gaps are resolved for the isolated project, Profile service and API tests were added (`ProfileServiceFr002Tests`, `ProfileApiFr002Tests`, 21/21), and Android phone checks passed. FR-002 is **CV**; home-plan budget ranking belongs to FR-010. See [`profile-fr002.md`](profile-fr002.md). The row below is kept as the 2026-12-03 record.

> **FR-004 update (2026-12-22, supersedes the FR-004 row below and item 5 of the prioritized gaps):** Google-only accounts now re-confirm through the existing Google OAuth PKCE flow before a deletion request (email/password accounts still re-enter their password; the server still requires a token issued within 5 minutes). Automated: frontend 73/73 (new `deletionReauth.test.js`), backend deletion and auth suites 114/114, `DeletionJwtPipelineTests` 8/8, build 0 errors. Live iPhone checks on the isolated project passed for request, use while pending, cancellation and restart, with both an email/password and a Google account. FR-004 is **CV** with an approved exception: permanent deletion processing is implemented but disabled outside the dedicated deletion lab and has **not** been executed or verified against PostgreSQL, Supabase Storage or Supabase Auth; no permanent deletion has been performed. See [`deletion-fr004.md`](deletion-fr004.md). The row below is kept as the 2026-12-03 record.

## Verification matrix

| FR | Title | Acceptance criteria (SRS) | Implementation evidence | Test evidence | Status | Remaining work |
|---|---|---|---|---|---|---|
| FR-001 | Register & Sign In | Create account, log in, log out, access own account data | AuthController signup/signin; SupabaseAuthService; src/app/sign-in.js, sign-up.js; logout via clearSession; JWT [Authorize] + ownership on account APIs | SupabaseAuthServiceTests (signup/signin); ownership via SyncServiceTests cross-user. **No** logout AC test; **no** full register→protected-read E2E | **IT** | Add logout + ownership journey tests |
| FR-002 | Profile | Enter/view/edit profile; updates used in assessments/plans | ProfileController GET/PUT/options; ProfileService; edit UI; plan restriction re-apply on save | ProfileRulesTests; assessment outdated-on-weight-change; **no** ProfileController integration suite | **P** | UserConnection/SeedProfileLookups ops; API integration tests |
| FR-003 | Data | Changes on one device available on another | GET /api/sync SyncService (account, profile, plan, progress, tracking, nutrition); mobile force-refresh Home/Profile | SyncServiceTests; syncUi.test.js force/focus. **No** two-device automated proof. *2026-12-23 (two-device live test, wording corrected the same day):* on an Android phone and an iPhone signed into the same Premium account, 7 owner-observed synchronization tests passed, demonstrating synchronization in both directions across the tested data categories: 6 direct scenarios (water, meal completion, undo of meal completion, profile, workout, steps) and the notification-preference test. 2 supplementary checks also passed: nutrition assessment compared on both devices (existing data only, no update or recalculation) and independent sessions (signing out on Android did not sign out the iPhone). Restaurant dish selections stay device-local by design (FR-034). Not every data type was tested; only a regular user. Report: `fr003-two-device-live-test.md`. | **CV** | Live two-device verification by the owner (not automated); dietitian/clinic-admin sessions and some data types untested |
| FR-004 | Deletion | Submit deletion request; system processes per retention policy | Request/cancel APIs; 30-day wait; DeletionProcessor gated by PermanentProcessingEnabled (**false** by default) | DeletionServiceTests, DeletionPolicyTests, DeletionLifecycleTests (isolated). Default deploy does **not** process permanent delete | **P** | Approved: permanent processing off outside isolated host — AC “processes” incomplete on default config |
| FR-005 | Assessment | After required profile, display assessment with calculated indicators/targets | NutritionAssessmentController; NutritionCalculator BMI/BMR/TDEE/macros/water; UI | NutritionAssessmentServiceTests, NutritionCalculatorTests, 
utritionAssessmentUi.test.js | **CV** | Live HTTP+DB E2E optional |
| FR-006 | AI Assessment | Upload required images; receive supported body-composition estimates | Upload/analyze APIs; **SimulatedBodyAssessmentAiProvider** explicitly does **not** estimate composition (approved product decision) | BodyAssessmentTests assert simulated disclaimer / **no** composition estimates; real vision provider added (Option A, 2026-12-22); owner phone test 2026-12-25 | **CV** (2026-12-26) | Simulated provider remains the fallback and gives no composition estimates |
| FR-007 | Body Private Assessment | Save or delete photos; system handles choice | Photo-retention PUT; cleanup queue; assessment UI | BodyPhotoRetentionTests, upload/remove in BodyAssessmentTests; UI copy tests | **CV** | Storage cleanup ops on pending jobs |
| FR-008 | Comparison | Select assessments; view available changes | Comparison API; src/app/comparison | BodyAssessmentComparisonTests; comparisonUi.test.js (mapping) | **CV** | Text summaries only (no numeric composition deltas — schema gap) |
| FR-009 | Review | Review assessment, edit profile, recalculate | Readiness/recalculate APIs; nutrition-assessment + planning-review UI | NutritionAssessmentReviewTests, outdated/recalc service tests; UI checklist tests. **No** full edit→recalc journey test | **CV** | Journey integration test optional |
| FR-010 | Personal Plan | Plan consistent with nutritional requirements **and** restrictions | MealPlanService.GenerateAsync + MealPlanGenerator (targets, allergies, prefs, dislikes, medical gate). *2026-12-22:* saved FR-002 budget ranks Home options from real `FoodPrices` only (`LoadBudgetRankingAsync`, `BudgetRanking`); no real prices exist yet, so unverified live — **IT / B** | Restriction/target generation tests in MealPlanServiceTests / MealPlanGeneratorTests. budget ranking tests in `MealPlanServiceTests.BudgetRanking.cs` (7: within/over budget, soft, restrictions kept, missing prices, no budget, currency and effective date, Home flow) | **CV** | Budget ranking implemented (first and adaptive Home plans tested). No current real price source fits the catalog (WFP HDX ends 2022-03, LBP only, raw packs; MoET 2026 PDFs 404). Nothing imported. Needs a dated, attributed price list in the catalog's food forms, then one live plan check *2026-12-23:* **CV** with an owner-accepted exception: real-price budget ranking unverified (`FoodPrices` 0 rows); budget is a soft preference, not a spending cap. |
| FR-011 | Plan Period | Select supported days; schedule covers period | Periods 3/7/14; POST generate with days | Unsupported_period_is_rejected, generate covers period | **CV** | Period list is project assumption |
| FR-012 | Daily Schedule | Meals, snacks, drinks, water targets, nutrition per day | Plan DTO + plan.js (slots, drink, water pill, macros) | Generator layout + water target tests; UI totals tests. **No** full-day UI assertion | **CV** | Stronger UI schedule coverage *2026-12-22:* `dailyScheduleFr012.test.js` (full day: all meal types, drink, water target, calories, macros); phone check 2026-12-22: all shown except Snack, which is by design at 3 meals a day (snacks at 4–6, `MealPlanServiceTests.DailySchedule.cs`); remaining: a 4+ meals-a-day plan shows its Snack — **CV**  *2026-12-23:* phone-verified (Breakfast, Lunch, Snack, Dinner, Drink, water target, calories, macros; meals-per-day change expired the plan and the replacement showed Snack). Expired plans preserved but not viewable (no Previous Plans screen; optional). |
| FR-013 | Meal Options | Three options per applicable meal; user can select | OptionsPerSlot = 3; select API | Plan_covers_the_period_with_three_options_per_slot, etc. | **CV** | **BR-008** custom counts **Blocked** (unspecified) |
| FR-014 | Meal Selection | Selected meal on schedule; nutrition recorded | PUT .../selection + Plan FoodLog upsert | Confirm/uniqueness/concurrency MealPlanServiceTests; UI confirm tests | **CV** | Host unique-index script Pending Approval where needed |
| FR-015 | Meal Swapping | Replacement without allergen/conflicting restriction | POST .../new-options + IsAllowed | New-options + restriction tests | **CV** | SL also cites budget — not applied (see FR-010/021). *2026-12-23:* superseded — swaps are budget-ranked like FR-010 (`ReplaceOptionsAsync` → `SuggestReplacements(..., budget)`); real-price ranking unverified, covered by the FR-010/FR-021 owner-accepted exception |
| FR-016 | Free Modification | First same-day mod free; further need paid plan | Service counts MealChanges; Free DailyMealSwap=1; 402 | Free/second-swap/concurrency tests; UI prompts | **CV** | Durable SQL trigger Pending Approval. *2026-12-23:* applied, enabled and fixed on the isolated project; pending on shared/production only |
| FR-017 | Subscription | Paid modification shows subscription requirement first | Pre-UI prompt + HTTP 402 | Controller 402 test; mealPlanUi blocked prompts | **CV** | No in-app purchase (unspecified) |
| FR-018 | Nutrition Assessment Access | Free or Premium with complete profile can access assessment | No Premium gate on assessment APIs | Assessment incomplete→blocked; Free plan generation path | **CV** | — |
| FR-019 | Basic Meal Plan Access | Free or Premium can generate/view basic plan | Generate/view without Premium entitlement check (always for eligible users) | Free_users_get_the_assessment_and_a_basic_plan | **CV** | — |
| FR-020 | Daily Meal Swap | Free one/day; Premium additional | Entitlement-driven swap status | Daily allowance + Premium multi + expiry fallback tests | **CV** | — |
| FR-021 | Multiple Meal Swaps | Premium >1 meal same day | MultipleMealSwaps unlimited same-day; restrictions on replacements | Multi-swap + allergy tests. **No** budget filter | **P** | Budget-aware swaps Blocked with FR-010 data *2026-12-22:* budget-aware swaps implemented (real `FoodPrices` only); Premium two-swaps budget test; blocked on real prices — **IT / B**. *2026-12-23:* trigger fix + owner phone verification (multiple same-day Premium swaps, persistence, restrictions, Free limit) — **CV**; accepted exception: real-price budget ranking unverified |
| FR-022 | Multi-Day Plan Editing | Premium modify >1 planned day | MultiDayPlanEditing; Free today-only | Free today-only / Premium upcoming-day tests | **CV** | — |
| FR-023 | AI Nutrition Assistant Access | Free limited; Premium unlimited | AiAssistantService monthly message count; Free UsageLimit **5** in current model | Tests enforce 5 when seeded. **Pinned DB** may still have NULL UsageLimit → Free treated uncapped | **CV** (2026-12-26, owner phone test) | Apply ApplyFreeMonthlyUsageLimits.sql on other hosts; provider credits |
| FR-024 | Food Photo Analysis Access | Free limited; Premium unlimited | FoodPhotoAnalysisService counts PendingConfirmation\|Confirmed; Free **3** | Tests enforce 3 when seeded; failures don’t consume. Same NULL-limit host risk | **CV** (2026-12-26, owner phone test) | Apply Free limits SQL on other hosts; vision provider credits |
| FR-025 | Adaptive Meal Plans | Adaptive level by subscription | AdaptiveMealPlanService Basic Free / Advanced Premium | AdaptiveMealPlanServiceTests Free/Premium/expiry | **CV** | Advanced uses history when present |
| FR-026 | Smart Grocery Lists | Free basic; Premium optimized | GroceryListService Basic/Optimized | Free basic / Premium optimized tests | **CV** | Optimized prices need FoodPrices. *2026-12-23:* owner-accepted limitation — no Premium grocery costs until real `FoodPrices` exist (FR-010/FR-021 real-price exception) |
| FR-027 | Restaurant Recommendations | Free limited; Premium advanced | RestaurantRecommendationService Limited/Advanced | Access mode + ranking tests | **CV** | No numeric Free monthly cap (approved) |
| FR-028 | Budget-Based Restaurant Meal Recommendations | Only priced dishes ≤ budget; multi-meal combined ≤ budget; restrictions; show names/prices; Free/Premium levels; no auto plan change | BudgetOptimizationService + controller/UI | Price ceiling, missing price excluded, currency, allergies, multi-meal tests | **CV** | No FX conversion |
| FR-029 | Progress Analytics | Free basic; Premium advanced | ProgressAnalyticsService Basic/Detailed | Free/Premium/expiry tests | **CV** | No HTTP controller tests |
| FR-030 | Weekly Nutrition Report | Premium weekly report | Premium Included; Free Unavailable | Free blocked / Premium aggregate tests | **CV** | — |
| FR-031 | Favorite Meals | Save/view favorites; planning can consider | Favorites CRUD; soft rank in generator | CRUD + favorite ranking / allergen exclusion tests | **CV** | Soft preference only |
| FR-032 | Home Cooking | Recipe + nutrition for home cooking | HomeCookingService eligibility + recipe | Complete recipe / blocked-by-restriction tests | **CV** | Needs usable catalog steps |
| FR-033 | Grocery | Ingredients + quantities for selected recipes | Grocery aggregation from Home confirmed slots | Quantity sum / confirmed-only tests | **CV** | Restaurant slots excluded by design |
| FR-034 | Restaurant Mode | Ordering mode + suitable dish recs | Preparation-mode API; per-slot recommendations | RestaurantModeTests | **CV** | Device-local dish picks (SecureStore) |
| FR-035 | Recommendations | Three suitable dishes; allergens excluded | Slot recommend; allergen conflict checks | RestaurantRecommendationsFr035Tests | **CV** | — |
| FR-036 | Analysis | Menu analyzed; unsuitable filtered | Dish analyzer + filters before analysis | RestaurantMenuAnalysisFr036Tests | **CV** | Pref filter limited to provable diet tags |
| FR-037 | Allergies | Allergen absent from plans, recipes, restaurant recs | IsAllowed + restaurant allergen merge; profile→plan refresh | Generator allergen tests; PlanRestrictionsFr038To040Tests; restaurant allergen tests | **CV** | Catalog/AI allergen coverage limits |
| FR-038 | Preferences and Filtering | Prefs complied with; dislikes not intentional | Diet prefs + dislike resolver; restaurant Veg/Vegan/Pescatarian | Generator + plan-restriction + restaurant diet tests | **CV** | Non-provable restaurant prefs not invented |
| FR-039 | Medical Consideration | Consultation prompt/restriction; no unrestricted auto plans before consultation | New conditions Pending/AutomaticPlanningAllowed=false; generate + new-options blocked; UI banner | Review blocker tests; medical pending/cleared restriction tests; UI banner | **CV** | Clearance is DB flag (no dietitian product workflow yet) |
| FR-040 | Photo Analysis | Food image → identified items + estimated nutrition | Analyze-only POST /api/account/food-photo-analyses; persists items; PendingConfirmation | FoodPhotoAnalysisServiceTests successful analysis + items; UI shaping tests | **CV** | Confirm is **FR-041** (not in scope). Needs vision provider |

---

## Status counts (FR-001–040)

| Status | FRs |
|---|---|
| **CV** | 005, 007, 008, 009, 011, 013, 014, 015, 016, 017, 018, 019, 020, 022, 025, 026, 027, 028, 029, 030, 031, 032, 033, 034, 035, 036, 037, 038, 039, 040 |
| **IT** | 001, 003, 012, 023, 024 |
| **P** | 002, 004, 006, 010, 021 |
| **B** (also) | 006 (real AI), 010/021 budget data, BR-008 counts |

None in this range are **Missing**. **FR-041** is out of range (Confirmation — Missing separately).

---

## Prioritized gaps

1. **FR-041 Confirmation** (next feature; out of this matrix) — analyze stops at PendingConfirmation.
2. **FR-023/024 host entitlements** — pinned migration may leave Free AI/photo UsageLimit NULL → uncapped Free until SQL applied (**Pending Approval**).
3. **FR-010 / FR-021 budget in home plan/swaps** — FR-010 home-plan budget ranking implemented 2026-12-22 (real prices only); FR-010 and FR-021 are CV (2026-12-23) with real-price budget ranking as an accepted unverified exception; real `FoodPrices` data is still missing.
4. **FR-006 body-composition estimates** — simulated provider; AC unmet unless decision accepts Partial forever.
5. **FR-004 permanent deletion processing** — off by default (approved).
6. **FR-002 / FR-003 ops** — UserConnection / SeedProfileLookups required for live profile/sync.
7. **FR-016 durable swap trigger** — Pending Approval.
8. **Test debt** — FR-001 logout/E2E; FR-012 UI schedule (resolved 2026-12-23); controller HTTP tests for 029–030; two-device sync.
9. **FR-038 restaurant prefs** — only Veg/Vegan/Pescatarian provable from menus.
10. **BR-008** custom option counts — Blocked (undefined).

---

## Cross-cutting constraints (unchanged)

- TargetMigration = 20261114105432_AddMealCatalogSeed (locked).
- No behavior changes in this verification pass.
- Authoritative numbering: FR-040 = Photo Analysis.

*End of FR-001–FR-040 verification.*
