# FR-001 – FR-082 implementation status (canonical)

**Baseline:** `master` after SRS numbering alignment + independent FR-001–040 verification.  
**SRS source of truth:** Desktop detailed FR tables (FR-001–FR-082). See [`Docs/requirements/srs-numbering-baseline.md`](../requirements/srs-numbering-baseline.md).  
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

### Status totals (82 FRs)

| Status | Count | FRs |
|---|---:|---|
| **CV** | 43 | FR-005, FR-007–FR-009, FR-011, FR-013–FR-020, FR-022, FR-025–FR-050, FR-063, FR-067, FR-068 |
| **IT** | 5 | FR-001, FR-003, FR-012, FR-023, FR-024 |
| **P** | 14 | FR-002, FR-004, FR-006, FR-010, FR-021, FR-051–FR-055, FR-058, FR-059, FR-081, FR-082 |
| **M** | 20 | FR-056, FR-057, FR-060–FR-062, FR-064–FR-066, FR-069–FR-080 |
| **Total** | **82** | |

*2026-12-13:* FR-068 moved **M → CV** (30-minute deposit hold, expiry for all users, background sweeper and database protections; companion script `Scripts/ApplyAppointmentHoldTimestamp.sql` applied to the isolated project only, rollback-only PostgreSQL check passed, manual phone verification by the project team 2026-12-13; [`deposit-fr068.md`](deposit-fr068.md)). Deposits remain test settlements; real charging is FR-069. Previous totals: CV 42 · IT 5 · P 14 · M 21.

*2026-12-13:* FR-067 moved **M → CV** (implementation 2026-12-12, automated tests and manual Android verification 2026-12-13; [`dietitian-pricing-fr067.md`](dietitian-pricing-fr067.md)). FR-063 moved **M → CV** the same day, confirmed complete by the project team after the duplicate-protection and deposit-screen correction ([`appointment-booking-idempotency-fr063.md`](appointment-booking-idempotency-fr063.md)). Previous totals: CV 40 · IT 5 · P 14 · M 23. FR-060–FR-062 and FR-064–FR-066 have code from the 2026-12-09 to 2026-12-12 work but were **not re-audited** in this pass, so they stay counted under M.

*2026-12-10:* FR-050 moved **IT → CV** after the device chart pass. Previous totals: CV 39 · IT 6 · P 14 · M 23 (the summary below previously also listed FR-047/FR-048 as Missing, contradicting their CV rows; corrected to match the per-requirement table).

### Complete and verified (independently verified in FR-001–040; FR-041–FR-050, FR-063, FR-067 and FR-068 complete)

FR-005, FR-007, FR-008, FR-009, FR-011, FR-013 (default three / BR-007), FR-014, FR-015, FR-016 (app), FR-017–FR-020, FR-022, FR-025–FR-050, FR-063, FR-067, FR-068.

### Implemented but insufficiently tested (FR-001–040)

FR-001, FR-003, FR-012, FR-023, FR-024.

### Partial

FR-002, FR-004, FR-006, FR-010, FR-021, FR-051–FR-055, FR-058, FR-059, FR-081, FR-082.

### Missing

FR-056, FR-057, FR-060–FR-062, FR-064–FR-066 (code exists, not re-audited), FR-069–FR-080.

### Blocked / Pending Approval

- BR-008 custom option counts (undefined).  
- FR-010 / FR-021 home-plan budget ranking until real `FoodPrices`/rules.  
- FR-016 durable swap trigger; FR-023/024 UsageLimit SQL on hosts; UserConnection / SeedProfileLookups.  
- In-app Premium purchase unspecified.

### Out of Scope (not a live FR id)

Ingredient-level Budget Planning (historical old FR-037). **Current FR-037 is Allergies.**

---

## Per-requirement status (FR-001 – FR-036)

See [`fr-verification-fr001-fr040.md`](fr-verification-fr001-fr040.md) for AC text, files, and tests.

### FR-001 — Register & Sign In — **IT**
`AuthController`, Supabase Auth, sign-in/up UI. *2026-12-10:* automated gaps closed — `AuthJourneyFr001Tests` (6, HTTP + real JwtBearer: register → sign in → own `/api/sync` → sign out → refresh refused → sign in again; per-user isolation; wrong password/duplicate/validation; email confirmation; missing/forged/expired tokens) and `authSession.test.js` (runs real `session.js`: sign-out clears storage before remote revoke, offline sign-out, revoked refresh → sign in, account switch). Remaining: device pass (register, sign out, sign back in). Note: a Supabase access token stays valid until it expires (stateless JWT); sign-out revokes the refresh session and the app deletes the token.

### FR-002 — Profile — **P**
Profile APIs/UI + plan restriction re-apply. Gap: UserConnection/SeedProfileLookups; weak Profile API integration tests.

### FR-003 — Data — **IT**
`GET /api/sync` + force refresh (`56d591d`). Gap: no automated two-device proof.

