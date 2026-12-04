# FR-047 — Activity Tracking

**SRS (Desktop detailed table):** The user shall be able to track their daily activity and steps. The system shall obtain supported step/activity information from the user's phone or connected fitness service where available and shall allow relevant activity information to contribute to progress tracking.  
**Acceptance criteria:** Supported activity information is displayed and associated with the user's daily progress.  
**Priority:** Must  
**Primary user:** Regular User  
**Status:** **CV** — complete and verified against the SRS acceptance criteria for the **iPhone / phone-pedometer** path (see manual tests below).  
**Related:** Distinct from **FR-048 Workout Tracking** (manual workout types). Progress consumers already treat `ActivityType == "Steps"` separately from workouts.

## Architecture

| Layer | Role |
|---|---|
| Expo `expo-sensors` Pedometer | Genuine phone step reads when available |
| `src/lib/activityStepsProvider.js` | Permission / availability / today-step provider (no fabricated totals) |
| `src/lib/activityTrackingStore.js` | Per-user SecureStore connection flag |
| `ActivityTrackingService` | Upserts daily `ActivityLogs` for JWT user |
| Existing `ProgressAnalyticsService` / weekly report | Display associated steps in progress |

Connected fitness-service OAuth (Health Connect / HealthKit cloud) is **not** wired in this build. The API accepts `FitnessService` for forward compatibility but the client only syncs **Phone** readings from the pedometer. Unavailable sensors never become invented zeros. **HealthKit / fitness-service integration was not tested.**

## User flow

1. Profile → **Activity tracking** (also linked from Progress).
2. User enables **Connect phone steps** → explainer + permission request only then.
3. On grant, today’s pedometer total is synced via `POST /api/account/activity-tracking/sync`.
4. Progress analytics Premium activity section shows saved step days; Basic users still get the Activity tracking entry point.
5. Disconnect stops further sync; historical step rows remain for progress.

## API

| Method | Path |
|---|---|
| GET | `/api/account/activity-tracking?days=7` |
| POST | `/api/account/activity-tracking/sync` |

Sync body: `{ activityDate: "yyyy-MM-dd", steps: number, source: "Phone" \| "FitnessService" }`.  
Upsert key: `(UserID, ActivityDate, ActivityType="Steps", Source)`. Duplicate same-key rows are collapsed on sync.

## Permissions / platform

- Android: `ACTIVITY_RECOGNITION` in `app.json` (**Android physical-device testing has not passed**)
- iOS: `NSMotionUsageDescription` in `ios.infoPlist`
- Native module: `expo-sensors` (SDK 58)

## Database

Reuses existing `ActivityLogs` (`Source` ∈ Phone / FitnessService / Manual). **No migration.** `TargetMigration` unchanged: `20261114105432_AddMealCatalogSeed`. Production DB apply: **not required** for FR-047.  
Concurrent multi-device upserts still lack a DB unique index; the service collapses same-key duplicates after load.

## Automated tests

Distinct from physical-device checks:

- `ActivityTrackingRulesTests`, `ActivityTrackingServiceTests`
- `src/lib/activityTracking.test.js`
- Full backend suite green at implementation time (677 tests)
- Existing progress / weekly suites still consume `ActivityLogs`

Automated tests do **not** prove OS permission sheets or live pedometer hardware readings.

## Physical-device manual verification (user-performed)

| Field | Value |
|---|---|
| Date | **2026-12-04** |
| Device | **iPhone** (physical) |
| Client | **Expo Go** — not a SmartNutrition custom iOS development build |
| Timezone observed | **Asia/Beirut** |
| Fitness service / HealthKit | **Not tested** (not integrated) |
| Android physical device | **Not tested / not claimed** |

### Confirmed observations

1. Connected phone steps and granted iOS motion permission.
2. Real pedometer reading retrieved: **636 steps** on **2026-12-04**.
3. Reading saved to the backend as `ActivityType = Steps`, `Source = Phone`.
4. Daily progress displayed the saved steps.
5. Navigated away and returned; saved steps persisted.
6. Synchronized again without duplicate records.
7. Disconnected phone-step tracking successfully.
8. Revoked Motion & Fitness permission through iOS Settings (Expo Go permission).
9. App displayed **Permission = Denied** while **Sensor remained Available**.
10. Previously saved **636** steps remained visible.
11. Sync while permission was denied was blocked with: *"Connect activity tracking and allow motion access before syncing."*
12. Open system settings action successfully opened iOS Settings.
13. Restored Motion & Fitness permission.
14. App recognized the restored permission.
15. Synchronization succeeded again without duplicate records.

## SRS acceptance-criteria assessment

| Criterion | Result |
|---|---|
| Supported activity information displayed | **Met** on iPhone Expo Go (636 steps shown; progress association confirmed) |
| Associated with the user's daily progress | **Met** (saved `ActivityLogs` + progress UI; persist across navigation) |
| Obtain from phone where available | **Met** (pedometer + motion permission path) |
| Obtain from connected fitness service where available | **Not available in this build** — no connector; not tested; not required to invent a service |

**Verdict:** FR-047 is **CV** for the implemented phone path against the exact AC. Remaining product/platform gaps (Android device pass, FitnessService/HealthKit, custom iOS/Android native builds) are recorded below and do not reopen the AC for the verified phone path.

## Known limitations

- **Android** physical-device pedometer / permission verification has **not** passed.
- Testing was on **Expo Go**, not a SmartNutrition custom iOS development build / EAS binary.
- No Health Connect / HealthKit fitness-service connector — do not claim `FitnessService` sync.
- Concurrent multi-device upserts lack a DB unique index; service collapses same-key duplicates after load.
