# FR-001 – FR-040 implementation status (finalization pass)

Status reflects the repository on branch `feature/fyp-finalization-fr001-fr040` after the FR-023/FR-024 merge (`61a2224` / `ec4b2dd`).  
**Complete** means product rules are enforced in code with tests; live hosts may still need ops (UserConnection, seeds, provider credits).

| ID | Status | Notes |
|---|---|---|
| FR-001 | Partial | Email/password Supabase Auth only (no OAuth). |
| FR-002 | Partial | Profile API/UI done; SeedProfileLookups + UserConnection ops may still be needed on some hosts. |
| FR-003 | Partial | Sync is a user-scoped read snapshot (counts + plan summary), not a full offline engine. |
| FR-004 | Partial | 30-day request/cancel implemented; permanent processing stays disabled by flag (approved). |
| FR-005 | Complete | Nutrition assessment calculator + persistence (needs UserConnection live). |
| FR-006 | Partial | Body assessment pipeline + **simulated** AI provider (approved; no real body composition). |
| FR-007 | Complete | Photo retention decision API/UI (shared DB migration may need approval). |
| FR-008 | Complete | Comparison of two assessments. |
| FR-009 | Complete | Review / outdated / plan blockers. |
| FR-010 | Partial | Meal plan generation; home `DailyBudget` / `FoodPrices` not applied in generator. |
| FR-011 | Complete | 3 / 7 / 14 day plans. |
| FR-012 | Partial | Meals + drink slot + water target; `ScheduledWaterIntakes` rows deferred. |
| FR-013 | Partial | Three options per meal; user-requested option count (BR-008) not built. |
| FR-014 | Partial | Selection persists on slot; FoodLog write on confirm deferred to tracking FRs. |
| FR-015 | Partial | Swap options respect restrictions; budget not applied inside swaps. |
| FR-016 | Partial | One free daily swap in app; optional DB quota trigger not applied on shared DB. |
| FR-017 | Complete | Extra swaps → 402; no in-app Premium purchase (admin/dev Premium only). |
| FR-018 | Complete | Assessment Included for Free/Premium. |
| FR-019 | Complete | Basic meal plan Included for Free/Premium. |
| FR-020 | Complete | Free daily swap Limited(1); Premium Included. |
| FR-021 | Partial | Premium multi-swap works; swap candidates still not budget-filtered. |
| FR-022 | Complete | Multi-day editing Premium-gated. |
| FR-023 | Complete | Free 5 questions / calendar month; Premium unlimited. Prod Free `UsageLimit=5` verified by team. Live answers need provider credits. |
| FR-024 | Complete | Free 3 analyses / calendar month; Premium unlimited. Prod Free `UsageLimit=3` verified. |
| FR-025 | Complete | Adaptive plan Basic/Advanced. |
| FR-026 | Complete | Grocery Basic/Optimized. |
| FR-027 | Complete | Restaurant recommendations Limited/Advanced. |
| FR-028 | Complete | Restaurant budget optimization (exact ISO currency; no FX). |
| FR-029 | Complete | Progress analytics Basic/Detailed. |
| FR-030 | Complete | Weekly report Premium-only. |
| FR-031 | Complete | Favorite meals. |
| FR-032 | Complete | Home cooking recipes. |
| FR-033 | Complete | Grocery quantities / used-in / freshness (via grocery stack). |
| FR-034 | Complete | Restaurant meal mode (device dish picks). |
| FR-035 | Complete | Per-meal restaurant dish recommendations. |
| FR-036 | Complete | Dish analysis / fit chips. |
| FR-037 | Out of scope | Food delivery / ingredient plan costing (project decision). |
| FR-038 | Complete | Dietary preferences in plan/recipes/assistant; restaurant menus filter Veg/Vegan/Pescatarian. |
| FR-039 | Partial | Allergies enforced broadly; restaurant dietary filter limited to Veg/Vegan/Pescatarian tags. |
| FR-040 | Complete | Medical conditions → dietitian gate on plan generation. |

## External blockers (not code gaps)

| Item | Impact |
|---|---|
| `ConnectionStrings:UserConnection` | Account APIs return 503 until configured. |
| OpenAI-compatible credits | FR-023/024 live calls return 503 when provider returns `insufficient_quota` / `credit_balance_exhausted`. |
| Shared Supabase migrate/SQL | Seeds, RLS, swap trigger, deletion permanent processing — approval required. |
| Premium purchase | No store billing; Subscriptions / Development allowlist only. |
