# NFR-012 Data Backup and Recovery: policy and restore test

**Date:** 2026-12-24. **Status:** CV (M → P → IT → CV on 2026-12-24, owner approval; see sections 12 to 14). Sections 1 to 11 are the proposal and plan as written before the test, except where marked. **The restore test passed; see section 12.**
**SRS:** NFR-012 (Must, applies to Data Storage).

- User level: "Important user records should not be permanently lost because of a system failure."
- System level: "The system shall maintain appropriate backups for eligible application data and shall support restoration according to the project's defined recovery policy."
- Verification criterion: "A controlled recovery test shall demonstrate restoration of eligible backed-up data."

When sections 1 to 11 were written, the work was code reading, Supabase's public documentation and writing. No database, Supabase project or Storage was contacted, and nothing was dumped, restored, installed or created. No application code changed. The existing script, schema, privacy, deletion and database-guard tests still pass (276 of 276, no database); they do not test backup or recovery.

| Part | State before the test (2026-12-24) |
|---|---|
| Recovery policy | Written here, **waiting for Sarah's decision** |
| Backups | **None made by the project.** Whether Supabase makes any depends on the plan, which was not checked |
| Restore test | **Planned (section 9), not run** |

The `.bak` files in the project folder are document backups, not database backups. The FR-075 local copy (2026-12-16) held the table structure only, with no user data, so it is useful experience but not a recovery test.

## 1. What Supabase provides

Read on 2026-12-24 from the official pages listed in section 11.

| Fact | Source |
|---|---|
| Free plan: automatic backups are not included. Supabase recommends regular exports kept outside Supabase | [1], [2] |
| Pro: daily backups kept 7 days. Team: 14 days. Enterprise: up to 30 days | [1] |
| Point-in-time recovery is a paid add-on (Pro and above): worst case about 2 minutes of lost data; it replaces the daily backups | [1] |
| **Photo files are not in database backups.** Restoring an old backup does not bring back a deleted file | [1] |
| Passwords of custom database roles are not in the daily backups | [1] |
| **Deleting a project also deletes its backups, permanently** | [1] |
| The project cannot be used while a dashboard restore runs | [1] |
| Free projects are paused after about a week of low activity and can be restored for up to 1 year | [2], [5] |
| Existing sign-in tokens stop working in a new project unless the signing key is reused, so users sign in again | [6] |

**The project's plan is not known.** Someone with dashboard access must check it (section 10). On the Free plan, the only backups are the ones the team makes. `Deletion/DeletionInventory.cs` says the operator "keeps the dashboard backup schedule"; that is an assumption until the plan is confirmed.

## 2. What needs a backup

| Data | Where | In a database dump? | Proposal |
|---|---|---|---|
| App data: accounts, profiles, plans, logs, progress, appointments, payments | `public` schema | Yes | Back up |
| Table structure, rules, triggers, functions, RLS policies | `public`, `auth`, `storage` schemas | Yes, if those schemas are named | Back up. EF migrations alone are not enough: later changes were applied as SQL scripts |
| Sign-in accounts, including password hashes | `auth.users` and related tables | Only if `auth` is named. The Supabase CLI documents that it leaves out `auth` and `storage` [4] | Back up. Without them users cannot sign in, and `public.Users` refers to them |
| Photo records | `public.MediaFiles`, `storage.objects` | Yes | Back up |
| **Photo files** | Storage bucket `nutrition-photos` | **No** | **Sarah's decision, section 3** |
| Database roles | Server level | No (separate step) | Recreate by name; set new passwords |
| Project settings: sign-in providers, redirect addresses, email settings, API keys | Supabase dashboard | No [3] | Keep a written list of settings, without values |
| Code, migrations, SQL scripts | GitHub | Not applicable | Already kept in Git |

**Secrets, by name only.** They are never written in a backup, this document or Git. The owner keeps them in a password manager and creates new ones after a serious incident:

- `ConnectionStrings:DefaultConnection`, `ConnectionStrings:UserConnection`, `ConnectionStrings:TrustedConnection`
- `Authentication:SupabaseJwt:Signing:Key` (only with the HMAC method)
- `Deletion:Privileged:AuthAdminKey`
- `Deletion:CompletionEmail:Username`, `Deletion:CompletionEmail:Password`
- `NutritionAssistant:ApiKey`, `FoodPhotoAnalysis:ApiKey`

Settings that are not secret but are needed to start again: the rest of the keys in `configuration.md`, and the `EXPO_PUBLIC_*` names in `.env.example`.

## 3. Policy (approved by Sarah on 2026-12-24)

