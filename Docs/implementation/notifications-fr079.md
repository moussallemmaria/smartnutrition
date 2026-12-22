# FR-079 Notifications

**Status: CV (complete and verified, isolated prototype scope).** Closed 2026-12-22; the earlier owner-accepted exception is resolved: item 14 was verified live on 2026-12-22.
- **Built and tested:** the backend, the frontend and targeted automated tests are done and pass.
- **Live checks:** items 1–13 passed on 2026-12-21 and 2026-12-22, including actual meal and drink reminder delivery (see "Live verification").
- **Item 14 verified live (2026-12-22):** with the Premium test account `fr081.premium@example.test`, the weekly progress notice arrived and opening it went to the Weekly Nutrition Report page (owner-confirmed on the phone).
- **Earlier exception (historical):** FR-079 was first closed on the owner's acceptance of item 14 as NOT VERIFIED; that exception no longer applies.
- **Not committed:** nothing is committed yet; that needs owner approval.

## What already existed (kept unchanged)

| Category | FR | How it works | Identifier |
|---|---|---|---|
| Water reminders | FR-046 | Interval reminders on the device; preference `NotificationPreferences` type Water plus a schedule payload | `sn-water-…` |
| Planning-period end | FR-052 | One local notification the morning after the plan's last day | `sn-plan-period-end` |
| Appointment reminders | FR-066 | 24 h and 1 h before confirmed appointments; preference type Appointment | `sn-appointment-reminder-…` |

None of these files, endpoints or identifiers was changed. Only `_layout.js` gained extra calls next to the existing ones, and an existing FR-066 test that checks that code is unchanged and passes.

## What FR-079 adds

All delivery is **device-local Expo notifications**, the same architecture as above. There is no push service, no push tokens, no new table, no migration and no script.

| Category | When | Source | Identifier | Tap opens |
|---|---|---|---|---|
| Meal reminders | Breakfast 08:00, lunch 13:00, snack 16:30, dinner 19:30 (device local time) | Upcoming slots of the current plan for today and tomorrow, `Planned` status only; free days are skipped. The selected meal's name is shown when one is chosen | `sn-meal-reminder-<slotId>` | `/plan` |
| Drink reminders | 10:30 | The plan's `Drink` slot. These are separate from water reminders, which keep their own schedule and switch | `sn-drink-reminder-<slotId>` | `/plan` |
| New plan ready | Immediately, once | Only after `generateMealPlan` succeeds, never on failure, a cancel or an empty plan. One per plan id | `sn-new-plan-<planId>` | `/plan` |
| Weekly progress report | Immediately, once a week | The existing FR-030 milestone: a **completed week's** nutrition report is available (Premium access). One per week | `sn-progress-report-<weekStart>` | `/weekly-report` |

**Why fixed times:** meal plans store which meals a day has, not their clock times (`MealSlots` has no time). The reminder times are fixed per slot type and shown on the settings screen.

**Syncing:**
- **When:** on app launch, on return to the foreground, on sign-in or an account switch, when the plan screen loads, and after a setting is saved.
- **How:** each sync first cancels only `sn-meal-reminder-` and `sn-drink-reminder-` identifiers, then schedules the current set. Stale reminders therefore disappear when a meal is marked completed or skipped, when a day becomes free, or when the plan changes.
- **Sign-out:** removes the meal and drink reminders.

**Permission:** the app never asks for permission silently. It schedules only when notifications are already allowed, and the settings screen has an "Allow notifications" button using the existing FR-046 helper.

**Duplicate prevention:** stable identifiers for reminders. For the one-time notices, the keys already shown are stored per user on the device (SecureStore, at most 30).

## Preferences (backend)

- **Endpoint:** `GET` / `PUT api/account/notification-preferences`, with `{ mealReminders, drinkReminders, newPlanNotices, progressNotices }`.
  - All four are required, and any other field is refused (400).
  - It is `[Authorize]`; the identity comes from the token only.
- **Service:** `Notifications/NotificationCategoryPreferenceService.cs`, on the user-scoped database, so each user reads and writes only their own rows.
  - It uses one existing `NotificationPreferences` row per category: types `Meal`, `Drink`, `PlanGenerated` and `Progress`, which are already allowed by `CK_NotificationPreferences_Type`.
  - Water, Appointment and PlanningReview rows are never read or written here.
  - Regular Users only; other roles get 403.
