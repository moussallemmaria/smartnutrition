# FR-003 — Data synchronization (server-truth refresh)

**Status (2026-12-23): CV.** Verified live on two devices (Android and iPhone, same Premium account): 7 synchronization tests passed, in both directions across the tested data categories, plus 2 supplementary checks (nutrition assessment comparison without recalculation; independent device sessions). See `fr003-two-device-live-test.md`.

## SRS

| Field | Requirement |
|---|---|
| User | Access account and current information from supported devices |
| System | Synchronize account, nutrition, meal-plan, progress, and tracking across logged-in devices |
| Acceptance | Changes on one supported device become available on another authenticated device |

Conflict resolution, offline write queues, and last-write-wins rules are **not** defined in the SRS and are **not** implemented.

## Product policy (approved)

1. The server is the source of truth.
2. Clients read via authenticated GETs (`GET /api/sync` + feature APIs).
3. Clients write via existing authenticated mutations, then invalidate caches and refetch.
4. No merge of divergent offline edits.
5. Device-local restaurant picks remain local (FR-034).

## `GET /api/sync`

JWT subject only. User-scoped database. Regular User required (else 403). `UserConnection` unavailable → 503.

### Response (additive; existing fields preserved)

```json
{
  "syncedAt": "2026-12-02T12:00:00+00:00",
  "account": {
    "userId": "…",
    "email": "user@example.com",
    "fullName": "Sync Tester",
    "stored": true
  },
  "profile": { },
  "currentMealPlan": {
    "planId": "…",
    "startDate": "2026-11-30",
    "endDate": "2026-12-10",
    "status": "Active"
  },
  "latestProgress": {
    "progressId": "…",
    "recordedOn": "2026-12-01",
    "weightKg": 64.5
  },
  "tracking": {
    "foodLogCount": 1,
    "waterLogCount": 0,
    "activityLogCount": 0
  },
  "deletionRequest": null,
  "nutrition": {
    "hasAssessment": true,
    "assessmentId": "…",
    "assessedAt": "2026-12-02T12:00:00",
    "calorieTarget": 1639.0,
    "waterTargetMl": 2275,
    "isOutdated": false,
    "canGeneratePlan": true,
    "requiresDietitianConsultationBeforeMealPlanning": false,
    "isReady": true
  }
}
```

`nutrition` is built from `INutritionAssessmentService.GetReadinessAsync` — **no duplicated calorie/water calculation**. Full assessment bodies, meal-plan days/slots, food/water logs, grocery lists, and photos remain on their feature APIs.

## Mobile

| Event | Behavior |
|---|---|
| Sign-in / session save | `invalidateAll()` then store token |
| Home / Profile focus | `getSync(token, { force: true })` |
| Profile app resume | Reload only when focused and AppState returns from `background`/`inactive` (no duplicate with focus load) |
| Successful mutations | existing `invalidateUserData()` |
| Cache concurrency | Generation counters skip stale in-flight writes after `invalidate` / force-refresh |

## Code

| Layer | Files |
|---|---|
| API | `Controllers/SyncController.cs` |
| Service | `Sync/SyncService.cs`, `Sync/SyncRules.cs` |
| DTOs | `Models/Sync/SyncDtos.cs` |
| Client | `src/api/sync.js`, `src/app/home.js`, `src/app/profile/index.js`, `src/session.js` |
| Tests | `SmartNutrition.Tests/SyncServiceTests.cs`, `SyncRulesTests.cs`, `src/lib/syncUi.test.js`, `src/lib/profileRefresh.test.js`, cache concurrency in `src/lib/apiCache.test.js` |

## Limitations

- Sync is an index/bootstrap, not a full offline replica.
- Short-lived GET cache still exists for non-forced reads; Home/Profile always force.
- Water occasion completion remains FR-044; counts reflect `WaterLogs` only when present.
