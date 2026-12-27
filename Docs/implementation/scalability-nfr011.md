# NFR-011 Scalability: load test

**Date:** 2026-12-27. **Status:** CV (IT → CV on 2026-12-27). Maria Moussallem (project owner) approved the workload in section 1 and the status, with the limits in section 6.

The SRS asks: "Load testing shall evaluate the system under the projected project-scale workload." It gives no numbers.

## 1. Projected workload (approved 2026-12-27)

| | Projected for this project | Also tested |
|---|---|---|
| Accounts | 1,000 users, 50 dietitians, 10 clinics | |
| People active at the same moment | 25 | 50 and 100 |

Why 25: if 400 of 1,000 users open the app 3 times a day for 3 minutes, spread over 12 hours, about 5 are active at once. Three times as many in the busiest hour is 15. These are assumptions, not measured use.

An active person opens Home (5 requests) and then does something every 3 to 7 seconds: water, meal choice, workout, Progress, Activity, dietitians, appointments. 5% are dietitians.

## 2. How it was tested

**On this computer only.** The complete API (commit `25e9672`) ran against a throwaway local PostgreSQL 17 with the project's row-level security and synthetic data (50,400 meals, 151,200 meal options, 134,400 water rows, 100,000 water logs). Test sign-ins were signed with a random key made for the test. Azure, Supabase and AI services were not contacted. Everything was deleted afterwards.

It imitated the hosted setup: one processor core (Azure Basic B1 has one), 0.1 s for each trip to the database, and the number of database connections. Supabase lists 15 as the default pool size and 60 as the database maximum for a free project ([compute sizes](https://supabase.com/docs/guides/platform/compute-and-disk)). The isolated project was at 15 too (seen 2026-12-27, before the change in section 5).

Tools: `Scripts/nfr011-load-test/` (`seed.sql`, `latency-proxy.mjs`, `load.mjs`). They refuse other databases and other computers.

## 3. Results

After warm-up, times in milliseconds. "Home" is all 5 requests together.

| Active at once | Database connections | Requests | Failed | Home median | Home p95 | All: median | All: within 2 s |
|---|---|---|---|---|---|---|---|
| 25 | 15 | 215 | 0 | 2,091 | 2,965 | 1,634 | 63.7% |
| 50 | 15 | 374 | 0 | 5,854 | 8,476 | 3,615 | 34.8% |
| 25 | 40 | 232 | 0 | 938 | 1,028 | 862 | 93.5% |
| 50 | 40 | 624 | 0 | 988 | 1,203 | 889 | 93.1% |
| 100 | 40 | 783 | 0 | 3,914 | 5,428 | 2,619 | 42.9% |

New users who all pressed the button at the same moment (40 connections):

| At once | Create an assessment, median | Create a meal plan, median | Failed |
|---|---|---|---|
| 1 | 1,751 | 4,358 | 0 |
| 10 | 1,514 | 4,088 | 0 |
| 20 | 1,592 | 4,355 | 0 |

## 4. What it shows

- **Nothing failed**, also with 100 active people. The app becomes slower, it does not break.
- **The limit is the number of database connections, not the server.** The processor was mostly idle (about 25 seconds of work in runs of about 100 seconds). With 40 connections instead of 15, 50 active people get Home in 1.0 s instead of 5.9 s.
- With 40 connections the projected 25 people, and also 50, are served as fast as a few people. At 100 it becomes slow again.
- Two saves are slow even with few people, because they make many trips one after the other: choosing a meal (2.7 s) and a glass of water (1.8 s). They are most of the requests over 2 s in the rows with 40 connections. Creating a meal plan takes about 4 s and shows a progress message (NFR-003).

The first runs, without warm-up, were slower (50 people, 40 connections: Home median 2.3 s), because opening a database connection takes several trips.

## 5. Changes

1. **Done 2026-12-27, approved by Maria Moussallem:** pool size of the isolated project raised from 15 to 40 (Supabase dashboard, Database settings), free and without code. The page still showed 40 after a reload. The setting counts per database login, and the database allows 60 in total: the main login can use 40, and the second login used 3 in the tests. If the total ever runs out, lower it. Afterwards Maria confirmed that Home opens on her iPhone; the log shows one first load of 4.1 s (1.8 s was logged on 2026-12-26), one value only and the cause was not looked into. The hosted app was not load tested afterwards. To undo: set it back to 15.
2. **Proposed, not made:** fewer trips when choosing a meal and saving water, as already done for Home.

## 6. Limits

- A computer at home is not Azure: its processor is faster than a B1 core, and the network had no disturbances.
- Short runs (25 to 30 seconds per step), one run per row.
- Sign-in, photos, payments, restaurants and AI were not part of the load. Sign-in is limited to 10 requests per window per address on purpose.
- The hosted server was not loaded on purpose: it is being measured for availability (NFR-007).
- Some locks and request limits are kept per server, so running several servers needs a check first.
