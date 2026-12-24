# FR-003 Data synchronization: two-device live test (2026-12-23)

**Result:** all 9 checks passed (owner-reported, observed on two physical devices): 7 synchronization tests (6 direct scenarios plus the notification-preference test), which demonstrated synchronization in both directions across the tested data categories, and 2 supplementary checks providing additional verification. *(Wording corrected on 2026-12-23 to separate the supplementary checks; results and status unchanged.)* FR-003 moved **IT → CV** on 2026-12-23 on owner approval. Design and code: `Docs/implementation/sync-fr003.md`.

**SRS (v0.2), FR-003 Data (Must):** "The system shall synchronize the user's account, nutrition, meal-plan, progress, and tracking information across supported logged-in devices." **Acceptance:** "Changes made to the user's account on one supported device become available on another authenticated device."

## Setup

| Item | Value |
|---|---|
| Devices | One Android phone and one iPhone, both running the app in Expo Go |
| App build | Expo/Metro development server in LAN mode on the development PC (`exp://192.168.10.45:8081`), same Wi-Fi network |
| Backend | The running local API and LAN proxy on the development PC (API in the `Fr060Isolated` environment, which uses the isolated Supabase project); neither was restarted or reconfigured for the test |
| Account | One Premium SmartNutrition account, signed in on both devices at the same time (the account is not named in this report) |
| Mechanism under test | Server-truth synchronization: each device writes through the existing authenticated APIs and re-reads from the server (`GET /api/sync` plus the feature APIs, forced on Home/Profile focus and on app resume). There is no push channel and no offline merge, so "appeared automatically" below means the change was shown on the second device without being entered there again. |

## Synchronization tests

Six direct synchronization scenarios and the notification-preference test. Together they demonstrated synchronization in both directions across the tested data categories: Android → iPhone (1, 3, 4, 7) and iPhone → Android (2, 5, 6). Each individual test was run in one direction only, as shown.

| # | Data | Changed on | Observed on | What was done | Result |
|---|---|---|---|---|---|
| 1 | Water tracking | Android | iPhone | Water added | **PASS**: appeared on iPhone |
| 2 | Meal completion | iPhone | Android | Meal marked completed | **PASS**: appeared on Android |
| 3 | Undo meal completion | Android | iPhone | Completion undone | **PASS**: undo appeared on iPhone |
| 4 | Profile | Android | iPhone | One harmless profile change | **PASS**: appeared on iPhone |
| 5 | Workout tracking | iPhone | Android | Workout added | **PASS**: appeared on Android |
| 6 | Steps | iPhone | Android | Steps synchronized | **PASS**: steps shown on Android |
| 7 | Notification preferences | Android | iPhone | Weekly Progress Report switched ON → OFF, then restored to ON | **PASS**: both changes appeared on iPhone; the original ON setting is back |

SRS areas covered by these tests: account (4, 7), meal plan (2, 3), progress and tracking (1, 5, 6).

## Supplementary checks

These two checks provide additional verification. They are **not** synchronization of a change from one device to the other.

| # | Check | What was done | Result |
|---|---|---|---|
| S1 | Nutrition assessment comparison | Existing assessment information and targets compared on the two devices. Nothing was updated and **no recalculation was performed** | **PASS**: identical on both. This shows existing nutrition data is presented consistently; it does not show that a new or changed assessment propagates |
| S2 | Independent device sessions | Signed out on Android | **PASS**: the iPhone stayed signed in and usable |

## Live-device verification versus automated tests

- **Live-device verification (this report):** the seven synchronization tests and two supplementary checks above, performed and observed by the project owner on two physical devices. The results are as reported by the owner; no screenshots or logs are attached to this report.
- **Automated tests (separate, pre-existing):** `SmartNutrition.Tests/SyncServiceTests.cs`, `SyncRulesTests.cs`, `src/lib/syncUi.test.js`, `src/lib/profileRefresh.test.js` and the cache-concurrency tests in `src/lib/apiCache.test.js`. They cover the sync endpoint, its rules and the client refresh behaviour; they do not involve two devices. They were not re-run for this report.

## What was not tested

- Not every data type was exercised. Examples not covered: grocery lists, food logs and photo analyses, progress photos, favourites, appointments and payments, and plan regeneration.
- **Restaurant dish selections are device-local by design (FR-034, product policy item 5 in `sync-fr003.md`) and are not expected to synchronize.**
- Only a regular (Premium) user was tested; the SRS also lists dietitians and clinic administrators as primary users of FR-003.
- Conflict resolution, offline edits and simultaneous edits on both devices are out of scope (not defined in the SRS and not implemented).
- Devices were on the same Wi-Fi network as the development server; other networks were not tested.
