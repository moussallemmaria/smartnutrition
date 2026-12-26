# NFR-003 AI Processing Feedback

**SRS:** "The system shall display a visible processing state while AI body assessment, food-photo analysis, nutrition assessment, or plan generation is in progress." Criterion: "Testing shall confirm that the processing state is displayed during supported AI operations." Priority Must.

## What each screen shows (checked 2026-12-26)

| Operation | Screen | Shown while it runs | Seen on screen |
|---|---|---|---|
| Body assessment | Body scan | "Analyzing your photos…" or, for the demo, "Running the simulated demonstration…" (**new**) | Yes (demo text) |
| Food photo analysis | Food Log | The photo and "Analyzing your meal…" | Yes |
| Nutrition assessment, first time | Nutrition | "Calculating your nutrition assessment…" | Yes |
| Nutrition assessment, again | Nutrition | "Recalculating from your latest profile…" | Yes |
| Meal plan | Create your meal plan | "Creating your meal plan…" (**new**) | Yes |
| Next adaptive plan | Planning review | "Building your plan…" | Yes |
| AI assistant (not named by the SRS) | Assistant | "Thinking…" | Code and automated test only |

**Gap fixed:** body scan and meal plan creation showed only a small spinner inside the button, with no words. They now use `src/components/ProcessingState.js`, which also tells screen readers.

## How it was tested

- `src/lib/processingStateUi.test.js` (7 tests, part of `npm test`): for every operation above, the state is switched on before the request, off after it, and has a spinner with words. These tests read the source code; they do not draw the screens.
- Seen in the web version of the app (2026-12-26) with a stand-in server that waited 25 seconds and returned fake data. No real AI, no database and no cost. After a failed plan request, the message appeared and the button came back.
- On an iPhone with Expo Go and the API in Azure (2026-12-26): Maria Moussallem was asked to check recalculation, the body scan and plan creation, and reported that all messages were shown. No screenshots were kept.

## Limits

- Not checked with a real screen reader. The food photo and AI assistant messages were not checked on the phone, because they use the paid AI.
- The real AI text for body scan ("Analyzing your photos…") is covered by the automated test only.

## Status

**IT → CV on 2026-12-26, approved by Maria Moussallem (project owner).** Accepted as not checked on a phone: the food photo and AI assistant messages (paid AI). Accepted as not checked at all: a real screen reader.
