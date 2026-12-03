# FR-001 – FR-082 implementation status (canonical)

**Baseline:** master (docs alignment with updated SRS numbering).  
**SRS source of truth:** Desktop detailed FR tables (FR-001–FR-082). See [Docs/requirements/srs-numbering-baseline.md](../requirements/srs-numbering-baseline.md).  
**Repo SRS .docx:** outdated copy; do not use its FR-037+ summary numbering.  
**Related feature docs:** files under Docs/implementation/ (linked per FR below).

**Status meanings**

| Status | Meaning |
|---|---|
| **Complete** | SRS acceptance criteria verified in code + tests (ops may still be pending on hosts). |
| **Partial** | Meaningful implementation exists; one or more acceptance or system-level criteria remain unmet. |
| **Missing** | Required behavior is largely absent (schema alone does not count). |
| **Blocked** | Cannot finish correctly without a product decision, data, or external action. |
| **Out of Scope** | Explicitly removed or excluded by project decision (not a live FR id). |
| **Pending Approval** | Code/scripts ready; shared/production apply needs explicit human approval. |

**Pinned migration (do not change):** DatabaseMigrationRunner.TargetMigration = 20261114105432_AddMealCatalogSeed. Later migrations/scripts exist for quotas, retention, and FoodLog uniqueness but are **not** auto-applied by migrate-database.

**Numbering note:** Under the previous SRS, Allergies started at FR-038 and Photo Analysis was FR-041. Under the approved detailed tables, Allergies is **FR-037**, Photo Analysis is **FR-040**, Confirmation is **FR-041**. Ingredient-level Budget Planning was removed from the detailed sequence (historical old FR-037); restaurant budgets remain **FR-028**.

**Approved product decisions (preserve)**

| Topic | Decision |
|---|---|
| FR-004 | 30-day deletion waiting period (DeletionPolicy.WaitingDays = 30). Permanent deletion processing remains **disabled** outside an approved isolated host. |
| FR-006 | Simulated body-assessment AI provider is intentional. |
| Guest | Landing / sign-in / sign-up, Continue as Guest, intro video, limited read-only guest experience. |
| FR-023 | Free: **5** AI Assistant questions per calendar month (profile TZ, UTC fallback). Premium unlimited. |
| FR-024 | Free: **3** qualifying Food Photo Analyses per calendar month (PendingConfirmation \| Confirmed). Premium unlimited. Failed unpersisted requests do not consume quota. HTTP **402** when limited. |
| Quotas | No FeatureUsageEvents counter. No new quota table. Restaurant recommendations have no numeric monthly cap. Daily meal swap uses DailyMealSwapQuotas / service checks. |

---

## Executive summary

### Complete

FR-001, FR-003, FR-005, FR-007, FR-008, FR-009, FR-011, FR-012, FR-013 (default three options / BR-007), FR-014, FR-015, FR-016 (app free-swap rules), FR-017, FR-018, FR-019, FR-020, FR-022, FR-023, FR-024, FR-025, FR-026, FR-027, FR-028, FR-029, FR-030, FR-031, FR-032, FR-033, FR-034, FR-035, FR-036, FR-037, FR-038, FR-039, FR-040, FR-045.

### Partial

FR-002, FR-004, FR-006, FR-010, FR-021, FR-043, FR-049, FR-050, FR-051–FR-055, FR-058, FR-059, FR-081, FR-082.

### Missing

FR-041 (Confirmation — next sequential feature), FR-042, FR-044, FR-046, FR-047, FR-048, FR-056, FR-057, FR-060–FR-080.

### Blocked

FR-013 / **BR-008** custom option counts (undefined).  
FR-010 / FR-021 **budget ranking** until real FoodPrices data and rules exist.  
FR-044 / FR-046 product decisions (water occasions, reminder schedule).  
In-app Premium **purchase** (SRS does not define store checkout; admin/dev Premium only).

### Out of Scope (not a live FR id)

