# FR-048 — Workout Tracking

**SRS (Desktop detailed table):** The user shall be able to record workouts manually. The system shall allow the user to record workout days and workout types such as cardio, legs, upper body, or full-body workouts.  
**Acceptance criteria:** The user can record a workout and the workout appears in their activity history.  
**Priority:** Must  
**Primary user:** Regular User  
**Status:** CV (client-verified on physical iPhone via Expo Go, 2026-12-04).  
**Related:** Distinct from **FR-047 Activity Tracking** (phone steps). Progress analytics already count non-`Steps` `ActivityLogs` as workouts.

## Architecture

| Layer | Role |
|---|---|
| Existing `ActivityLogs` | Persist manual workouts (`Source = Manual`, `ActivityType` = workout type) |
| `WorkoutTrackingService` | Create / list / update / delete for JWT user |
| Profile + Progress links | Navigate to `/workout-tracking` |
| Progress analytics | Shows workout rows separately from FR-047 Steps |
| Date picker UI | `@react-native-community/datetimepicker` (Expo Go–compatible): iOS spinner, Android calendar dialog |

Create always **inserts** a new `ActivityID` — never upserts — so multiple workouts on the same day remain independent. No invented calories, distance, heart rate, duration, or steps.

## Supported workout types

Stored values (SRS examples):

| Value | Label |
|---|---|
| `Cardio` | Cardio |
| `Legs` | Legs |
| `UpperBody` | Upper Body |
| `FullBody` | Full Body |

These are **not** the profile lifestyle `WorkoutType` enum (`None` / `Strength` / `Mixed` / `Sports`).

## API

| Method | Path |
|---|---|
| GET | `/api/account/workouts?days=30` |
| POST | `/api/account/workouts` |
| PUT | `/api/account/workouts/{activityId}` |
| DELETE | `/api/account/workouts/{activityId}` |

Create/update body: `{ workoutDate: "yyyy-MM-dd", workoutType: "Cardio" \| "Legs" \| "UpperBody" \| "FullBody" }`.

## Date / timezone

Profile IANA timezone via `UserLocalCalendar.Today`. Rejects future dates and dates older than 90 days. Displayed history uses the stored `ActivityDate` (date-only).

Client date picker:

- Defaults to today (from history / local calendar).
- Allows past dates within the 90-day lookback.
- Blocks future dates via `maximumDate` plus form/API validation.
- Serializes with local `getFullYear` / `getMonth` / `getDate` helpers (`parseIsoDateLocal` / `isoDateLocal`) so YYYY-MM-DD does not shift across UTC midnight.

## Database

Reuses `ActivityLogs`. **No migration.** `TargetMigration` unchanged: `20261114105432_AddMealCatalogSeed`. Production SQL: **not required**.

## Automated tests

- `WorkoutTrackingRulesTests`, `WorkoutTrackingServiceTests` (backend validation including invalid type and future dates)
- `src/lib/workoutTracking.test.js` (form guards, history mapping, date helpers, DateTimePicker wiring)

Automated backend coverage includes rejecting unsupported workout types. That path is **not** exercised through the mobile UI, which only offers the four SRS chips.

## Manual testing — iPhone / Expo Go (2026-12-04)

Physical device: iPhone via Expo Go. Results:

1. Workout screen opened successfully in Expo Go.
2. Cardio workout saved for `2026-12-04`.
3. Workout remained after navigating away and returning.
4. Legs workout saved for past date `2026-12-03`.
5. Multiple workouts on the same day worked.
6. Editing an existing workout worked without creating a duplicate.
7. Deleting a workout worked.
8. Progress integration worked.
9. Workout records and phone step tracking remained separate.
10. Future-date validation was tested and worked.
11. **Invalid workout type was not manually tested through the UI** because the UI does not allow entering an invalid type. Automated backend validation for invalid types remains documented under Automated tests above — do not treat item 11 as a manual pass.

## Native date picker — iPhone / Expo Go (2026-12-04)

Physical device pass after replacing manual `yyyy-MM-dd` typing with `@react-native-community/datetimepicker`:

1. Native day / month / year spinner opened successfully.
2. Date selection worked.
3. Selected date displayed correctly in the UI (readable label + `yyyy-MM-dd`).
4. Past-date selection worked.
5. No timezone shift was observed (selected calendar day matched saved/history `yyyy-MM-dd`).

## Known limitations

- Optional duration / calories are intentionally omitted (not invented).
- Profile lifestyle workout preference remains independent of FR-048 logs.
- Android physical-device date-picker pass not recorded in this session (implementation uses the native Android calendar dialog).