RPO is how much recent data may be lost. RTO is how long recovery may take.

| Item | Proposal for the prototype | Reason |
|---|---|---|
| Frequency | One dump a week while the project is in use, and one before any database change | Fits a small team without hosting |
| RPO | Up to 7 days; up to 24 hours in the presentation week, with a daily dump | Follows directly from the frequency |
| RTO | One working day | **An estimate.** The restore test will measure it |
| Retention | The last 4 dumps, and none older than 30 days | Limits how long deleted data stays in backups |
| Copies | ~~Two encrypted copies in two places~~ One encrypted copy on Maria's laptop (changed 2026-12-24, section 14) | It is outside Supabase, because deleting the project deletes Supabase's own backups |
| Restore test | Once now, then after a major database change | A backup that was never restored is not proven |
| Photo files | **Not backed up; limitation accepted by Sarah** | They are private body and progress images. Copying them adds privacy risk, and no backup tool exists for them yet |

If Sarah wants photos covered, that is separate work: a way to download them, encrypted storage, and a restore test for files. Until then, a lost photo file cannot be recovered.

A paid Supabase plan would give automatic daily backups, but still no photo files and no protection against deleting the project.

## 4. Responsibilities (proposal)

| Task | Who |
|---|---|
| Approve the policy, each restore and every exception | Sarah |
| Make the weekly dump, check it and record it | Sarah or Maria (**to be decided**) |
| Hold the encryption password and the secrets | Sarah, with one agreed second person |
| Confirm after a restore that the app works | Maria and Sarah |

Nothing here runs by itself. A missed week means no backup for that week.

## 5. Backup procedure

*Approved and in use since 2026-12-24 for the isolated project, see section 14.* It was written for the isolated project. The shared project needs its own separate approval.

1. Stop the API, so nothing changes during the dump.
2. Confirm the target: the user name must end in the intended project's reference.
3. Run the inventory script (section 9) on the source and keep its output.
4. Make the dump with `pg_dump` of the same major version as the server (reported as 17; to be confirmed). It only reads. It asks for the password, so the password is not stored in the command.

```powershell
pg_dump --host=<session-pooler-host> --port=5432 --username=postgres.oyfkgluxjnflnppkijyb --dbname=postgres --password --format=custom --no-owner --lock-wait-timeout=5000 --schema=public --schema=auth --schema=storage --file=<private-folder>\sn-isolated-<date>.dump
```

*Steps 2 to 7 are now done by `Scripts/Backup-IsolatedDatabase.ps1`, see section 14.*

5. Run the inventory again. If it differs from step 3, data changed during the dump: repeat.
6. Check the file opens with `pg_restore --list`, and record its SHA-256, size, date and who made it. Record no personal data.
7. Encrypt it, delete the unencrypted file, and delete dumps past the retention limit.

**Port conflict.** The project rule is never to use port 5432. Supabase recommends the direct connection, or the session pooler, for dumps; both use 5432. The allowed port, 6543, is the transaction pooler, which keeps no session state and is not recommended for `pg_dump` [3], [7]. Forcing 6543 could give a failed or unreliable dump. **Proposal:** Sarah approves one exception, for a read-only dump of the isolated project through the session pooler. Without it, step 4 cannot be done safely.

## 6. Recovery procedure

1. **Stop and assess.** Stop the API. Write down what happened and when. Do not delete or overwrite the damaged project.
2. **Get Sarah's approval** for the backup to use and the place to restore it.
3. **Restore into a new, empty database**, never over the damaged one.
4. Check the backup's SHA-256, then decrypt it to a private folder.
5. Prepare the target: same PostgreSQL major version, the needed extensions (`btree_gist`, `pgcrypto` and any other the inventory lists), and the roles.
6. Restore with `pg_restore`, stopping on the first error. For a new **Supabase** project, `auth` and `storage` already exist and Supabase manages them, so follow its own guide [3] for those two schemas. **The test in section 9 does not prove that path.**
7. Run the inventory and compare it with the one saved at backup time.
8. **Apply deletions again** (section 7) before any user gets access.
9. Set up what the dump does not hold: sign-in providers, redirect addresses, email, keys, role passwords, app addresses. Users sign in again.
10. Test sign-in, one user's own data, a refused read of another user's data, and a dietitian's client list. Then reopen.
11. Record the real data loss and recovery time against the RPO and RTO.

## 7. Protection, account deletion and photos

