# NFR-008 Reliability of External Services

**SRS:** "The system shall display an appropriate error or retry state when an external AI, restaurant, payment, fitness, or notification service is unavailable and shall not silently discard confirmed user data." Criterion: "External-service failure tests shall confirm appropriate error handling and preservation of previously confirmed records." Priority Must.

## What happens when a service fails

| Service | What the user sees | What happens to the data |
|---|---|---|
| Nutrition assistant (AI) | A message to try again; the question stays in the box | Earlier conversation kept; the failed question is not stored or counted |
| Food photo (AI) | A message to try again; the photo stays selected | Earlier analyses kept; nothing stored or counted |
| Body scan (AI) | "Unavailable", no estimate saved | Nothing is written; photos and earlier results stay |
| Restaurants | Normal use: the app reads our own database, not the outside service | A failed refresh leaves the saved list as it was |
| Deposits and clinic fees | An error with a retry option (existing, FR-069) | Payment stays Pending and is checked again |
| Premium payment | "The payment service can't be reached right now. Nothing was changed. Try again in a moment." | Nothing saved, or the open payment stays Pending and is checked again |
| Payment email | Nothing to do | The payment is never touched; the email is tried again up to a limit |
| Phone notifications | A warning if water reminders could not be set | Settings stay saved |
| Phone step counter | "Unavailable"; no invented number | Saved steps kept. An outside fitness service (FR-047) is not connected |

## Problems found and fixed on 2026-12-26

1. An unreadable AI answer (for example a maintenance page) ended in a general server error for the assistant and food photo. Now a normal "try again" message.
2. The app waited 25 seconds for the assistant, less than the server (45 by default, 60 at most), and then sent the question again by itself, which could be answered, stored and paid for twice. It now waits 75 seconds and sends once.
3. A payment service failure during Premium checkout or confirmation ended in a general server error, and one unreachable payment stopped the background check of the others.
4. Water reminders reported success when the server was not reached, and the change was later replaced by the old settings without a word. It now says that the change is only on this phone.
5. With the public server, connection errors showed developer instructions and addresses. They now say to check the internet connection and try again.
6. An unreadable answer from the restaurant service during a refresh was not handled.

## Tests

- `ExternalServiceOutages.cs` plays eight failures: offline, timeout, server error, error text, too many requests, maintenance page, cut-off answer and empty answer. The real assistant, food photo, body scan and restaurant code runs against each one (32 tests). The assistant, food photo and restaurant tests also check that earlier records stay.
- `SubscriptionOperationsTests`: payment outage during checkout and confirmation, recovery, and the background check (2 tests).
- `src/lib/externalServicesUi.test.js`: messages, single sending and water reminders (6 tests; some read the source code).
- Results on 2026-12-26: 2642 backend tests passed (tests that need a real database left out). App: 937 of 945 passed; the same 8 older admin, clinic and suspension tests failed as before this work.
- iPhone check by Maria on 2026-12-26 (Expo Go, commit `6beff66`, Azure server, demo account), seen in her screenshots. In airplane mode, Water reminders showed "Saved on this phone only…" and the assistant showed "SmartNutrition could not be reached. Check your internet connection and try again.", with the question still in the box. With a connection, Water reminders saved normally.

## Limits

- Failures of the outside services were played with fake connections. On the phone, only a missing internet connection was tried. The server part has been in Azure since 2026-12-26, 22:05; failures were not caused there on purpose.
- Payments use the simulated provider; no real payment company is connected.
- Water reminder changes made offline are not sent later by themselves; the user is asked to save again.

## Status

CV since 2026-12-26, on approval of the owner (Maria Moussallem), with the limits above.
