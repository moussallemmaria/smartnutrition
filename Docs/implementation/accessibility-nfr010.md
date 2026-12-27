# NFR-010 Accessibility

**SRS:** "The system should support accessible text sizing, readable contrast, accessible labels, and screen-reader-compatible controls where supported by the mobile platform." Criterion: "Accessibility inspection shall verify the supported accessibility features." Priority Should.

## Inspection of 2026-12-26

All app screens and components were inspected as source code: 219 `Pressable` buttons, 15 text fields, 5 switches, 10 pop-ups and the colors.

| Topic | Found | Fixed |
|---|---|---|
| Contrast | All main text colors reach at least 4.5 to 1 (WCAG AA). The lightest gray (hints, placeholders) had only 3.2; two older placeholders 2.7; three texts in light green about 2.4, one of them an error message | All now at least 4.5 on white |
| Buttons | 11 buttons were not announced as buttons; three groups of choices when booking and paying did not say which one was selected | Role and selected state added |
| Fields | 4 text fields had no label | Labels added |
| Plan options menu | The whole menu was inside one button, so VoiceOver could not reach its items | Menu and backdrop separated |
| Pop-up sheets | The area outside that closes a sheet is hidden from VoiceOver, and there was no other general way to close it | The VoiceOver close gesture (two-finger Z) now closes them |
| Text size | Never blocked. But Home, the dietitian's Home, Activity and Water reminders did not scroll, so large text could be cut off | They scroll when the phone's text is larger than normal; unchanged at normal size |

## How it was tested

- `src/lib/accessibilityUi.test.js` (7 tests, part of `npm test`) repeats this inspection each time: contrast in both palettes, roles, names, labels, no button inside a button, closing of sheets, text sizing.
- In the web version with fake data: the plan menu opens, each item is a separate button, choosing one works, and touching outside closes it. With text size simulated at 1.6, Activity scrolls.
- iPhone check by Maria on 2026-12-26 (Expo Go, commit `6beff66`) with larger text: Home, Water reminders and Activity scroll to the bottom and every button is fully visible. With VoiceOver, the plan menu is read line by line and the two-finger Z closes it.

## Recheck of the redesigned screens (2026-12-27)

Sarah Hijazi's redesign (merge `420d27a`) changed Home, the assistant, body scan, restaurants, dietitians, nutrition, appointments, profile, the plan choice, and the administrator and clinic pages. The inspection was repeated on all of them as source code: every button has a role and a name, every field has a label, and the new text colors reach 4.5 to 1 on white.

| Found | Fixed |
|---|---|
| The picture headers of body scan, restaurants and dietitians had a fixed height, so large text would be cut off | They grow with the text |
| "Building your plan" was not marked as a running process, was not announced on iPhone, and its spoken label changed every few seconds | Announced once, with a fixed text |
| With large text, "Next visit" in My appointments hid the time | It may use two lines |

Seen on a virtual Android 10 phone with normal and with 1.6 times larger text: Home, body scan, restaurants, dietitians, nutrition, assistant, profile, appointments. The assistant's new menu gives a name to each of its buttons. The administrator and clinic pages, the plan choice and "Building your plan" were only read as code. No screen reader was used in this recheck.

## Limits

- With VoiceOver, only the plan menu was checked on an iPhone, not every page. TalkBack (Android) is not checked.
- The lightest gray reaches about 4.0 on the colored tiles, below 4.5. It is meant for white surfaces.
- The light green used for borders of selected choices and some spinners has a contrast of about 2.4; WCAG recommends 3 for such parts. The selected choice also has a colored background.
- Disabled buttons are faded on purpose; WCAG does not require contrast for them.
- Some single-line texts are shortened with "…" when the text is large.
- The size of touch areas was not measured.

## Status

CV since 2026-12-26, on approval of the owner (Maria Moussallem), with the limits above.