- A dump holds health data, emails and password hashes. It must be encrypted, outside the repository, outside synced or shared folders, and never sent by chat or email.
- `.gitignore` does not list `*.dump` files. Keeping dumps outside the repository is therefore a rule, not something Git enforces.
- **Deleted data stays in older backups** until they expire. With the proposal above that is at most 30 days. Users should be told this if the policy is adopted.
- **Restoring can bring deleted data back.** The app blocks an account only when the *restored* database holds a `Processing` or `Completed` deletion request with that account's fingerprint. A backup made *before* the deletion has no such record, so the account would come back and be usable. The same applies to single deletions, such as a photo record or medical condition.
- **Proposal:** keep a list of completed deletions (fingerprint and date only) apart from the dumps, and apply it after every restore, before reopening. **This does not exist yet.** It matters only once permanent deletion is enabled; today it is disabled and has never run (FR-004, NFR-005).
- After a restore, a photo record can point to a file that no longer exists. The app would list the photo but not show it.

## 8. Known limits

- No backup exists, and the RPO and RTO are not measured.
- Photo files, dashboard settings and secrets are not in a dump.
- Dumps depend on a person remembering them.
- The team works from laptops. A lost or broken laptop loses the backup (accepted, section 14).
- The shared project is not covered by any check in this document.

## 9. Controlled restore test (plan; run on 2026-12-24, see section 12)

**Goal:** show that data from the isolated project can be restored completely into an empty database.

**Place:** a temporary PostgreSQL 17 on Maria's laptop, from the official Windows files, without installing a service, on `127.0.0.1:55432` only. FR-075 used the same setup on 2026-12-16 and removed it. The PostgreSQL 16 service on this laptop must not be touched. Nothing is written to any Supabase project. A second Supabase project was not chosen: it would put a copy of personal data online, and the Free plan allows two active projects [2].

**Steps**

1. Download PostgreSQL 17, check its published SHA-256, start it locally with a password.
2. Create the roles and extensions listed by the source inventory. Do not copy passwords.
3. Run the backup procedure (section 5) once on the isolated project. Note the start and end times.
4. Record that the local database is empty, then restore and note the time:

```powershell
pg_restore --host=127.0.0.1 --port=55432 --username=postgres --dbname=sn_restore_test --password --no-owner --exit-on-error --single-transaction <private-folder>\sn-isolated-<date>.dump
```

5. Run the inventory on the copy and compare the two outputs.
6. Do the behaviour checks below, then clean up.

If the restore stops on an existing `public` schema or a missing role, fix the **local** database, record it and start again from an empty one. Do not skip errors.

**Prepared script:** `Scripts/VerifyNfr012RestoreInventory.sql`. It is read-only and ends in `ROLLBACK`. It prints counts and digests, not personal values. **It has not been run, and its syntax has not been checked against PostgreSQL.**

| Check | Passes when |
|---|---|
| Tables, columns | Same list and definitions |
| Rows, in `public`, `auth` and `storage` | Same count **and** same content digest for every table |
| Constraints, indexes | Same rules, all valid. PostgreSQL may rewrite type casts (seen in FR-075), so those text differences are listed, not failed |
| RLS | Same on/off setting per table, same policies |
| Functions, triggers, sequences | Same definitions, enabled state and values |
| Client permissions | Same for `anon`, `authenticated`, `service_role` |
| Roles, extensions, version | Every difference explained in writing |
| Behaviour: ownership | On the copy, one user reads their own rows and none of another user's (reuse `VerifyNfr004RlsOwnershipIsolated.sql`, rollback-only) |
| Behaviour: rules | On the copy, an invalid row and an orphan row are refused |
| The comparison itself works | Changing one row in the copy makes the comparison fail |
| Time | Total time recorded against the proposed RTO |

**One unexplained difference means the test fails.** Record the raw result either way.

**Not proven by this test:** photo files, restoring into a new Supabase project, sign-in through Supabase Auth on the restored copy, the shared project, and the app running on the copy.

**Cleanup:** stop the temporary server; delete its data folder, the dump and the PostgreSQL files; confirm port 55432 is free. Keep only the inventory outputs and this record.

**Undo:** the isolated project is only read, so there is nothing to undo there. Locally, cleanup is the undo.

## 10. Decisions and approvals asked of Sarah

*Answered on 2026-12-24, see section 12.*

**Decisions**

1. Accept or change the proposed frequency, RPO, RTO and retention (section 3).
2. Photo files: accept that they are not backed up, or ask for separate work.
3. Who makes the weekly backup, and who holds the encryption password.
4. Tell us the Supabase plan of each project (dashboard, organisation billing page).

**Approvals for one restore test**