Ingredient-level Budget Planning (historical old FR-037); superseded by FR-028 restaurant menu prices. **Current FR-037 is Allergies.**

### Pending Approval

| Item | Notes |
|---|---|
| FR-016 production swap trigger | Scripts/ApplyMealSwapQuotaTrigger.sql. Do **not** execute without approval. |
| FR-014 uniqueness on hosts that still need it | Scripts/ApplyPlanFoodLogMealSlotUnique.sql. |
| FR-023/024 Free limits seed | Scripts/ApplyFreeMonthlyUsageLimits.sql. |
| SeedProfileLookups / RLS / UserConnection | Operational. |
| PR #2 | Provider quota UX on eature/fyp-finalization-fr001-fr040 tip debcf52 — **do not merge in this docs pass**; cherry-pick provider-error changes later (discard obsolete status numbering). |
| AI / Food Photo provider credits | External billing. |

---

## Per-requirement status (FR-001 – FR-036)

IDs unchanged. Evidence preserved from prior status reconciliation.

### FR-001 — Register & Sign In — **Complete**
Evidence: AuthController, Supabase Auth, sign-in/up UI, JWT ownership tests.

### FR-002 — Profile — **Partial**
Evidence: Profile APIs/UI + restriction re-apply. Gap: SeedProfileLookups / UserConnection on some hosts.

### FR-003 — Data — **Complete**
Evidence: GET /api/sync + nutrition summary; force refresh on Home/Profile; SyncServiceTests; sync-fr003.md; commit 56d591d.

### FR-004 — Deletion — **Partial** *(approved permanent-processing hold)*
Evidence: deletion request/cancel; permanent processing gated off by default.

### FR-005 — Assessment — **Complete**
Evidence: nutrition calculator + assessment APIs/tests.

### FR-006 — AI Assessment — **Partial** *(approved simulated provider)*
Evidence: body assessment flow with SimulatedBodyAssessmentAiProvider.

### FR-007 — Body Private Assessment — **Complete**
Evidence: photo retention save/delete; ody-photo-retention-fr007.md.

### FR-008 — Comparison — **Complete**
Evidence: assessment comparison UI/tests.

### FR-009 — Review — **Complete**
Evidence: planning-review gate including dietitian review blocker.

### FR-010 — Personal Plan — **Partial** *(budget blocked)*
Evidence: meal plan generation with restrictions. Gap: FoodPrices / budget ranking not applied.

### FR-011 — Plan Period — **Complete**
Evidence: periods 3/7/14.

### FR-012 — Daily Schedule — **Complete**
Evidence: plan days/slots, water **target** display. Occasions are **FR-044**, not FR-012.

### FR-013 — Meal Options — **Complete** (default three / BR-007)
BR-008 custom counts remain **Blocked**.

### FR-014 — Meal Selection — **Complete**
Evidence: selection + Plan FoodLog upsert; UX_FoodLogs_PlanMealSlot; PR #3 / 166e2b2.

### FR-015 — Meal Swapping — **Complete**
Evidence: restriction-safe new options. Budget filter deferred with FR-010.

### FR-016 — Free Modification — **Complete** (app) / durable trigger **Pending Approval**

### FR-017 — Subscription — **Complete**
Paid modification gate (HTTP 402). In-app store purchase unspecified.

### FR-018 — Nutrition Assessment Access — **Complete**
### FR-019 — Basic Meal Plan Access — **Complete**
### FR-020 — Daily Meal Swap — **Complete**
### FR-021 — Multiple Meal Swaps — **Partial** *(budget blocked)*
### FR-022 — Multi-Day Plan Editing — **Complete**
### FR-023 — AI Nutrition Assistant Access — **Complete**
Free 5/month. Docs: ssistant-fr023.md (also FR-058/FR-059 behavior).

### FR-024 — Food Photo Analysis Access — **Complete**
Free 3/month. Docs: ood-photo-fr024.md.

