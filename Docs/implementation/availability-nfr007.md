# NFR-007 Availability: gaps and plan

**Date:** 2026-12-26. **Status:** M. Started on Maria's request. Nothing is monitored yet.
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
| Restarts | Each upload restarts the app. In the last two, the new version started after about 23 and 41 s |
| Uptime measurement | **None** |
| Alert when the app is down | **None** |

## Plan

| Step | Who | Cost |
|---|---|---|
| 1. Create a free UptimeRobot account and one monitor for `/health`, every 5 minutes, with email alerts | Maria | Free, no bank card |
| 2. Turn on Azure's own Health check for `/health`. Microsoft says an instance that stays unhealthy for one hour is replaced | Maria, or Claude with her yes | Included in the B1 plan |
| 3. Write down uploads as scheduled maintenance, with start and end | Both | Free |
| 4. After one full month, compare the measured uptime with 99% | Both | Free |

Why UptimeRobot: it checks from outside Azure, so it also sees when Azure itself is down. Its free plan is listed with 5-minute checks and 3 months of data. Some blogs say it is for non-commercial use only; this is a university project. Rejected: scheduled GitHub Actions, because checks every 5 minutes (about 8,600 runs a month) would use more than a private repository's free minutes.

## Limits

- With checks every 5 minutes, shorter outages can be missed.
- `/health` does not show a database failure. The SRS excludes external outages, but a wrong database setting on our side would also stay unseen. A second check address that tests the database is possible; it needs a small code change and a new upload.
- Checking the API does not check the phone app itself.

## Status

M until monitoring runs. Then P or IT, and CV after a full measured month, each on the owner's approval. Before that, no uptime figure can be claimed.

## Sources

[UptimeRobot prices](https://uptimerobot.com/pricing/) · [Azure Health check](https://learn.microsoft.com/en-us/azure/app-service/monitor-instances-health-check)