### FR-004 — Deletion — **P** *(approved hold)*
Request/cancel + 30-day wait; permanent processing off by default.

### FR-005 — Assessment — **CV**
Calculator + assessment service/controller tests.

### FR-006 — AI Assessment — **P** / **B** *(simulated approved)*
Upload/analyze works; **no** body-composition estimates (`SimulatedBodyAssessmentAiProvider`).

### FR-007 — Body Private Assessment — **CV**
`BodyPhotoRetentionTests` + retention API.

### FR-008 — Comparison — **CV**
`BodyAssessmentComparisonTests` (text summaries).

### FR-009 — Review — **CV**
Readiness/recalc + dietitian blocker tests.

### FR-010 — Personal Plan — **P** / **B**
Targets + restrictions in generator; **no** budget/`FoodPrices` ranking.

### FR-011 — Plan Period — **CV**
Periods 3/7/14 + coverage tests.

### FR-012 — Daily Schedule — **IT**
Slots/drink/water target present. Gap: full-day UI AC tests. Occasions = **FR-044**.

### FR-013 — Meal Options — **CV** (default three)
BR-008 custom counts **Blocked**.

### FR-014 — Meal Selection — **CV**
Selection + Plan `FoodLog`; uniqueness/concurrency tests.

### FR-015 — Meal Swapping — **CV**
Restriction-safe new-options. SL budget deferred.

### FR-016 — Free Modification — **CV** (app) / trigger **Pending Approval**

### FR-017 — Subscription — **CV**
HTTP 402 + UI prompt. No in-app purchase.

### FR-018 — Nutrition Assessment Access — **CV**
### FR-019 — Basic Meal Plan Access — **CV**
### FR-020 — Daily Meal Swap — **CV**
### FR-021 — Multiple Meal Swaps — **P**
Multi-swap AC verified; budget filter missing.
### FR-022 — Multi-Day Plan Editing — **CV**
### FR-023 — AI Nutrition Assistant Access — **IT**
Free 5/month when `UsageLimit` seeded; host NULL-limit risk until SQL applied.
### FR-024 — Food Photo Analysis Access — **IT**
Free 3/month when seeded; same host risk; vision provider required.
### FR-025 — Adaptive Meal Plans — **CV**
### FR-026 — Smart Grocery Lists — **CV**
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
Confirm API + UI writes AI `FoodLog`/`FoodLogItems`, sets `Confirmed`/`FoodLogID`/`ConfirmedAt`, links items. Idempotent; ownership enforced. Hardening: PostgreSQL `FOR UPDATE` + `UX_FoodPhotoAnalyses_FoodLog`; missing/invalid AI grams refused (no `1 g` invent). Docs: `food-photo-confirm-fr041.md`. Tests: confirm suite + `FoodPhotoConfirmConcurrencyPostgresTests` + `foodPhotoUi.test.js`. Companion SQL / migration `20261203210000_AddFoodPhotoAnalysisFoodLogUniqueIndex`; `TargetMigration` unchanged.

### FR-042 — Food Correction — **CV**
Pending analysis item edit (name + grams) via `PUT …/items`; nutrition via catalog per-100g or proportional AI-portion scale; confirm uses corrected rows. Docs: `food-photo-correct-fr042.md`. No schema migration; `TargetMigration` unchanged.
### FR-043 — Tracking — **CV**
`PUT …/slots/{id}/status` sets `MealSlots.Status` Completed/Planned/Skipped; Plan FoodLog reused (no duplicate); consumed analytics count Plan logs only when Completed. Plan UI Mark as completed / Undo. Docs: `meal-tracking-fr043.md`. No migration; `TargetMigration` unchanged.
### FR-044 — Water Tracking — **CV**
Scheduled glasses seeded on plan generate + lazy backfill; `PUT …/days/{dayId}/water/{id}/status` completes/undos with linked `WaterLog`; plan UI Water today. Docs: `water-tracking-fr044.md`. No migration; `TargetMigration` unchanged.
### FR-045 — Target — **CV**
Weight × 35 ml/kg + documented activity extras; persisted on assessment + today/future `PlanDay.WaterTargetMl`; schedule reconcile with FR-044. Docs: `water-target-fr045.md`. No migration; `TargetMigration` unchanged.
### FR-046 — Reminders — **CV**
Local water reminders via `expo-notifications`; prefs on `NotificationPreferences` + schedule payload; Profile → Water reminders. Docs: `water-reminders-fr046.md`. No migration; `TargetMigration` unchanged. Device OS banner not covered by unit tests alone.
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

Not re-audited at the same depth as FR-001–040 in this pass. Prior inventory retained.

