# NFR-001 Mobile Platform Compatibility

**SRS:** "The application shall support both Android and iOS devices within the versions selected by the development team." Criterion: "Compatibility testing shall confirm that the application operates on the defined supported Android and iOS versions." Priority Must.

## Supported versions

| System | Supported | Why |
|---|---|---|
| iOS | 26 or newer | Chosen by Maria Moussallem on 2026-12-26: the version tested on a real iPhone |
| Android | 10 or newer | Chosen by Maria Moussallem on 2026-12-27: Android 10 and Android 17 are tested on virtual phones |

Expo SDK 58 itself allows iOS 16.4 and Android 7 or newer. The app may run on those versions, but they are not promised, because they were not tested.

## Tested phones

| Phone | Version | How | Result |
|---|---|---|---|
| iPhone (Maria) | iOS 26 | Expo Go, Azure server, 2026-12-26 | Home, plan and its menu, water reminders, activity and assistant work; also with larger text, VoiceOver in the plan menu, and without a connection |
| Pixel 9 (virtual, on the computer) | Android 17 | Expo Go 58.0.7, Azure server, 2026-12-26 | Works; details below |
| Virtual phone (1080 × 1920) | Android 10 | Expo Go 58.0.7, Azure server, 2026-12-27 | Works after four fixes; details below |

Earlier checks on Android phones (FR-003, FR-063, FR-067, FR-068) did not record the Android version.

## Android 17 in detail

- Sign-in by Maria with a demo account; then these pages were opened and shown correctly: Home, meal plan, water reminders, activity, assistant, profile, profile form, progress, restaurants, food log, workouts, dietitians, appointments, body scan, groceries, progress photos.
- Typing: in the assistant and the profile form, the page moves up and the text box and button stay visible above the keyboard.
- The meal and workout sheets open. The back button closes the meal sheet and returns to the page before.
- Step counting is reported as not available, which is right for a virtual phone.
- **Problem found and fixed:** in Body scan, a photo from an iPhone was an empty box. It has 6048 × 8064 pixels, and Android refused to draw it at full size ("trying to draw too large bitmap"). The app now lets Android shrink it first; after the fix the photo is shown. The same setting was added at all six places that show a user's photo (body scan, food photo, progress photos). Only Body scan was looked at again on Android.
- `src/lib/mobileCompatibility.test.js` (part of `npm test`) checks that every such photo has this setting.

## Android 10 in detail (2026-12-27)

- Sign-in by Maria with a demo account; then the same 16 pages as on Android 17 were opened, plus appointment reminders. The meal and workout sheets, the plan menu, typing in the assistant and the profile form, and the back button were tried too.
- **Four problems found and fixed:**

| Problem | Cause | Fix | Checked after the fix |
|---|---|---|---|
| Water reminders never finished loading | Expo Go refuses to create a notification channel | The page always opens, and the reminders are set without the channel | Page opens; 34 water reminders on the phone |
| Appointment reminders said they were scheduled, but none were set | The same refusal | The same | 3 reminders on the phone |
| The keyboard covered the text box in the assistant | Old Android does not make the page smaller for the keyboard | The app moves the page itself | Assistant and profile form |
| Sheets stopped above the bottom of the screen, with the page showing below | The space for the phone's bars was taken off twice | All sheets now use the full screen (`statusBarTranslucent`) | Meal sheet, workout sheet and plan menu |

- A test notification sent without a channel did appear on the phone. A real water or appointment reminder was not waited for.
- The channel refusal also happens on Android 17, so this fix is for every Android phone in Expo Go. Whether an installed app of its own has it too is not known.
- Android 17 was looked at again after the fixes, on the sign-in page only: the page still moves above the keyboard, without extra space.
- `src/lib/mobileCompatibility.test.js` checks all four fixes.

**After Sarah Hijazi's redesign (merge `420d27a`, 2026-12-27):** Home, body scan, restaurants, dietitians, nutrition, assistant, profile, appointments and food log were opened again on Android 10 and shown correctly. The assistant's new menu opens, the back button closes it, and the text box stays above the keyboard. Maria looked at the new screens on her iPhone and reported no problem. The administrator and clinic pages were not opened on Android.

The app code for iOS and Android was also built without errors on 2026-12-26 (`expo export`).

## Limits

- Tested in Expo Go, not as an installed app of its own.
- Android was tested on virtual phones. The camera, step counting and saving were not tried there in this test.
- Android 11 to 16 were not tested themselves, only the versions on both sides.
- Older iOS versions cannot be tested on a Windows computer.
- Tablets are not supported.

## Status

CV, approved by Maria Moussallem on 2026-12-27, with the limits above.