### FR-025 — Adaptive Meal Plans — **Complete**
Vehicle for next-plan cycle FR-052–FR-055. Docs: daptive-meal-plan-fr025.md.

### FR-026 — Smart Grocery Lists — **Complete**
### FR-027 — Restaurant Recommendations — **Complete**
### FR-028 — Budget-Based Restaurant Meal Recommendations — **Complete**
Docs: udget-optimization-fr028.md.

### FR-029 — Progress Analytics — **Complete**
### FR-030 — Weekly Nutrition Report — **Complete**
### FR-031 — Favorite Meals — **Complete**
### FR-032 — Home Cooking — **Complete**
### FR-033 — Grocery — **Complete**
### FR-034 — Restaurant Mode — **Complete**
### FR-035 — Recommendations — **Complete**
### FR-036 — Analysis — **Complete**

---

## Per-requirement status (FR-037 – FR-046) — renumbered band

### FR-037 — Allergies — **Complete**
*(was FR-038)* Hard exclude allergens in plan, recipes, restaurants. Docs: 
estrictions-fr038-fr040.md. Tests: PlanRestrictionsFr038To040Tests.cs (historical filename).

### FR-038 — Preferences and Filtering — **Complete**
*(was FR-039)* Prefs/dislikes applied; restaurant Veg/Vegan/Pescatarian filter. Do not invent extra menu tags.

### FR-039 — Medical Consideration — **Complete**
*(was FR-040)* Dietitian consultation / AutomaticPlanningAllowed gate (BR-004).

### FR-040 — Photo Analysis — **Complete**
*(was FR-041)* Upload → identify foods → estimate nutrition → display; status PendingConfirmation. Evidence under FR-024 + food-photo UI. **No FoodLog until FR-041.**

### FR-041 — Confirmation — **Missing**
*(was FR-042)* Analyzed food must not enter daily record until user confirms. Schema ready (Confirmed ⇔ FoodLogID); **no confirm API/UI**. Next sequential feature after this docs baseline.

### FR-042 — Food Correction — **Missing**
*(was FR-043)* Edit portion/food before confirm. Sequence after FR-041.

### FR-043 — Tracking — **Partial**
*(was FR-044)* Plan FoodLog via FR-014 contributes nutrition; MealSlot.Status Completed/Skipped controls / dedicated API-UI missing.

### FR-044 — Water Tracking — **Missing** / **Blocked** (product decisions)
*(was FR-045)* Entities exist; no occasion generation, complete API, or UI. Unspecified: occasions/day, ml, WaterLog on complete.

### FR-045 — Target — **Complete**
*(was FR-046)* WaterTargetMl on assessment and PlanDays; plan UI. Occasions remain FR-044.

### FR-046 — Reminders — **Missing** / **Blocked** (product decisions)
*(was FR-047)* Notification entities exist; no worker, preference API, or push UI. Unspecified schedule.

---

## Per-requirement status (FR-047 – FR-082)

Statuses reflect current master evidence. Adaptive next-plan APIs partially cover FR-052–FR-055; dedicated logging/dietitian/clinic surfaces are largely absent.