| ID | Title | Status | Notes |
|---|---|---|---|
| FR-047 | Activity Tracking | CV | iPhone Expo Go manual pass 2026-12-04; Android + FitnessService untested (`activity-tracking-fr047.md`) |
| FR-048 | Workout Tracking | CV | iPhone Expo Go manual pass 2026-12-04 incl. native date picker; invalid type UI N/A (`workout-tracking-fr048.md`) |
| FR-049 | Progress Tracking | CV | iPhone Expo Go manual pass 2026-12-04; automated separate (`progress-tracking-fr049.md`) |
| FR-050 | Visualization | CV | Device chart pass 2026-12-10; chronological date axis on all daily charts (`visualization-fr050.md`) |
| FR-051 | Future Planning | P | Overlaps FR-025 |
| FR-052 | Period Completion | P | Adaptive stack |
| FR-053 | Next-Plan | P | |
| FR-054 | Access Rule | P | `mainAppLocked` |
| FR-055 | Next Plan Generation | P | |
| FR-056 | Review/Modifying | M | |
| FR-057 | Free Day | M | |
| FR-058 | AI Assistant | P | Overlaps FR-023 |
| FR-059 | AI Assistant Scope Restriction | P | `NutritionAssistantScope` |
| FR-060–FR-062 | Dietitian search, clients, availability | M | Not re-audited in this pass; code and feature docs exist (`dietitian-directory-fr060.md`, `fr061-assigned-client-public-names.md`) |
| FR-063 | Appointment Booking | CV | Select dietitian, type and available time; 50% deposit (test settlement, no payment provider) confirms the booking. Booking service tests incl. duplicate-request and concurrency tests; duplicate-protection and pay-screen correction 2026-12-12; manual Android booking 2026-12-13; confirmed complete by the project team 2026-12-13 (`appointment-booking-idempotency-fr063.md`) |
| FR-064–FR-066 | Appointment types, cancellation/rescheduling, notifications | M | Not re-audited in this pass; code and feature docs exist (`appointment-cancellation-fr065.md`, `appointment-notifications-fr066.md`) |
| FR-067 | Dietitian Pricing | CV | Own-price GET/PUT `api/account/consultation-price`, USD/LBP rules (BR-042–BR-049), dietitian screen; 35 backend + 11 frontend tests; manual Android pass 2026-12-13; isolated test price restored to 55 USD; no migration (`dietitian-pricing-fr067.md`) |
| FR-068 | Deposit | CV | 50% deposit required before confirmation; unpaid reservations held 30 minutes (or until the start, if sooner), then released for all users by a background sweeper; late deposits refused in the API and by the database trigger (`clock_timestamp()`); deposit is a labelled test settlement in the isolated environment only (BR-050–BR-054). 18 new backend + 4 frontend tests; companion script applied to the isolated project; rollback-only PostgreSQL check 5/5; manual phone verification 2026-12-13 (`deposit-fr068.md`) |
| FR-069–FR-080 | Payment methods / payments / clinic / admin / progress photos | M | No payment provider; FR-069 Phase A (simulated provider) planned |
| FR-081 | Goal Progress | P | |
| FR-082 | Goal Modification | P | |

---

## Operational & technical tasks

| Task | Status | Notes |
|---|---|---|
| PR #2 tip `debcf52` | Open — do not merge blindly | Cherry-pick provider quota message/tests; discard obsolete status numbering |
| AI / Food Photo provider credits | External | |
| UserConnection / SeedProfileLookups / RLS | Ops / Pending Approval | |
| Meal swap durable trigger | Pending Approval | FR-016 |
| Free AI/Photo UsageLimit SQL | Pending Approval if needed | FR-023/024 |
| TargetMigration | Locked | `20261114105432_AddMealCatalogSeed` |
| In-app Premium purchase | Blocked / unspecified | |

---

## Product decisions still required

3. BR-008 option counts.  
4. FR-010/021 home budget ranking vs FR-028-only.  
5. FR-006: keep simulated forever or require real composition AI.  
6. Desktop SRS summary/traceability fix + replace outdated repo `.docx`.

---

## Consistency review

| Check | Result |
|---|---|
| FR-001–040 | Independently verified; several demoted from Complete → IT/P |
| FR-037 | Allergies (**CV**) |
| FR-040 | Photo Analysis (**CV** analyze-only) |
| FR-041 | Confirmation (**CV**) — confirm + concurrency/quantity hardening complete |
| FR-023/024 | **IT** until host UsageLimit proven |
| FR-067 | Dietitian Pricing (**CV**) — no migration; existing appointment snapshots preserved; only the isolated Supabase project used |
| FR-068 | Deposit (**CV**) — migration `20261213120000_AddAppointmentCreatedAt` + companion SQL applied to the isolated project only (shared project **Pending Approval**); existing appointment and payment records verified unchanged; TargetMigration unchanged |
| Coverage | All 82 FRs listed |
| TargetMigration / app behavior | Unchanged in docs/verification passes |

---

*End of canonical FR-001–FR-082 status.*
