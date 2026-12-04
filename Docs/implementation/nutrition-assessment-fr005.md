# FR-005 Nutrition Assessment

End-to-end nutrition assessment for authenticated users. Estimates only — not medical diagnosis.

## Endpoints

All routes require JWT. User id comes from token claims only (`api/account/nutrition-assessments`).

| Method | Path | Purpose |
|--------|------|---------|
| GET | `/readiness` | Missing profile fields, latest assessment, dietitian flag |
| GET | `/latest` | Latest persisted assessment for the caller |
| GET | `/` | Previous assessments (newest first) |
| GET | `/{id}` | One assessment owned by the caller |
| POST | `/` | Calculate from current profile and persist a new row |

## Persistence

Uses existing `public.NutritionAssessments` table (no new migration required for FR-005). Ownership is enforced by `UserID` filters plus the user-scoped database session.

## Equations and assumptions

Documented in `Nutrition/NutritionAssessmentAssumptions.cs`:

- **BMR:** Mifflin–St Jeor (1990)
- **TDEE:** BMR × activity factor (Sedentary 1.2 … ExtraActive 1.9)
- **Calories:** goal delta (−500 / 0 / +300 / −250) with adult floors (1200 female / 1500 male)
- **Macros:** goal-specific protein/carb/fat energy splits
- **Water (FR-045):** `round(weightKg × 35) + activity extra`, clamped 1500–5000 ml (see `water-target-fr045.md`)

## Medical / BR-004

If medical conditions exist and `AutomaticPlanningAllowed` is false, responses set
`requiresDietitianConsultationBeforeMealPlanning`. The assessment still returns
estimates; it does not enable automatic meal planning (FR-010 remains separate).

## Frontend

Expo route: `/nutrition-assessment` (entry from Profile).

FR-009 review (outdated detection, plan blockers, return-to-review editing) is described in `nutrition-assessment-review-fr009.md`.