- **Defaults (no row):** meal and drink reminders are **off**, because they are opt-in timed prompts like FR-046 water reminders. New-plan and progress notices are **on**, like the FR-052 and FR-066 notices.
- **Frontend:** a new "Meal & plan notifications" screen (`/notification-settings`), linked from Profile → Dietitians and appointments.
  - It has four switches with hints, loading, error with "Try again", 403, saving (one at a time; a failure reverts the switch), the permission state, and a count of what is scheduled.

## Files

- **Backend:**
  - `Notifications/NotificationCategoryPreferenceService.cs` (new)
  - `Controllers/NotificationPreferencesController.cs` (new)
  - `Program.cs` (one registration line)
- **Frontend:**
  - `src/lib/planNotifications.js` (new, pure)
  - `src/lib/planNotificationScheduler.js` (new)
  - `src/api/notificationPreferences.js` (new)
  - `src/app/notification-settings/index.js` (new)
  - `src/app/_layout.js` (sync, sign-out cancel, tap route)
  - `src/app/plan.js` (sync on load, notice after a successful generation)
  - `src/app/profile/index.js` (link)
  - `package.json` (the new test file is added to `npm test`)
- **Tests:**
  - `SmartNutrition.Tests/NotificationCategoryPreferenceServiceTests.cs` (new)
  - `src/lib/planNotifications.test.js` (new)

## Verification (2026-12-21)

| Check | Result |
|---|---|
| Backend: `NotificationCategoryPreferenceServiceTests` (new) with `AppointmentReminderServiceTests` and `WaterReminderServiceTests` | **40 / 40**. Covered: defaults without writes; enable and disable for each category; no duplicate rows; Water, Appointment and PlanningReview rows untouched; per-user isolation; each field required; a missing body and unknown fields refused; Dietitian, ClinicAdmin and Admin get 403, an unknown user 404; the controller is `[Authorize]` with no identity parameter |
| Backend build | 0 errors. The tests were built into a temporary ignored folder because the running API locks the default output |
| Frontend: `planNotifications.test.js` (new, 9 tests) with the water, water-UI, plan-period, appointment and main-app-lock tests | **42 / 42**. Covered: meal and drink scheduling from the plan; passed, completed, skipped and free slots; switches off; stale reminders cancelled while water, plan-period and appointment notifications are kept; no duplicates on resync; prefix isolation; the new-plan and progress notices once only, and only when on; tap routes; API, scheduler and app wiring, including the notice only after success |
| Other frontend tests that read the edited screens (17 files) | **194 / 194** |
| Babel syntax check of the new and edited screens and modules | Pass |

Not run on purpose:
- the full suites;
- `FoodPhotoConfirmConcurrencyPostgresTests` and `PaymentConfirmationEmailUserSecretsTests`.

The production-database guard was not bypassed, and no database was contacted.

## Limitations

- **Device-local delivery:** nothing reaches a phone until the app has synced its schedule (launch, foreground, plan screen). A plan changed on another device updates this phone's reminders only the next time the app opens. A phone that never opens the app gets no new reminders after the two scheduled days.
- **Partly live-tested:** row-level security on `NotificationPreferences` for the four new types works like the existing Water and Appointment rows (same table, owner policy). Saving and reading the user's own rows passed live (kept after reopening and after signing out and in). Isolation between users is covered by automated tests only.
- **Fixed times:** reminder times are fixed per slot type, not chosen by the user, because plans store no meal times.
- **Progress notices need weekly reports:** they appear only for users with weekly-report access (Premium), when a completed week's report is available. No other progress milestone is used. Free users get no progress notice.
- **Sync side effect:** progress checks call the existing weekly-report "latest" endpoint, which may create that week's report, as opening the weekly report screen already does.
- **Drink vs. water:** drink reminders are for the plan's drink slot. If a water reminder falls at 10:30 too, both appear; they are different prompts.
- **Not covered here:** server-side or remote push (FCM or APNs), e-mail and in-app inboxes.

## Live verification (owner-confirmed, isolated API, phone)

### Passed (2026-12-21)