| ID | Title | Status | Notes / evidence |
|---|---|---|---|
| FR-047 | Activity Tracking | Missing | ActivityLog entity; no user-facing activity logging API/UI |
| FR-048 | Workout Tracking | Missing | Sources named in DomainRules.ActivitySources; no workout UI |
| FR-049 | Progress Tracking | Partial | Progress analytics read paths; write UIs incomplete |
| FR-050 | Visualization | Partial | Charts depend on logged data |
| FR-051 | Future Planning | Partial | Soft adaptation hints in generator; overlapping with FR-025 |
| FR-052 | Period Completion | Partial | Adaptive service completes periods / opens questionnaire |
| FR-053 | Next-Plan | Partial | Questionnaire models + APIs under adaptive stack |
| FR-054 | Access Rule | Partial | mainAppLocked until next plan generated |
| FR-055 | Next Plan Generation | Partial | POST .../generate next plan |
| FR-056 | Review/Modifying | Missing | Beyond existing selection/swap |
| FR-057 | Free Day | Missing | |
| FR-058 | AI Assistant | Partial | Implemented primarily under FR-023 access; broader assistant AC TBD |
| FR-059 | AI Assistant Scope Restriction | Partial | NutritionAssistantScope local gate |
| FR-060 | Dietitian Search and Profiles | Missing | No dietitian controllers |
| FR-061 | Dietitian Client Management | Missing | |
| FR-062 | Dietitian Availability | Missing | |
| FR-063 | Appointment Booking | Missing | |
| FR-064 | Appointments | Missing | |
| FR-065 | Appointment Cancellation and Rescheduling | Missing | |
| FR-066 | Appointments Notifications | Missing | |
| FR-067 | Dietitian Pricing | Missing | Entity comments only |
| FR-068 | Deposit | Missing | |
| FR-069 | Payment Methods | Missing | |
| FR-070 | Payment History and Receipts | Missing | |
| FR-071 | Clinic Management | Missing | |
| FR-072 | Dietitian Management Within Clinic | Missing | |
| FR-073 | Clinic Appointments and Availability | Missing | |
| FR-074 | Clinic Statistics and Financial Information | Missing | |
| FR-075 | Platform Clinic Fee | Missing | |
| FR-076 | Independent Dietitian Accounts | Missing | |
| FR-077 | System Administration | Missing | |
| FR-078 | Dietitian Verification | Missing | |
| FR-079 | Notifications | Missing | General notifications beyond water reminders |
| FR-080 | Progress Photos | Missing | Distinct from body/food photos |
| FR-081 | Goal Progress | Partial | Goal fields/assessment exist; dedicated progress AC incomplete |
| FR-082 | Goal Modification | Partial | Profile goal editable; GoalChanges row; plan-input refresh AC check |

---

## Operational & technical tasks

| Task | Status | Notes |
|---|---|---|
| PR #2 tip debcf52 | Open — **do not merge blindly** | Keep provider quota client-safe message + tests; **discard** obsolete FR-001–040 status numbering on that branch |
| AI / Food Photo provider credits | External | |
| Supabase RLS / UserConnection / SeedProfileLookups | Pending Approval / Ops | |
| Meal swap durable trigger | Pending Approval | FR-016 |
| TargetMigration | Locked | 20261114105432_AddMealCatalogSeed |
| In-app Premium purchase | Blocked / unspecified | |
| Guest experience | Complete (product) | Preserve limited guest scope |

---

## Product decisions still required

1. **FR-044:** Water occasions per day; ml per occasion; does complete create a WaterLog?; volume distribution.  
2. **FR-046:** Reminder times/frequencies; preference defaults; push vs in-app only.  
3. **BR-008:** Allowed option counts or lock to three.  
4. **FR-010/021 budget:** Leave blocked until real FoodPrices, or soft-rank only when prices exist.  
5. **FR-016:** Approve durable swap trigger on shared Supabase?  
6. Desktop SRS: fix summary/traceability tables; replace outdated repo .docx.

---

## Consistency review (numbering alignment pass)

| Check | Result |
|---|---|
| FR-037 | **Allergies** (Complete). Budget Planning is not a live FR id. |
| FR-040 | **Photo Analysis** (Complete analyze-only). |
| FR-041 | **Confirmation** (Missing) — next feature. |
| FR-012 vs water occasions | FR-012 Complete; occasions → **FR-044**. |
| FR-045 Target | Complete without duplicating FR-044. |
| Coverage | All **82** FRs listed (FR-001–FR-082). |
| TargetMigration | Unchanged. |
| Application behavior | Unchanged in this pass (labels/docs only). |

---

## Test baseline (pre-alignment)

Post–FR-003 on master @ 56d591d: backend and frontend suites were green. Re-run after comment/test-label edits in this pass.

---

*End of canonical FR-001–FR-082 status.*
