# FR-007 Body Private Assessment (photo retention)

Users choose **Save my photos** or **Delete my photos** after a body assessment (BR-024).

## API

`PUT /api/account/body-assessments/{id}/photo-retention`  
Body: `{ "retainPhotos": true | false }`  
Requires JWT. User id from claims only. Storage deletes use the caller JWT + `MediaPathGuard` and the existing `BodyPhotoStorageCleanups` queue.

| Result | HTTP |
|--------|------|
| Saved / fully deleted | 200 |
| Media removed, Storage cleanup still pending | 202 |
| Before analyze | 400 |
| Cross-user / missing | 404 |

GET latest / GET by id include `photoRetentionStatus`, `photoRetentionDecisionRequired`, `photoRetentionChoice`, `photoRetentionDecidedAt`.

## Status values

| Status | Meaning |
|--------|---------|
| NotApplicable | Assessment not completed yet |
| DecisionRequired | Analyzed; user has not chosen |
| Retained | User chose Save |
| DeletionPending | Delete chosen; Storage cleanup pending |
| Deleted | Delete chosen; Storage cleanup complete |

Closing the app does **not** count as consent to retain.

## Database (requires approval on shared Supabase)

Migration `20261113193000_BodyAssessmentPhotoRetentionDecision`:

```sql
ALTER TABLE public."BodyAssessments"
ADD COLUMN "PhotoRetentionDecidedAt" timestamp with time zone NULL;
```

Additive and non-destructive. **Not applied** to the shared database until approved.

`DatabaseMigrationRunner.TargetMigration` points at this migration id for when you approve `migrate-database`.

## Assessment results after photo delete

`EstimateSummary` and the `BodyAssessments` row remain. Only photographs / `MediaFiles` for that assessment are removed.