1. Connect to the isolated project `oyfkgluxjnflnppkijyb` and make one read-only dump of `public`, `auth` and `storage`, plus the read-only inventory before and after it.
2. A one-time exception to use port 5432 (session pooler) for that dump.
3. Keep a temporary copy of the isolated project's personal data, password hashes included, on Maria's laptop during the test, and delete it afterwards.
4. Download and run a temporary PostgreSQL 17 on that laptop.
5. Create a temporary local database, restore into it, and delete it at the end.

**Status.** M is correct today. Recommendation: **M → P** once Sarah approves this policy; IT or CV only after the restore test, by her decision. A policy without a restore test does not meet the criterion.

## 11. Sources (official Supabase pages, read 2026-12-24)

1. Database backups: https://supabase.com/docs/guides/platform/backups
2. Pricing: https://supabase.com/pricing
3. Backup and restore using the CLI: https://supabase.com/docs/guides/platform/migrating-within-supabase/backup-restore
4. CLI `db dump`: https://supabase.com/docs/reference/cli/supabase-db-dump
5. Free project pausing: https://supabase.com/docs/guides/platform/free-project-pausing
6. Migrating Auth users: https://supabase.com/docs/guides/troubleshooting/migrating-auth-users-between-projects
7. Connecting to Postgres: https://supabase.com/docs/guides/database/connecting-to-postgres

Plans, prices and limits can change; check them again before relying on them. The bulk photo download method was not confirmed: the page tried did not load.

## 12. Decisions and restore test (2026-12-24)

**Relayed by Maria: Sarah approved everything asked in section 10.** That covers the policy in section 3, the photo-file limitation, the five approvals for one restore test, and M → P. Still without an answer: who makes the weekly backup, who holds the encryption password, and which Supabase plan each project is on.

**Result: passed.** All 2,823 rows in the 111 tables of the isolated project's `public`, `auth` and `storage` schemas were restored into an empty database, with the same content.

| Fact | Value |
|---|---|
| Source | Isolated project `oyfkgluxjnflnppkijyb`, PostgreSQL 17.11. Only read. The shared project was not contacted |
| Connection | Dump: session pooler, port 5432, once. The two inventories: port 6543 |
| Dump | 812,913 bytes, 89 seconds, SHA-256 `26d5cbdfb03fff614b5730139ced2d62b3c1213592709319bb52f9d8da3d370f` |
| Data steady during the dump | Inventories before and after are identical (3,292 lines) |
| Target | Temporary PostgreSQL 17.12 on Maria's laptop, `127.0.0.1:55432`; the download matched its published SHA-256 |
| Script | `VerifyNfr012RestoreInventory.sql`, SHA-256 `0a43c7e959254513599cb45031ac7e671fa998c1b040193d08ea5066a60d7e16` as run (commit `6831412`; only a comment changed since); tried first on a local sample database |

### Checks on the restored copy

| Check | Result |
|---|---|
| Tables | 111 of 111, none before the restore |
| Rows and content digests | 111 of 111 tables equal: `public` 2,436 rows, `auth` 300, `storage` 87 |
| Columns, constraints, indexes | 856, 510 and 354, all equal |
| Policies, triggers, functions, sequences | 150, 69, 89 and 1, all equal; RLS setting equal on every table |
| Client permissions | 134 table and 19 function entries equal |
| Ownership | On 33 of 33 tables with a `UserID`, one user sees all their own rows and 0 of another user's, and changes 0 of them; an anonymous caller is refused |
| Rules | A valid row is accepted; an invalid amount (23514) and an orphan row (23503) are refused |
| Links | Every `Users` row has its sign-in account (25 accounts, 24 with a password hash); 2 photo records in both tables |
| The comparison can fail | Changing one number in one row of a second copy was detected, on that table only |

### Differences, all explained

- **60 rule texts** (58 constraints, 2 indexes) are written differently by PostgreSQL after a restore. The table rules were compared again as text: only the place of type casts changed and, in one rule, a redundant bracket around `AND` conditions.
- **Extensions:** `pg_stat_statements` and `supabase_vault` were not installed locally. They are Supabase platform parts outside the three schemas. **Any secrets stored in Supabase Vault are not in this backup**; whether there are any was not checked.
- **`postgres` role:** an administrator locally, not on Supabase.
- **Server version:** 17.12 instead of 17.11.

### What went wrong

The first restore stopped at once with `schema "public" already exists`, and nothing was kept. The database was recreated empty, `btree_gist`, `pgcrypto` and `uuid-ossp` were installed, and the restore was repeated with a contents list (`pg_restore --use-list`) that leaves out only the `CREATE SCHEMA public` entry. It then finished without errors. **Section 6, step 6 needs this same step.**

### Time

