# FR-046 — Water Reminders

**SRS (detailed table):** The user shall receive water reminders according to their schedule. The system shall generate water reminders according to the user's selected schedule and allow the user to manage notification preferences.  
**Acceptance criteria:** The system sends water reminders according to the user's configured schedule.  
**Priority:** Must  
**Status:** Complete and verified (automated). Device OS delivery requires a native build / physical device check.  
**Device verification complete (owner-confirmed, phone, isolated project, 2026-12-23):** (1) an hourly water reminder notification was received at 2:00 PM on 2026-12-23; (2) disabling reminders stopped the notifications; (3) the reminder settings persisted after closing and reopening the app.  
**Related:** FR-044 water tracking and FR-045 targets are unchanged. Reminders never create WaterLogs.

## Architecture

| Layer | Role |
|---|---|
| Expo `expo-notifications` | Local OS notification scheduling (Android / iOS) |
| `src/lib/waterReminders.js` | Pure schedule validation and fire-time expansion |
| `src/lib/waterReminderScheduler.js` | Permission + cancel/reschedule against the OS |
| `src/lib/waterReminderStore.js` | Per-user SecureStore / localStorage cache |
| `WaterReminderService` | Persists preferences for the JWT user |
| `NotificationPreferences` (type `Water`) | `IsEnabled` + `PreferredTime` (window start) |
| `Notifications` schedule payload row | Stores end time + interval as `WATER_REMINDER_SCHEDULE_V1:{json}` without a schema migration |

Remote push (FCM/APNs server push) is **not** used. Reminders are local notifications.

## User-configurable options

- Enable / disable
- Start time (HH:mm)
- End time (HH:mm, must be after start)
- Interval minutes (30–240; chips 60 / 90 / 120 / 180)

Defaults: off, 09:00–21:00 every 120 minutes.

## Scheduling behaviour

1. Expand clock times from start through end by interval.
2. On save, Water Reminders focus, root layout mount, and AppState `active`: cancel identifiers prefixed `sn-water-`, then schedule DATE triggers for remaining times today through `daysAhead` (default 2 local days).
3. Times ≤ now are skipped. “Today” for the completed-target skip uses device-local `isoDate()`, not UTC.
4. **Completed-day skip rule:** if today’s FR-044 water progress has `remainingMl === 0` and a positive target, do not schedule further fires for the rest of today. Later days in the window are still scheduled. Completing a glass while the app is closed does not cancel already-queued OS notifications until the next sync.
5. Disabling reminders cancels all SmartNutrition water schedules.
6. Duplicate identifiers are avoided by cancel-then-schedule and stable id format.

Reminders are **not** medical advice and do not mark intake complete.

## Permissions

- Explainer shown when enabling.
- `requestPermissionsAsync` only when enabling / saving enabled prefs.
- Denied / unavailable: clear message; optional “Open system settings”; reminders are not claimed active.
- Web: permission `unavailable` (no OS local notifications in browser).

`app.json` registers the `expo-notifications` plugin and Android `POST_NOTIFICATIONS` / boot / exact-alarm permissions. A **new native build** is required after adding the plugin for device testing outside Expo Go constraints.

## Timezone

Preference clock times are local wall times. Fire dates use the device local calendar when scheduling. The API returns the profile `TimeZoneId` for display; OS scheduling uses the phone’s local zone (aligned with how users experience notifications).

## Backend API

| Method | Path |
|---|---|
| GET | `/api/account/water-reminders` |
| PUT | `/api/account/water-reminders` |

Body: `{ enabled, startTime, endTime, intervalMinutes }`. JWT subject only; user-scoped DB session.

## Migration

**None required.** Schedule end/interval reuse the existing `Notifications` table payload pattern. `TargetMigration` unchanged: `20261114105432_AddMealCatalogSeed`. Production DB changes: **not applied**.

## Tests

- `WaterReminderRulesTests`, `WaterReminderServiceTests`
- `src/lib/waterReminders.test.js`
- FR-044/045 suites remain in the full backend run

## Known limitations

- Automated tests do not prove a physical Android/iOS device displayed a banner. *2026-12-23:* device delivery has since been verified on the owner's phone (see the status lines above).
- Expo Go may limit some notification behaviours; use a dev client / release build for full verification.
- Mid-day glass completion cannot cancel already-scheduled OS notifications until the next app sync.
- Web does not deliver local notifications.
