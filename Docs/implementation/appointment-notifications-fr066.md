# FR-066 Appointments Notifications — implementation notes

**SRS acceptance criterion (v0.2):** "A scheduled appointment produces the configured reminder notifications."
**Business rules:** BR-040, BR-041 (`Docs/requirements/business-rules-addendum-fr065.md`, FR-066 section). SRS v0.2 is unchanged.
**Status:** implemented and automatically tested on 2026-12-12; Android device check still to do (checklist below).

## Scope

- Regular Users and Dietitians get local reminders **24 hours** and **1 hour** before each **Booked** appointment.
- Both reminders are on by default, and each has its own switch.
- Not included (by decision): booking, cancellation and rescheduling event notices, remote push, and Firebase.

## Architecture

| Part | File | Role |
|---|---|---|
| Preferences API | `Controllers/AppointmentReminderController.cs` | `GET` and `PUT /api/account/appointment-reminders`. `[Authorize]`, identity from the JWT only, no-store. Returns 400 (validation), 401, 403 (unsupported role), 404 or 503. |
| Service | `Notifications/AppointmentReminderService.cs` | Roles User and Dietitian; others are refused. Runs in the user database scope (RLS `notification_preferences_own` / `notifications_own`). |
| DTOs | `Models/Notifications/AppointmentReminderDtos.cs` | Request `{ remind24Hours, remind1Hour }`: both are required, so a partial body cannot silently change the other switch. The response adds `leadMinutes`, `isDefault` and `note`. |
| Registration | `Program.cs` | `AddScoped<AppointmentReminderService>()` |
| Pure logic | `src/lib/appointmentReminders.js` | Builds reminders from the appointment list, role wording, identifiers, cancel and schedule against an injected notifications API, tap-to-route, permission text. |
| Device scheduler | `src/lib/appointmentReminderScheduler.js` | expo-notifications. Android channel `appointment-reminders`. Reuses the FR-046 permission helpers and foreground handler. Serialized `syncAppointmentReminders`. |
| API client | `src/api/appointmentReminders.js` | GET and PUT. |
| Settings screen | `src/app/appointment-reminders/index.js` | Two independent switches, permission status, "Allow notifications" / "Open phone settings", count of scheduled reminders. |

### Storage (no schema change)

This follows the FR-046 water-reminder pattern:

- **`NotificationPreferences` (UserID, `Appointment`):** `IsEnabled` = at least one reminder is on. `PreferredTime` is unused (null).
- **One `Notifications` row** (type `Appointment`, `ScheduledAt` and `SentAt` null) with the message `APPOINTMENT_REMINDER_SETTINGS_V1:{"leadMinutes":[1440,60]}`. Saving replaces it.

Reading rules:

| Stored state | Result |
|---|---|
| No preference row | Defaults: both on, `isDefault: true`. Nothing is written by a GET. |
| Row disabled | Both off. |
| Row enabled, payload valid | The lead times listed in the payload. |
| Row enabled, payload missing, malformed or empty | Both on. Unknown minute values are ignored. |

Only `1440` and `60` are accepted, so no other lead time can be stored or scheduled.

## Scheduling and sync

`buildAppointmentReminders(bookings, prefs, { now, role })`:

- Only `status === 'Booked'` with a valid start in the future.
- For each enabled lead time, the fire time is `startsAt − lead`. Fire times at or before now are skipped.
- Sorted by fire time and capped at 60 to stay well under the OS alarm limit.
- Identifier: `sn-appointment-reminder-{appointmentId}-{minutes}`. Data: `{ kind: 'appointment-reminder', appointmentId }`.

Wording never includes payment information:

- **User:** "Appointment in 24 hours" / "Your online consultation with {dietitian} starts {time}."
- **Dietitian:** "Client appointment in 1 hour" / "Your in-person consultation with {client} starts {time}."

Each sync **cancels only this feature's notifications**: those with the `sn-appointment-reminder-` prefix or data kind `appointment-reminder`. It then schedules the new set. FR-046 (`sn-water-…`, category `water-reminder`) and FR-052 (`sn-plan-period-end`) notifications are never touched. Tests cover this.

**When a sync runs:**

| Trigger | Where |
|---|---|
| App launch, sign-in, account switch | `_layout.js` account effect: on every route change it compares the signed-in account with the last synced one. |
| Return to foreground | `_layout.js` AppState listener (same effect as the FR-046 water refresh). |
| Opening My Appointments | `appointments/index.js`, using the list it just loaded (no extra request). |
| After booking, deposit, cancel (user or dietitian), reschedule | `book.js`, `pay.js`, `[appointmentId].js` |
| Changing a switch or granting permission | Settings screen |
| Sign-out or session ended | `_layout.js`: no session means the appointment reminders are cancelled. Profile sign-out navigates to `/welcome`, which triggers this. |

