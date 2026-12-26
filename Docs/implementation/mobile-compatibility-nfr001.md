# NFR-001 Mobile Platform Compatibility

**SRS:** "The application shall support both Android and iOS devices within the versions selected by the development team." Criterion: "Compatibility testing shall confirm that the application operates on the defined supported Android and iOS versions." Priority Must.

## Supported versions

| System | Supported | Why |
|---|---|---|
| iOS | 26 or newer | Chosen by Maria Moussallem on 2026-12-26: the version tested on a real iPhone |
| Android | Not decided yet | Android 17 is tested; a test on Android 10 is planned |

Expo SDK 58 itself allows iOS 16.4 and Android 7 or newer. The app may run on those versions, but they are not promised, because they were not tested.

## Tested phones

| Phone | Version | How | Result |
|---|---|---|---|
| iPhone (Maria) | iOS 26 | Expo Go, Azure server, 2026-12-26 | Home, plan and its menu, water reminders, activity and assistant work; also with larger text, VoiceOver in the plan menu, and without a connection |
| Pixel 9 (virtual, on the computer) | Android 17 | Expo Go 58.0.7, Azure server, 2026-12-26 | Works; details below |

Earlier checks on Android phones (FR-003, FR-063, FR-067, FR-068) did not record the Android version.

## Android 17 in detail

- Sign-in by Maria with a demo account; then these pages were opened and shown correctly: Home, meal plan, water reminders, activity, assistant, profile, profile form, progress, restaurants, food log, workouts, dietitians, appointments, body scan, groceries, progress photos.
- Typing: in the assistant and the profile form, the page moves up and the text box and button stay visible above the keyboard.
- The meal and workout sheets open. The back button closes the meal sheet and returns to the page before.
- Step counting is reported as not available, which is right for a virtual phone.
- **Open:** in Body scan, the saved front photo is an empty box. Not yet known if this is Android, the photo itself or the server.

The app code for iOS and Android was also built without errors on 2026-12-26 (`expo export`).

## Limits

- Tested in Expo Go, not as an installed app of its own.
- Android was tested on a virtual phone. Camera, notifications, step counting and saving were not tried there in this test.
- Older iOS versions cannot be tested on a Windows computer.
- Tablets are not supported.

## Status

IT. CV needs the Android 10 test or another decision about the Android versions, an answer about the empty photo, and the owner's approval.
