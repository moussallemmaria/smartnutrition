# FR-001 – FR-047 implementation status (canonical)

**Baseline:** `master` @ `166e2b2` (merge of PR #3 — FR-014 FoodLog uniqueness).  
**Branch that authored this reconciliation:** `docs/fr-status-fr001-fr047-reconciliation`.  
**SRS source:** `Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_Premium_Original_Title_Style.docx`.  
**Related feature docs:** files under `Docs/implementation/` (linked per FR below).

**Status meanings**

| Status | Meaning |
|---|---|
| **Complete** | SRS acceptance criteria verified in code + tests (ops may still be pending on hosts). |
| **Partial** | Meaningful implementation exists; one or more acceptance or system-level criteria remain unmet. |
| **Missing** | Required behavior is largely absent (schema alone does not count). |
| **Blocked** | Cannot finish correctly without a product decision, data, or external action. |
| **Out of Scope** | Explicitly removed or excluded by project decision. |
| **Pending Approval** | Code/scripts ready; shared/production apply or merge needs explicit human approval. |
| **Merged** | Delivered on `master` and verified (used for FR-014). |

**Pinned migration (do not change):** `DatabaseMigrationRunner.TargetMigration` = `20261114105432_AddMealCatalogSeed`. Later migrations/scripts exist for quotas, retention, and FoodLog uniqueness but are **not** auto-applied by `migrate-database`.

**Approved product decisions (preserve)**

| Topic | Decision |
|---|---|
| FR-004 | 30-day deletion waiting period (`DeletionPolicy.WaitingDays = 30`). Permanent deletion processing remains **disabled** outside an approved isolated host. |
| FR-006 | Simulated body-assessment AI provider is intentional. No real body-composition estimates, weight predictions, diagnoses, or appearance judgments. |
| Guest | Landing / sign-in / sign-up, Continue as Guest, intro video, limited read-only guest experience. No full dietitian profiles, contact, or booking. |
| FR-023 | Free: **5** AI Assistant questions per calendar month (profile TZ, UTC fallback). Premium unlimited. |
| FR-024 | Free: **3** qualifying Food Photo Analyses per calendar month (`PendingConfirmation` \| `Confirmed`). Premium unlimited. Failed unpersisted requests do not consume quota. HTTP **402** when limited. |
| Quotas | No `FeatureUsageEvents` counter. No new quota table. Restaurant recommendations have no numeric monthly cap. Daily meal swap uses `DailyMealSwapQuotas` / service checks. |

---

## Executive summary

### Complete

FR-001, FR-005, FR-007, FR-008, FR-009, FR-011, FR-012, FR-013 (default three options / BR-007), FR-015 (restriction-safe swap), FR-016 (app free-swap rules), FR-017 (subscription gate for paid mods), FR-018, FR-019, FR-020, FR-022, FR-023, FR-024, FR-025, FR-026, FR-027, FR-028, FR-029, FR-030, FR-031, FR-032, FR-033, FR-034, FR-035, FR-036, FR-038, FR-039, FR-040, FR-041, FR-046.

### Merged (verified)

FR-014 — FoodLog on Home meal confirm + `UX_FoodLogs_PlanMealSlot` uniqueness (PR #3 / `166e2b2`).

### Partial

FR-002 (ops: SeedProfileLookups / UserConnection on some hosts), FR-003 (thin sync snapshot), FR-004 (permanent processing intentionally off), FR-006 (simulated AI — approved), FR-010 (budget/`FoodPrices` not applied), FR-021 (multi-swap yes; budget filter no), FR-042/FR-043 (schema + PendingConfirmation only), FR-044 (Plan FoodLog via FR-014; MealSlot Completed/Skipped controls missing).

### Missing

FR-045 (scheduled water completion / water logging APIs & UI), FR-047 (water reminder worker + preference API/UI).

### Blocked

FR-013 / **BR-008** custom option counts (supported counts undefined).  
FR-010 / FR-021 **budget ranking** until real `FoodPrices` data and rules exist.  
FR-003 **fuller sync / conflict policy** pending product decision.  
FR-045 / FR-047 product decisions (occasion count, ml, reminder schedule).  
In-app Premium **purchase** (SRS does not define store checkout; admin/dev Premium only).

### Out of Scope

FR-037 — Budget Planning (ingredient-level costing); superseded by FR-028 restaurant menu prices.

### Pending Approval

| Item | Notes |
|---|---|
| FR-016 production swap trigger | `Scripts/ApplyMealSwapQuotaTrigger.sql` (or RLS script excerpt). Do **not** execute without approval. |
| FR-014 uniqueness on hosts that still need it | Verified applied on team production; companion script for other hosts: `Scripts/ApplyPlanFoodLogMealSlotUnique.sql`. |
| FR-023/024 Free limits seed | Applied/verified on team production; companion: `Scripts/ApplyFreeMonthlyUsageLimits.sql`. |
| SeedProfileLookups / RLS / UserConnection | See operational tasks. |
| PR #2 | `https://github.com/moussallemmaria/smartnutrition/pull/2` — review/rebase vs `166e2b2`; **do not merge** without separate approval. |
| AI / Food Photo provider credits | External billing; live calls may return 429 / `insufficient_quota` / `credit_balance_exhausted`. |

---

## Per-requirement status

### FR-001 — Register & Sign In — **Complete**

**SRS acceptance:** Create account, log in, log out, access own account data.  
**Evidence:** `Controllers/AuthController.cs`, Supabase Auth (`SupabaseAuthService`), `src/app/sign-in.js`, `src/app/sign-up.js`, email confirmation handling on sign-up, JWT ownership on account APIs. Tests: `SupabaseAuthServiceTests.cs`, `SupabaseAccessTokenValidatorTests.cs`, `src/lib/authUi.test.js`.  
**Notes:** Supported method is email/password via Supabase. SRS asks for “preferred supported” methods, not OAuth. No invented extra providers.

### FR-002 — Profile — **Partial**

**SRS acceptance:** Enter, view, edit profile; updates feed assessments/plans.  
**Evidence:** `Controllers/ProfileController.cs`, `Profiles/ProfileService.cs`, `src/app/profile/index.js`, `src/app/profile/edit.js`, restriction re-apply on save (`MealPlanService.ApplyProfileRestrictionsAsync`). Tests: `ProfileRulesTests.cs`, plan restriction tests.  
**Gap:** Live hosts still need `ConnectionStrings:UserConnection` and may need `SeedProfileLookups` applied so option lists are populated. Code path is Complete; ops Incomplete on some environments.

### FR-003 — Data (synchronization) — **Partial** *(product decision pending)*

**SRS acceptance:** Changes on one authenticated device become available on another.  
**Evidence:** `GET /api/sync` — `Controllers/SyncController.cs`, `Sync/SyncService.cs`. Snapshot includes account, profile (via ProfileService), current meal-plan **summary** (id/dates/status), latest progress summary, tracking **counts**, deletion status. Tests: `SyncRulesTests.cs`. Device sync also occurs by re-fetching authenticated feature APIs after login.  
**Gap:** Snapshot is intentionally thin (no full plan days/slots/logs payload). SRS does **not** define conflict resolution or offline write-back. Expanding sync requires a product decision (server-truth refresh vs fuller snapshot). **Do not invent conflict policies.**

### FR-004 — Deletion — **Partial** *(approved permanent-processing hold)*

**SRS acceptance:** Request deletion; usable 30 days; cancellable until processing; then process per retention rules.  
**Evidence:** `Controllers/AccountDeletionController.cs`, `Deletion/DeletionPolicy.cs` (`WaitingDays = 30`), request/cancel APIs, UI. Permanent processing gated by `Deletion:PermanentProcessingEnabled` + host identity; default **off**. Docs: `fr004-isolated-deletion-environment.md`. Tests: `Deletion*Tests.cs`.  
**Approved:** Permanent processing stays disabled outside isolated approved hosts.

### FR-005 — Assessment — **Complete**

**Evidence:** `Controllers/NutritionAssessmentController.cs`, nutrition calculator (BMI/BMR/TDEE/macros/water), persistence. Docs: `nutrition-assessment-fr005.md`. Tests: `NutritionAssessmentServiceTests.cs`, `NutritionCalculatorTests.cs`, `src/lib/nutritionAssessmentUi.test.js`.

### FR-006 — AI Assessment — **Partial** *(approved simulated provider)*

**SRS acceptance:** Upload required images; receive supported body-composition estimates.  
**Evidence:** `Controllers/BodyAssessmentController.cs`, `Assessments/BodyAssessmentService.cs`, `SimulatedBodyAssessmentAiProvider` registered in `Program.cs`. UI: `src/app/assessment/index.js`. Tests: `BodyAssessmentTests.cs`, security tests.  
**Approved:** Simulated provider only — no real composition/appearance judgments.

### FR-007 — Body Private Assessment — **Complete**

**Evidence:** Photo retention save/delete decision API/UI. Docs: `body-photo-retention-fr007.md`. Tests: `BodyPhotoRetentionTests.cs`, `src/lib/bodyPhotoRetentionUi.test.js`. Shared DB migration may still need host approval.

### FR-008 — Comparison — **Complete**

**Evidence:** Comparison of two completed assessments. UI: `src/app/comparison/index.js`. Tests: `BodyAssessmentComparisonTests.cs`, `src/lib/comparisonUi.test.js`.

### FR-009 — Review — **Complete**

**Evidence:** Review assessment, edit profile, recalculate; plan blockers including dietitian review. Docs: `nutrition-assessment-review-fr009.md`. UI: `src/app/planning-review/index.js`. Tests: `NutritionAssessmentReviewTests.cs`.

### FR-010 — Personal Plan — **Partial** *(budget blocked)*

**SRS acceptance:** Personalized plan consistent with nutritional requirements and restrictions.  
**System text also lists budget.**  
**Evidence:** `POST /api/account/meal-plans`, `Planning/MealPlanGenerator.cs`, `Planning/MealPlanService.cs`, catalog seed, allergy/preference/dislike filters. Docs: `meal-plan-fr010.md`. Tests: `MealPlanGeneratorTests.cs`, `MealPlanServiceTests.cs`, `src/lib/mealPlanUi.test.js`.  
**Gap / Blocker:** `DailyBudget` / `FoodPrices` **not** applied in generator ranking. `FoodPrices` is empty; no seed. **Do not fabricate prices.** Budget-aware home planning remains Blocked until real price data and rules exist.

### FR-011 — Plan Period — **Complete**

**Evidence:** Supported periods 3 / 7 / 14 (project assumption; SRS does not enumerate). Settings endpoint exposes periods. Tests cover period coverage.

### FR-012 — Daily Schedule — **Complete**

**SRS acceptance:** Each day shows meals, snacks, drinks, water targets, and nutritional information.  
**Evidence:** Plan days with breakfast/lunch/dinner/snacks (by preferred meals/day), drink slot, `WaterTargetMl` on assessment and `PlanDays`, calories/macros per option. Frontend: `src/app/plan.js` (water pill + meal options). Tests assert water target and slot structure (`MealPlanServiceTests`, `mealPlanUi.test.js`).  
**Correction:** FR-012 is **Daily Schedule**, not Scheduled Water Intakes. Creating `ScheduledWaterIntake` rows is **FR-045**, not required by FR-012 wording.

### FR-013 — Meal Options (default three / BR-007) — **Complete**

**SRS acceptance:** Each applicable meal displays three suggested options; user can select one.  
**Evidence:** `MealPlanRules.OptionsPerSlot = 3`, generator `.Take(OptionsPerSlot)`, settings `OptionsPerMeal`, UI three options + select/confirm. Tests: `MealPlanGeneratorTests`, plan UI tests.

### FR-013 / BR-008 — Custom option counts — **Blocked**

**BR-008:** User may request more/fewer options; system states three is standard.  
**Gap:** No API/UI to request a different count. Supported alternate counts are **unspecified**. Do not hardcode an arbitrary number. Product decision required (allowed counts, or “three only forever”).

### FR-014 — Meal Selection — **Merged** (verified on `master`)

**SRS acceptance:** Selected meal appears in schedule; nutrition recorded.  
**Evidence (PR #3 / `166e2b2`):** `PUT .../slots/{slotId}/selection` persists `SelectedMealID` and upserts `FoodLogs` (`Source=Plan`, macros, quantity from ingredients). Unique index `UX_FoodLogs_PlanMealSlot`. Migration `20261202191500_AddPlanFoodLogMealSlotUniqueIndex` + `Scripts/ApplyPlanFoodLogMealSlotUnique.sql` (manual apply; TargetMigration unchanged). Past-day guard. Tests: `MealPlanServiceTests` (confirm, uniqueness, concurrency, TZ). Docs: `meal-plan-fr010.md`.  
**Optional follow-ups (not required for AC):** photo-analysis-aware cleanup; avoid unreliable in-transaction retry after PostgreSQL `23505` (aborted txn). Ship only if approved as a small separate change.

### FR-015 — Meal Swapping — **Complete**

**SRS acceptance:** Replacement can be selected; schedule updates without allergen or conflicting restriction.  
**Evidence:** `POST .../slots/{slotId}/new-options` regenerates options via `IsAllowed` (allergies, preferences, dislikes); clears prior selection. Docs: `meal-plan-fr010.md`. Tests: `MealPlanServiceTests`, `PlanRestrictionsFr038To040Tests`.  
**Note:** System text also mentions budget; budget filtering is deferred with FR-010/`FoodPrices` and is **not** required by FR-015 acceptance criteria.

### FR-016 — Free Modification — **Complete** (app) / durable trigger **Pending Approval**

**SRS acceptance:** First same-day modification free; further same-day mods require paid plan.  
**Evidence:** Service counts today’s `MealChanges`, PlanAccess `DailyMealSwap`, HTTP 402, in-process lock. Frontend confirms free-swap dialog.  
**Pending Approval:** DB trigger `meal_changes_enforce_swap` / `Scripts/ApplyMealSwapQuotaTrigger.sql` for multi-instance durability. Do **not** apply to shared Supabase without approval. Until applied, service check + process lock only.

### FR-017 — Subscription (paid modification gate) — **Complete**

**SRS acceptance:** User requesting eligible paid modification is shown the subscription requirement before proceeding.  
**Evidence:** HTTP 402 from API; frontend explains Premium before send; Profile plan card. Docs: `plan-access-fr018-fr022.md`, `fr017-isolated-environment.md`. Tests: meal-plan swap gates, `Fr017IsolatedProjectTests.cs`, `subscriptionUi.test.js`.  
**In-app purchase:** SRS FR-017 does **not** define App Store / Play Billing. Premium is admin `Subscriptions` row (or Development allowlist). Purchase flow is **Blocked / unspecified** as an operational/product item, not a failed FR-017 acceptance criterion.

### FR-018 — Nutrition Assessment Access — **Complete**

`PlanEntitlements.NutritionAssessment` Included for Free and Premium. Docs: `plan-access-fr018-fr022.md`.

### FR-019 — Basic Meal Plan Access — **Complete**

`BasicMealPlan` Included for Free and Premium.

### FR-020 — Daily Meal Swap — **Complete**

Free: Limited(1) per calendar day (profile TZ). Premium: Included. Evidence with FR-016.

### FR-021 — Multiple Meal Swaps — **Partial** *(budget blocked)*

**SRS acceptance:** Premium can replace more than one eligible meal on the same day.  
**Evidence:** `MultipleMealSwaps` Included for Premium; unlimited same-day new-options when entitled. **Complete for that acceptance.**  
**Gap:** System text also requires applying budget; swap candidates are not budget-filtered (`FoodPrices` empty). Treat budget-aware swaps as **Blocked** with FR-010 until prices/rules exist. Do not duplicate budget logic in three places once unblocked—share with FR-010/FR-015.

### FR-022 — Multi-Day Plan Editing — **Complete**

Premium: edit upcoming plan days; Free: today only. Past days refused. Evidence in `MealPlanService.ReplaceOptionsAsync` + UI.

### FR-023 — AI Nutrition Assistant Access — **Complete**

**Approved:** Free **5**/calendar month; Premium unlimited.  
**Evidence:** `Controllers/AiAssistantController.cs`, PlanAccess, usage from persisted User `AiMessages`, HTTP 402, provider failures → 503 without persist. Docs: `assistant-fr023.md`. Tests: `AiAssistantServiceTests.cs`, `NutritionAssistantUpstreamErrorTests.cs`, `assistantUi.test.js`. Prod Free `UsageLimit=5` verified by team. Live answers need provider credits (ops).

### FR-024 — Food Photo Analysis Access — **Complete**

**Approved:** Free **3**/calendar month; Premium unlimited.  
**Evidence:** `Controllers/FoodPhotoAnalysisController.cs`, counts `PendingConfirmation`|`Confirmed`, no consume on failed unpersisted requests. Docs: `food-photo-fr024.md`. Tests: `FoodPhotoAnalysisServiceTests.cs`, provider message tests, UI tests. Prod Free `UsageLimit=3` verified. Live analyses need provider credits (ops).

### FR-025 — Adaptive Meal Plans — **Complete**

Docs: `adaptive-meal-plan-fr025.md`. Tests: `AdaptiveMealPlanServiceTests.cs`, `adaptivePlanUi.test.js`.

### FR-026 — Smart Grocery Lists — **Complete**

Docs: `grocery-list-fr026.md`. Tests: `GroceryListServiceTests.cs`, `groceryUi.test.js`.

### FR-027 — Restaurant Recommendations — **Complete**

Docs: `restaurant-recommendations-fr027.md`. Limited vs Advanced by plan. No numeric monthly Free cap (approved).

### FR-028 — Budget-Based Restaurant Meal Recommendations — **Complete**

Uses **actual menu prices**, exact ISO currency match, never invents FX/prices. Docs: `budget-optimization-fr028.md`. Tests: `BudgetOptimizationServiceTests.cs`, `budgetUi.test.js`. Distinct from home-plan `FoodPrices` (FR-010).

### FR-029 — Progress Analytics — **Complete**

Docs: `progress-analytics-fr029.md`. Tests: `ProgressAnalyticsServiceTests.cs`, `progressUi.test.js`.

### FR-030 — Weekly Nutrition Report — **Complete**

Premium-only. Docs: `weekly-nutrition-report-fr030.md`. Tests: `WeeklyNutritionReportServiceTests.cs`, `weeklyReportUi.test.js`.

### FR-031 — Favorite Meals — **Complete**

Docs: `favorite-meals-fr031.md`. Soft preference in planning. Tests: `FavoriteMealServiceTests.cs`, `favoritesUi.test.js`.

### FR-032 — Home Cooking — **Complete**

Docs: `home-cooking-fr032.md`. Tests: `HomeCookingServiceTests.cs`, `homeCookingUi.test.js`.

### FR-033 — Grocery (quantities for home-cooking plan) — **Complete**

Satisfied via grocery stack (FR-026). Ingredients/quantities for selected home-cooking plan.

### FR-034 — Restaurant Mode — **Complete**

Docs: `restaurant-mode-fr034.md`. Device dish picks; Confirm local for restaurant mode (no MealID Plan FoodLog). Tests: `RestaurantModeTests.cs`, `restaurantPicks.test.js`.

### FR-035 — Recommendations (per-meal dishes) — **Complete**

Three suitable dishes; allergens excluded. Docs: `restaurant-recommendations-fr035.md`. Tests: `RestaurantRecommendationsFr035Tests.cs`.

### FR-036 — Analysis (menu) — **Complete**

Docs: `restaurant-menu-analysis-fr036.md`. Tests: `RestaurantMenuAnalysisFr036Tests.cs`.

### FR-037 — Budget Planning — **Out of Scope**

Removed from current project scope; ingredient-level costing needs external price data. Redesigned coverage is FR-028 (restaurant menus). Recorded in SRS extract note.

### FR-038 — Allergies — **Complete**

Hard exclude allergens in plan generation, new options, recipes, restaurant recommendations. Docs: `restrictions-fr038-fr040.md`. Tests: `PlanRestrictionsFr038To040Tests.cs`, restaurant tests.

### FR-039 — Preferences and Filtering — **Complete**

**SRS acceptance:** Recommendations comply with dietary preferences and do not intentionally include disliked foods.  
**Evidence:** `MealPlanGenerator.IsAllowed` + dislike resolver; profile change re-filters upcoming home options; restaurant surfaces filter Veg/Vegan/Pescatarian dietary types and exclude dislikes; assistant prompt includes prefs/dislikes. Docs: `restrictions-fr038-fr040.md`. Tests: `PlanRestrictionsFr038To040Tests.cs`, `FoodDislikeResolverTests.cs`.  
**Known limitation (not an AC failure):** restaurant menu dietary tags beyond Veg/Vegan/Pescatarian are not a separate catalog dimension. Do not invent tags.

### FR-040 — Medical Consideration — **Complete**

Dietitian consultation / `AutomaticPlanningAllowed` gate on plan generation and new-options. Docs: `restrictions-fr038-fr040.md`. Tests: restriction + meal-plan tests.

### FR-041 — Photo Analysis — **Complete**

Upload → identify foods → estimate nutrition → display. Status stored as `PendingConfirmation`. Evidence under FR-024 + food-photo UI.

### FR-042 — Confirmation (food photo → log) — **Partial / Missing follow-on**

**SRS acceptance:** Analyzed food not added to daily record until user confirms.  
**Evidence today:** Analyses persist as `PendingConfirmation` without `FoodLogID` (schema enforces Confirmed ⇔ FoodLog). No confirm API/UI yet (`food-photo-fr024.md`).  
**Status:** Schema + non-logging-until-confirm hold is Correct; user-facing confirm-to-log is **Missing**.

### FR-043 — Food Correction — **Missing**

No edit-portion-before-confirm API/UI for food photo analyses. Blocked only by sequencing after FR-042 design; no unspecified numeric rules.

### FR-044 — Tracking (mark meals completed) — **Partial**

**SRS acceptance:** Completed meal marked completed and contributes to nutrition tracking.  
**Evidence:** FR-014 Confirm writes Plan `FoodLog` (nutrition contribution). `MealSlots.Status` supports `Planned`/`Completed`/`Skipped` in schema. Weekly report / progress **read** completion statuses when present.  
**Gap:** No dedicated complete/skip meal-slot API/UI to set `MealSlot.Status = Completed`. Mark Partial until completion controls exist.

### FR-045 — Water Tracking — **Missing** / **Blocked** (product decisions)

**SRS acceptance:** Water completion recorded; daily water progress updated.  
**Evidence:** `ScheduledWaterIntake` + `WaterLog` entities and EF mapping exist. Plan generation does **not** create scheduled water occasions. No complete/uncomplete water API. No water logging API. No frontend completion controls.  
**Unspecified (do not invent):** occasions per day; ml per occasion; whether completion creates a `WaterLog`; equal vs personalized distribution.  
**Action:** Product-decision report required before implementation.

### FR-046 — Target (water) — **Complete**

**SRS acceptance:** Personalized water target displayed and included in daily schedule.  
**Evidence:** Calculator sets `NutritionAssessments.WaterTargetMl`; generator snapshots onto `PlanDays.WaterTargetMl`; plan UI shows water target. Tests assert target on plan days. Do **not** duplicate the calculator. Occasions remain FR-045.

### FR-047 — Reminders (water) — **Missing** / **Blocked** (product decisions)

**SRS acceptance:** Sends water reminders per user’s configured schedule; manage notification preferences.  
**Evidence:** `Notifications` / `NotificationPreferences` entities; `NotificationType` includes `Water`. No reminder worker, scheduling, preference API, or Expo push preference UI found.  
**Unspecified:** reminder times/frequencies. Do not invent. Document decisions needed; implement only clearly specified behavior after approval.

---

## Operational & technical tasks

| Task | Status | Notes |
|---|---|---|
| PR #2 (`feature/fyp-finalization-fr001-fr040`) | Open — **do not merge** | Provider quota UX + FR-001–040 status docs. Rebase/conflict-check vs `166e2b2`. Decide keep/rebase/close after review. |
| AI provider credits | External | HTTP 429 / `insufficient_quota` / `credit_balance_exhausted`. Restore billing externally. Keep safe 503 mapping; do not permanent-mock. |
| Food Photo provider | External | Same credit/host dependency; failed unpersisted calls must not consume Free quota (verified in tests). |
| Supabase RLS script | Pending Approval | `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` — not executed from this doc pass. |
| UserConnection | Ops | Required for account APIs; 503 until configured. |
| SeedProfileLookups | Pending Approval | Option lists empty until applied on host. |
| Meal swap durable trigger | Pending Approval | FR-016 — `ApplyMealSwapQuotaTrigger.sql`. |
| FR-014 unique index (other hosts) | Pending Approval if needed | Production team host already verified; use companion SQL elsewhere. |
| Free AI/Photo UsageLimit seed | Pending Approval if needed | Team production verified 5/3. |
| TargetMigration | Locked | Remains `20261114105432_AddMealCatalogSeed`. |
| FR-014 optional hardenings | Optional | Separate small follow-up only if approved. |
| In-app Premium purchase | Blocked / unspecified | Admin or Development allowlist only. |
| Guest experience | Complete (product) | Preserve limited guest scope (approved). |

---

## Product decisions still required

1. **FR-045:** Water occasions per day; ml per occasion; does complete create a `WaterLog`?; volume distribution rule.  
2. **FR-047:** Reminder times/frequencies; preference defaults; push vs in-app only.  
3. **BR-008:** Allowed option counts (e.g. 2/3/4) or lock to three forever.  
4. **FR-003:** Is thin `GET /api/sync` + per-feature refetch enough, or must sync return full plan/tracking payloads? Conflict policy if any.  
5. **FR-010/021 budget:** Leave blocked until real `FoodPrices`, or soft-rank only when prices exist (no invented prices).  
6. **FR-016:** Approve applying durable swap trigger to shared Supabase?  
7. **FR-014 follow-ups:** Ship 23505/photo hardenings now or defer?  
8. **PR #2:** Rebase and keep, or supersede with newer docs (this file)?

---

## Consistency review (this pass)

| Check | Result |
|---|---|
| FR-012 vs water occasions | Corrected: FR-012 Complete; occasions → FR-045. |
| FR-013 vs BR-008 | Split: default three Complete; BR-008 Blocked. |
| FR-014 | Merged/verified; not reopened. |
| FR-015 vs budget | AC Complete; budget deferred with FR-010. |
| FR-039 | Marked Complete against preference/dislike AC; no invented restaurant tags. |
| FR-046 | Complete without duplicating FR-045. |
| FR-004/006/023/024 | Approved decisions preserved. |
| FR-037 | Out of Scope preserved. |
| TargetMigration | Unchanged; documented as locked. |
| Code/migrations | **Not modified** in this documentation workstream. |

---

## Test baseline at reconciliation

Recorded from post–PR #3 verification on `master` @ `166e2b2` (not re-run in this docs-only pass):

- Backend: **601** passed.  
- Frontend: **239** passed.  
- Backend build: successful.

This documentation pass does not change those results.

---

*End of canonical FR-001–FR-047 status.*