| # | Check | Result |
|---|---|---|
| 1 | The settings screen shows all four categories | Passed |
| 2 | Preference defaults (meal and drink off, new plan and progress on) | Passed |
| 3 | All four values save and are kept after reopening the screen | Passed |
| 4 | A Regular User can open the notification settings | Passed |
| 5 | A Dietitian does not see the Regular User notification settings; only appointment reminders are offered | Passed |
| 6 | Regular User preferences are kept after signing out and back in | Passed |
| 7 | **New plan ready.** Tested with the Google account after its previous plan was completed. Exactly one notification appeared after a successful generation, tapping it opened the new Plan screen, and reopening the app gave no duplicate | Passed |
| 8 | Existing water reminders stay on | Passed |
| 9 | Existing appointment reminders stay on, and a real 24-hour appointment reminder was received | Passed |
| 10 | The existing planning-period reminder is still there after syncing | Passed |
| 11 | Meal and drink reminder syncing started with both switches on | Passed. This means only that the schedule was synced; delivery is item 12 |

### Passed (2026-12-22)

| # | Check | Result |
|---|---|---|
| 12 | A **meal** reminder arrives at its time, and tapping it opens the expected screen | Passed: received at 08:00 on 2026-12-22; the tap opened the expected screen |
| 13 | A **drink** reminder arrives at its time, and tapping it opens the expected screen | Passed: received at 10:30 on 2026-12-22; the tap opened the expected screen |

### Verified later (2026-12-22)

| # | Check | Result |
|---|---|---|
| 14 | **Weekly progress report** notice, and opening it goes to the weekly report | **Passed** 2026-12-22 with the Premium test account `fr081.premium@example.test`: the notice arrived, and opening it went to the Weekly Nutrition Report page (owner-confirmed on the phone) |

Historical record before that check:

| # | Check | Status |
|---|---|---|
| 14 | **Weekly progress report** notice: once per completed week, and it opens the weekly report | **NOT VERIFIED**, not failed. It was not tested by hand. It needs a Premium account with a completed week's report. The behaviour is covered by the automated tests (`planNotifications.test.js`: once per week, only when on, only for a completed week, the tap route) |

**Closure rule:** FR-079 can move to CV once items 12 and 13 pass, and item 14 is either verified by hand or accepted by the owner as an exception covered by automated tests.

**Closure decision (2026-12-22): FR-079 moved IT → CV on the project owner's explicit acceptance.**
- **Live:** items 1–13 passed.
- **Earlier decision:** on 2026-12-22, before the acceptance, FR-079 was kept at IT because no owner acceptance was recorded.

**Owner-accepted exception (recorded 2026-12-22; superseded the same day: item 14 was verified live, see "Verified later" above):** the project owner explicitly accepted the unverified manual test of the Premium weekly progress notification (item 14) as an exception for FR-079 closure.
- **Reason:** the notification needs an eligible completed Premium weekly report, and none was available for live testing.
- **Status of item 14:** **NOT VERIFIED by hand**, not FAILED. It is not a passed live test.
- **Coverage:** automated tests only (`planNotifications.test.js`: sent once per week, only when switched on, only for a completed week, and the tap opens the weekly report). That is not live verification.
- **Follow-up:** if a Premium account later has a completed weekly report, the manual check (step 5 below) can still be run and recorded.
- **Original checks not reported in the live results:** these are covered by automated tests only, not live-verified, and are listed for completeness, not as blockers:
  - a completed meal's reminder disappears after reopening the plan (step 2);
  - a failed generation shows no new-plan notice (step 4);
  - signing out removes the meal and drink reminders (step 7).

## Live checks planned (original list, isolated API, phone)

1. As a Regular User with a current plan, open Profile → Meal & plan notifications. The defaults are meal and drink off, new plan and progress on. Allow notifications.
2. Turn on meal and drink reminders. The screen reports the number scheduled for today and tomorrow. Mark a meal completed, reopen the plan, and check that its reminder is gone.
3. A reminder fires at its time (or move the device clock), and tapping it opens the plan.
4. Generate a new plan, after the period ends. A single "Your new meal plan is ready" notice appears and opens the plan. A failed generation shows none.
5. Premium user with a completed week: one "weekly progress report is ready" notice, which opens the weekly report and does not repeat.
6. Water, planning-period and appointment reminders still work as before.
7. A Dietitian account gets 403 on the settings screen. Signing out removes the meal and drink reminders.
