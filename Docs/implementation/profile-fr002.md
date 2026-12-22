# FR-002 — Profile

**Status: CV (complete and verified, isolated prototype scope).** Closed 2026-12-22 (P → CV).
- **Automated:** new `ProfileServiceFr002Tests` and `ProfileApiFr002Tests` (21/21), related backend tests 172/172, frontend profile tests 27/27.
- **Live phone (2026-12-22, Android, owner-confirmed):** the checks below passed.
- **Not committed:** the two new test files are untracked; commits need owner approval.

## Requirement (SRS v0.2 Merged, 2026-12-12)

| Field | Text |
|---|---|
| User-level | "The user shall be able to create and maintain a personal profile containing information needed for nutrition personalization." |
| System-level | "The system shall allow users to enter and update information including age, gender, height, weight, activity level, workout type, goals, allergies, food dislikes, dietary preferences, medical conditions, preferred cuisines, budget, preferred number of meals, and relevant planning preferences." |
| Primary user | Regular User |
| Priority | Must |
| Acceptance criterion | "The user can enter, view, and edit their profile information, and updated information is used in subsequent nutrition assessments and plans." |
| Related rules | BR-001 (18 and over), BR-002 (allergens never recommended), BR-003 (preferences and dislikes considered), BR-004 (medical conditions need a dietitian before automatic planning), BR-015 (profile stays accessible) |

**Approved scope decision (2026-12-22):** FR-002 covers entering, saving, viewing and editing the budget as part of the profile. The saved budget is used for restaurant recommendations through FR-028. Budget-based ranking of home meal plans belongs to FR-010 and is not an FR-002 blocker.

## Implementation

| Part | Files |
|---|---|
| API | `Controllers/ProfileController.cs`: `[Authorize]` `GET /api/profile/options`, `GET /api/profile`, `PUT /api/profile`; after a save the current plan is updated for new restrictions (`MealPlanService.ApplyProfileRestrictionsAsync`, FR-037/038); 404 no profile, 403 other roles and dietitian applicants (FR-076), 409 concurrent save, 503 database unavailable |
| Validation | `Models/Profile/ProfileDtos.cs` → `Profiles/ProfileRules.cs`, values in `Profiles/ProfileValues.cs` (18+, height 100–250 cm, weight 30–350 kg, fixed choice lists, budget and currency together, 1–6 meals a day, text limits, time zone) |
| Service | `Profiles/ProfileService.cs`: first save creates `Users` (email from the token) and `UserProfile`; edits sync `UserAllergies`, `UserDietaryPreferences`, `UserCuisines`, `UserFoodDislikes` and `MedicalConditions` (new conditions Pending with automatic planning off; kept conditions keep their review status; removed ones are deleted); goal changes recorded in `GoalChanges` (FR-082) |
| Ownership | User-scoped database session (row-level security) plus explicit `UserID` filters; the user comes from the token only |
| App | `src/app/profile/index.js` (view and sections), `src/app/profile/edit.js` (11-step onboarding; section editing), `src/profileForm.js`, `src/api/profile.js`, `src/lib/profileSections.js`, `src/lib/profileSummary.js` |
| Use downstream | Assessment (`NutritionAssessmentService`: outdated when inputs change; recalculation); plans (`MealPlanService`, `MealPlanGenerator`, `AdaptiveMealPlanService`: allergies, preferences, dislikes, planning notes, medical gate, meals per day, cuisines); budget in `BudgetOptimizationService` (FR-028) |

**Earlier setup notes resolved for the isolated scope:** `ConnectionStrings:UserConnection` is required by the `Fr060Isolated` startup guard (restricted login, isolated project), and the `SeedProfileLookups` migration is #8 of the 13 recorded migrations up to the pinned target on the isolated project. Both remain outstanding only for the shared/production project, which is outside the approved scope.

## Automated verification (2026-12-22)