When the server or the appointment list can't be reached, the sync keeps the existing schedule; it never guesses. When permission is not granted, existing appointment reminders are cancelled and nothing is claimed as scheduled.

**Cancelled and rescheduled appointments** are no longer Booked, so their reminders disappear on the next sync. A rescheduled replacement is Booked and gets its own reminders.

**Tap handling:** `_layout.js` uses `Notifications.useLastNotificationResponse()`, which also covers a cold start from a tap. `appointmentRouteFromNotificationResponse` accepts only `kind: 'appointment-reminder'` with a well-formed GUID, then routes to `/appointments/{id}`. Other notifications and malformed or missing ids are ignored. The detail screen loads the live state, so a stale reminder shows the current status (for example, Cancelled).

## Android permissions and channel

- The app uses the expo-notifications plugin already configured for FR-046. Android 13+ requires the runtime `POST_NOTIFICATIONS` permission, which the settings screen requests with "Allow notifications". If it is permanently denied, the screen offers "Open phone settings".
- Channel `appointment-reminders` ("Appointment reminders", HIGH importance) is separate from `water-reminders`, so the user can mute one without the other.
- Triggers are `DATE` triggers scheduled by the OS. They fire while the app is closed. They do not survive the app being uninstalled or its data being cleared, and they are re-created at the next app open.

## Limitations (stated honestly)

- **Device-local only.** If the dietitian cancels or the client reschedules on another phone, this phone's reminders are corrected only at its next sync (launch, foreground, My Appointments, or an action). Until then, a reminder for a cancelled appointment can still appear. Tapping it opens the appointment, which shows its real status.
- **Delivery is not guaranteed.** Battery optimisation, Do Not Disturb, a disabled channel or revoked permission can delay or block a reminder. The app does not claim otherwise.
- **Times** are absolute instants (from the server's `startsAt`), so they fire correctly if the phone's time zone changes. The displayed time uses the phone's locale.
- **One device per account.** Each phone that the account signs into schedules its own reminders. Signing out cancels them on that phone.
- Expo Go on Android has limited notification support; use the development build (`expo-dev-client`).

## Test results (2026-12-12)

| Suite | Result |
|---|---|
| `SmartNutrition.Tests` `AppointmentReminderServiceTests` (new) | **23 / 23 passed**: defaults with no writes, independent switches (4 combinations), round trip, single payload on re-save, both roles, Admin/ClinicAdmin refused, unknown account, missing-switch validation with no writes, ownership isolation, malformed payloads (5), enabled row without payload, disabled row, water rows untouched, prefix parsing. |
| Booking, water, plan-period and planning-review .NET tests | 48 / 48 passed |
| Broad .NET suite (excluding live Postgres/Supabase auth suites) | 891 passed, 9 failed. The 9 are the same pre-existing failures caused by the alternate `--artifacts-path` (script and snapshot files resolved relative to the build output). The list is unchanged from before FR-066. |
| `src/lib/appointmentReminders.test.js` (new) | **15 / 15 passed** |
| Full JS suite (`npm test` file list, including auth/OAuth) | **516 / 516 passed** |
| `expo export --platform android` | Bundle compiled successfully (output in the scratchpad, not in the repo). |

## Android device checklist (not yet done)

Use the development build against the **isolated** stack (`npm start -- -AspNetEnvironment Fr060Isolated`).

1. Signed in as a Regular User, open Profile → Care → Appointment reminders. Both switches are on. Tap "Allow notifications" and accept.
2. Book a slot about 70 minutes ahead and pay the isolated test deposit. Return to the settings screen: "1 reminder scheduled" (the 24 h time has already passed).
3. Close the app fully. About 1 hour before the start, a notification titled "Appointment in 1 hour" appears.
4. Tap it. The app opens on that appointment's detail screen.
5. Turn off "1 hour before". The count drops to 0. Turn it back on.
6. Cancel the appointment. Its reminder is removed (the settings screen shows 0).
7. Book again, then reschedule: the reminders move to the new time.
8. Sign in as the dietitian on a second phone, or after signing out. The dietitian's reminder reads "Client appointment in 1 hour … with {client}".
9. As the dietitian, cancel. On the client's phone, open the app: the reminder is gone after the sync.
10. Water reminders (FR-046) and the plan-end reminder (FR-052) still fire as before.
11. Deny the permission in Android settings. The screen explains that reminders cannot be scheduled and offers "Open phone settings".
12. Sign out. No appointment reminders remain scheduled for that account.
