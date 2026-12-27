# NFR-009 Usability: user study

**Prepared:** 2026-12-27. **Status:** IT, unchanged. **No session has been held, so there are no results.** *2026-12-27:* Maria Moussallem decided to leave NFR-009 at IT, because no outside participants are available. She reports that she and Sarah Hijazi tested the app themselves; as its developers they are not representative users, so this is not counted as the study. The plan below stays ready as future work.

The SRS asks: "Usability testing shall confirm that representative users can complete the primary flows without requiring technical knowledge." It names these actions: Generate, Select, Complete, Swap, Edit, Confirm, Track.

Print-ready sheets: `usability-nfr009-sheets.html` (open in a browser and print).

## 1. Who

- About 5 adults (18 or older) who did not work on the project and have not used the app. Five is a small group: it finds common problems, it does not prove a percentage for all users.
- Mixed ages if possible, and at least 2 people who do not study or work in computing.
- One person at a time, 20 to 25 minutes (estimate; the practice run will show it).

## 2. Before the sessions

1. The study leader makes one new Free test account per person, plus one for a practice run. Accounts are new because tasks 1 to 3 need an empty profile. Do not write passwords in this repository.
2. At least one dietitian needs one free visit time per person, plus one for the practice run (task 10).
3. Phone: any phone that already runs the app. The computer with Expo must be on and on the same Wi-Fi.
4. **Do the practice run first**, with the practice account. The tasks were written from the app's code and screens; they have not been tried from start to end on a new account.
5. Sign in on the phone before the person arrives. Registration and sign-in are therefore not part of this study.

## 3. Privacy

- Take part freely, stop at any time. The person agrees before starting.
- No names, photos, sound or video. Sheets use the codes P1 to P5.
- Only the made-up facts on the task card go into the app. This is a demo server.

## 4. Tasks

Facts for the person: Name: Sam Test · Born: 15 May 1998 · Gender: your choice · Height: 175 cm · Weight: 80 kg · Moves: 3 to 5 days a week · Goal: lose weight · Allergies, diet and medical conditions: none · Everything else: your choice.

| # | What the person reads | Done when | SRS action |
|---|---|---|---|
| 1 | Set up your profile. Use the facts on this card. | The app says the profile is saved | Edit / Save |
| 2 | Find out how many calories you need each day. Say the number out loud. | They read the daily calorie number from the result | Generate |
| 3 | Get a meal plan for the coming days. | A plan with meals is on the screen | Generate |
| 4 | Choose what you will eat for lunch today. | Today's lunch shows the chosen meal | Select |
| 5 | You don't like the dinner ideas for today. Get different ones. | New dinner options are shown | Swap |
| 6 | You have eaten your lunch. Tell the app. | Today's lunch is marked as eaten | Complete |
| 7 | You did cardio training for 30 minutes today. Save this workout. | The workout is in the list of workouts | Track |
| 8 | You weighed yourself: you are now 79 kg. Update it. | The profile shows 79 kg | Edit |
| 9 | Make a shopping list for your meals. | A list with foods is on the screen | Generate |
| 10 | Book a visit with a dietitian. The payment is only a test: no real money. | The visit is shown as confirmed | Confirm |

## 5. Scoring

- **Alone**: done without help. **Hint**: done after one hint. **Not done**: stopped, needed more help, or more than 4 minutes (task 1: 8 minutes).
- If a task is not done, the leader finishes it so that the next one can start. It still counts as not done.
- If something outside the app fails (Wi-Fi, server), write "technical" and repeat the task. Do not count it as a user mistake.

**Proposed pass rule, fixed before the first session (the SRS gives no number):**

1. With 5 people, each task is done alone by at least 4 of them (with another number: at least 80%).
2. Each of the five statements has an average of at least 4 out of 5.

If a task fails the rule, note why, fix the screen, and repeat that task with new people. Do not change the rule after seeing the results.

## 6. Statements (1 = no, not at all; 5 = yes, completely)

1. The app was easy to use.
2. I understood the words and the buttons.
3. I always knew what to do next.
4. I could use it without help from another person.
5. I understood the numbers and the results.

Two open questions: What was the hardest part? What would you change?

These are the project's own statements, not a standard questionnaire such as SUS.

## 7. Results

| Task | P1 | P2 | P3 | P4 | P5 | Alone |
|---|---|---|---|---|---|---|
| 1 Fill in the profile | | | | | | |
| 2 See the daily calories | | | | | | |
| 3 Get a meal plan | | | | | | |
| 4 Choose a lunch | | | | | | |
| 5 Get other dinner ideas | | | | | | |
| 6 Mark lunch as eaten | | | | | | |
| 7 Save a workout | | | | | | |
| 8 Change the weight | | | | | | |
| 9 Make a shopping list | | | | | | |
| 10 Book a dietitian | | | | | | |

| Statement | P1 | P2 | P3 | P4 | P5 | Average |
|---|---|---|---|---|---|---|
| 1 | | | | | | |
| 2 | | | | | | |
| 3 | | | | | | |
| 4 | | | | | | |
| 5 | | | | | | |

Fill in only from completed sheets. CV needs these results and the owner's approval.