| Suite | Result |
|---|---|
| `SmartNutrition.Tests/ProfileServiceFr002Tests.cs` (new, untracked): 9 tests, 11 cases. Real `ProfileService`, in-memory database: first save with all 15 SRS fields; exact read-back; scalar edits and budget/currency clearing; adding and removing allergies, preferences, cuisines and dislikes; medical conditions (kept status, new Pending, removed deleted, review flag); NotFound; NotRegularUser for Dietitian, ClinicAdmin and Admin; per-user isolation; unknown list ids and a missing token email refused | Passed |
| `SmartNutrition.Tests/ProfileApiFr002Tests.cs` (new, untracked): 8 tests, 10 cases. Real `ProfileController`, services and JwtBearer pipeline with the production identity rules, test-only tokens, in-memory database: 401 without or with a forged token; 404 before a profile; 400 field errors; service list error as 400; save then read for the token subject only; options; 403 for other roles; 403 for a dietitian applicant | Passed |
| New FR-002 backend tests | **21/21** |
| Related existing backend tests (`ProfileRulesTests`, `NutritionAssessmentServiceTests`, `NutritionAssessmentReviewTests`, `PlanRestrictionsFr038To040Tests`, `MealPlanServiceTests`, `MealPlanGeneratorTests`, `FoodDislikeResolverTests`, `SyncServiceTests`, `AuthJourneyFr001Tests`, `OwnerConnectionBoundaryTests`) | **172/172** |
| Frontend profile tests (`profileSections`, `profileSummary`, `profileReturn`, `profileRefresh`, `goalModificationUi`, `keyboardUi`, `syncUi`) | **27/27** |
| Backend test project build (temporary artifacts folder) | 0 errors, 5 existing warnings (CS8601 ×2 in `Admin/AdminClinicCreationService.cs`; xUnit2013 ×2 and xUnit2029 ×1 in existing test files) |

## Live phone verification (2026-12-22, Android, owner-confirmed)

Account: the owner's existing Google test account (no account details recorded).

| # | Check | Result |
|---|---|---|
| 1 | Initial profile setup was required when the account was first used | Passed |
| 2 | Profile information and all visible profile sections displayed correctly | Passed |
| 3 | Activity and goal, Food preferences and Planning sections expanded correctly | Passed |
| 4 | Empty medical-condition state displayed correctly | Passed |
| 5 | The profile editor opened and exposed the editable fields | Passed |
| 6 | Weight changed from 50 kg to 55 kg, saved and displayed correctly | Passed |
| 7 | An additional food dislike was added and displayed correctly | Passed |
| 8 | A temporary test medical condition was added, shown as Awaiting Review, and triggered the dietitian-review warning | Passed |
| 9 | Removing that condition cleared the warning | Passed |
| 10 | An invalid height of 50 cm was rejected with "Enter a height between 100 and 250 cm." | Passed |
| 11 | The original height of 160 cm remained unchanged | Passed |
| 12 | Changing the weight made the nutrition assessment outdated | Passed |
| 13 | Recalculation succeeded and showed updated nutrition targets | Passed |
| 14 | A three-day meal plan was generated | Passed |
| 15 | Three meals per day were verified | Passed |
| 16 | A Peanuts allergy was added and shown in the profile | Passed |
| 17 | After reopening/refreshing, the plan contained no peanuts or peanut-based ingredients | Passed |
| 18 | After force-closing and reopening Expo Go, the Google session and the updated profile persisted | Passed |

**Scope of the live evidence:** these checks establish the observed behaviour for this account and session. Not every profile field and not every allergy type was tested individually on the phone; the full field set is covered by the automated tests above.

## Known limitations (kept)

- PostgreSQL-specific row-level-security ownership was not tested; the automated tests use an in-memory database.
- The dietitian-applicant refusal test simulates the database trigger; the real trigger was not executed.
- Concurrent profile saves (409) are not tested.
- The frontend `validateProfile` has no dedicated unit test.
- Budget-based ranking of home meal plans belongs to FR-010.

These limitations do not prevent CV for the implemented scope and completed verification.
