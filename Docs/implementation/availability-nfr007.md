# NFR-007 Availability: gaps and plan

**Date:** 2026-12-26. **Status:** P. Started on Maria's request. **Monitoring runs since 2026-12-26, about 20:54 (Lebanon time).**
**SRS:** NFR-007 (Should, Whole System).

- User level: "Users should be able to access the application when required."
- System level: "The system shall target at least 99% monthly availability excluding scheduled maintenance and external service outages."
- Verification criterion: "Availability monitoring shall measure service uptime against the defined target."

99% of a 30-day month allows **7.2 hours** of downtime.

## What exists

| Part | State |
|---|---|
| Hosting | API in Azure since 2026-12-26, "Always On" set ([`hosting-setup-tokyo.md`](hosting-setup-tokyo.md)) |
| Check address | `/health`: public, no secrets. Shows that the API answers, not that the database works |
| Restarts | Each upload restarts the app. In the last three, the new version started after about 23, 41 and 35 s |
| Uptime measurement | UptimeRobot, free plan: `/health` every 5 minutes, from North America. First check: up, 637 ms |
| Alert when the app is down | Email to Maria, without delay. Not tested yet |

## Plan

| Step | Who | Cost |
|---|---|---|
| 1. **Done 2026-12-26.** Free UptimeRobot account and one monitor for `/health`, every 5 minutes, with email alerts | Maria | Free, no bank card |
| 2. **Done 2026-12-26.** Azure's own Health check for `/health`, threshold 10 minutes; Azure showed the instance as "Healthy". Microsoft says an instance that stays unhealthy for one hour is replaced | Claude, with Maria's yes | Included in the B1 plan |
| 3. Write down uploads as scheduled maintenance, with start and end | Both | Free |
| 4. After one full month (from 2027-01-26), compare the measured uptime with 99% | Both | Free |

Why UptimeRobot: it checks from outside Azure, so it also sees when Azure itself is down. Its free plan is listed with 5-minute checks and 3 months of data. Its terms allow any use. Rejected: scheduled GitHub Actions, because checks every 5 minutes (about 8,600 runs a month) would use more than a private repository's free minutes.

## Scheduled maintenance

Every upload and every setting that restarts the app is written here.

| Date (Lebanon time) | What | Seen from outside |
|---|---|---|
| 2026-12-26, 21:12 | Health check turned on; Azure restarts the app | No failed answer in 95 s of checks about every 2 s; UptimeRobot: no incident |
| 2026-12-26, 22:04 to 22:05 | New version uploaded (NFR-008); Azure restarts the app | No failed answer in checks about every 2 s; the slowest took 4.3 s |
| 2026-12-26, 23:45 to 23:46 | New version uploaded (faster Home); Azure restarts the app | No failed answer during the restart; the slowest took 7.5 s, with a large download on the same connection. Three minutes later (23:49:34) 1 of 194 checks got no answer in 20 s, at the moment that download was stopped; the cause is not proven. UptimeRobot: no incident |
| 2026-12-27, 13:21 to 13:23 | New version uploaded (Sarah's FR-023/FR-024 changes and the merge); Azure restarts the app | **About 50 s without an answer** (13:22:13 to 13:23:02, 5 checks failed), then normal. The Azure log shows the old copy of the app ended with a crash ("Segmentation fault"); the cause is not proven. UptimeRobot not looked at: signed out |

## Limits

- The 100% that UptimeRobot shows at the start only covers the time since monitoring began. It is not a monthly result.
- `/health` refuses HEAD requests (405) and answers GET (200). The monitor reports "up", so this does not disturb it now.
- With checks every 5 minutes, shorter outages can be missed.
- `/health` does not show a database failure. The SRS excludes external outages, but a wrong database setting on our side would also stay unseen. A second check address that tests the database is possible; it needs a small code change and a new upload.
- Checking the API does not check the phone app itself.

## Status

**M → P on 2026-12-26, approved by Maria Moussallem (project owner),** because monitoring runs. CV needs a full measured month and the owner's approval. Before that, no monthly uptime figure can be claimed.

## Sources

[UptimeRobot prices](https://uptimerobot.com/pricing/) · [Azure Health check](https://learn.microsoft.com/en-us/azure/app-service/monitor-instances-health-check)