The restore itself took 2.3 seconds. The whole test, from the PostgreSQL download to the last check, took about 8 minutes. This covers the database only: not setting up a new Supabase project, its settings, or the app. The one-working-day RTO therefore fits, but has not been measured from end to end.

### Cleanup

The temporary server was stopped, and its data, the dump, the outputs, the PostgreSQL files and the download were deleted. Port 55432 is free. The files were deleted normally, not securely wiped. The dump was not encrypted during the few minutes it existed. It held password hashes and, according to a comment in `VerifyNfr004RlsOwnershipIsolated.sql`, the owner's real account.

### Still open

*As of the test. Items 2 and 3 are updated in section 13.*

1. **No backup exists now.** The test dump was deleted as approved. The first real weekly backup, encrypted and in two places, has not been made.
2. **Port 5432 was approved once.** Weekly backups need a standing exception for this one read-only use.
3. The three unanswered questions at the top of this section.
4. Not proven: photo files (not backed up), restoring into a new Supabase project, signing in on the restored copy, the app running on it, and the shared project.
5. The list of completed deletions to apply after a restore (section 7) does not exist. It is needed before permanent deletion is ever enabled.

**Status.** The verification criterion, "a controlled recovery test shall demonstrate restoration of eligible backed-up data", was demonstrated for the isolated project's database. The system-level text also says the system "shall maintain" backups, and none is kept yet. **Recommendation: P → IT now, and CV after the first real encrypted backup is stored.** Both are Sarah's decision.

## 13. Owner decisions after the test (2026-12-24)

Relayed by Maria: Sarah approved everything asked after the test.

- **Status P → IT.**
- **Port 5432:** allowed for the weekly read-only backup of the isolated project only. The rule stays for everything else, and the shared project is not included.
- **Responsibilities:** Maria makes the weekly backup; Sarah keeps the encryption password. *Changed later the same day: both hold it, see section 14.*

**Still without an answer:** where the two encrypted copies are kept, and which Supabase plan each project is on.

**Needed for CV (at that time):** the first real encrypted backup. *Made later the same day, see section 14.*

## 14. First real backup and CV (2026-12-24)

Relayed by Maria, approved by Sarah:

- **One encrypted copy on Maria's laptop only**, instead of two copies in two places. **Accepted risk:** if the laptop is lost or broken, there is no backup until the next one is made.
- PostgreSQL 17 stays on that laptop for the weekly backup.
- **Sarah and Maria both hold the encryption password** (agreed after the first backup), so Maria can make the backup alone. It is shared in person or through a password manager, never by chat or email, and the same password is used every time.
- **IT → CV** once the first backup is made and checked.

### How it is made

`Scripts/Backup-IsolatedDatabase.ps1`, with the API and app closed:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Scripts\Backup-IsolatedDatabase.ps1
```

It accepts only the isolated project, only reads from it, and uses port 5432 for the dump alone. It compares the inventory before and after the dump, encrypts the dump and the inventory (AES-256, GnuPG from Git for Windows), decrypts the dump again to check it, deletes the unencrypted files and adds a line to `backup-log.csv`. The password is typed twice, not shown and not saved. **Without it the backup cannot be opened.** The script lists backups past the limit but deletes nothing.

It was rehearsed first on a throwaway local database: a normal run worked, and a mismatched password, a short password, the shared project and a failed connection each produced no backup.

### First backup

| Fact | Value |
|---|---|
| Made | 2026-12-24 14:02, by Maria, with Sarah typing the password |
| Source | Isolated project; data unchanged during the dump. The shared project was not contacted |
| Content | 111 tables, 2,823 rows, 1,380 entries: the same counts as in the restore test |
| File | `sn-isolated-2026-12-24-1401.dump.gpg`, 188,132 bytes, in a private folder outside the project and outside OneDrive |
| SHA-256 | `e33652f778a1729fb90846cad082a8bdbfec4e9a3695f5d0fa33bb942740ad8e` |
| Checked | Decrypts to exactly the file that was dumped, and `pg_restore` can list it; a wrong password is refused; no unencrypted file is left |

This file was **not itself restored**. The restore test in section 12 used an earlier dump, made the same day with the same `pg_dump` options.

### What CV covers

The database of the isolated prototype: an approved policy, a passed restore test and one kept backup. **Not covered:** photo files (accepted), restoring into a new Supabase project, signing in or running the app on a restored copy, the shared project, and an automatic schedule. The Supabase plan is still unknown. The list of completed deletions (section 7) must exist before permanent deletion is ever enabled.

**Next backup due: 2026-12-31**, or before any database change; daily in the presentation week.
