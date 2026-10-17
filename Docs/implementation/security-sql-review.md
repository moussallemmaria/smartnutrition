# Review of `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`

The reviewed script is `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`. This review is static. The file has not been executed on PostgreSQL 17 or on Supabase, so none of the behavior below is a live test result.

## Prerequisites

The seven EF Core migrations must already be recorded. The script does not create the 62 application tables.

These objects must already exist. The script does not create them:

- `auth.users` and `auth.uid()`
- roles `anon` and `authenticated`
- `storage.buckets`, `storage.objects`, and `storage.foldername(text)`
- extension `btree_gist`, or permission to create it

`smartnutrition_trusted` must be created before `BEGIN`. On PostgreSQL 17, the creator needs `CREATEROLE` and must already have `BYPASSRLS`, unless the creator is a superuser. The reported `postgres` login has `CREATEROLE` and `BYPASSRLS`, and it is not a superuser. That is sufficient for this project. Do not assume another Supabase role can grant `BYPASSRLS`.

`public."Users"` was reported empty, so the new foreign key to `auth.users(id)` has no existing row to reject. If rows are added before the script runs, every `UserID` must already exist in `auth.users`.

## What the script does

One statement runs outside the transaction:

```sql
CREATE ROLE smartnutrition_trusted NOINHERIT LOGIN BYPASSRLS;
```

PostgreSQL rejects `CREATE ROLE` inside a transaction. The statement has no password. It fails if the role already exists. Skip it on a later run.

`BEGIN` through `COMMIT` then:

- adds `FK_Users_auth_users_id` and two exclusion constraints if they are absent
- creates helper and trigger functions with `search_path = pg_catalog, public, pg_temp`
- grants `authenticated` table DML and execute on the boolean helpers
- grants `smartnutrition_trusted` table DML, then revokes `__EFMigrationsHistory`
- enables row-level security on all 62 application tables without `FORCE ROW LEVEL SECURITY`
- replaces named policies, including private `nutrition-photos` storage policies
- replaces named triggers

There is no `DROP TABLE`, `TRUNCATE`, or data delete.

## Static findings

Ownership checks for ordinary rows use `auth.uid()` or a helper that compares `auth.uid()` with the row owner. Assigned-dietitian access is a separate `SELECT` policy and requires an `Active` row in `ClientAssignments`. Dietitians can read assigned plans, questionnaires, food logs, water logs, and progress. They cannot write those plans, swap rows, water schedules, or questionnaire answers.

`is_trusted_backend()` is true only when `session_user` is `smartnutrition_trusted` and `auth.uid()` is null. A null `auth.uid()` alone is not trusted. `SET ROLE` does not change `session_user`.

Booking inserts require `VerificationStatus = 'Verified'` and `PendingDeposit`. Clients and dietitians cannot change the appointment user, dietitian, price snapshot, or currency. After a row leaves `PendingDeposit`, they cannot change its times or mode. A succeeded deposit must equal half the snapshot in the same currency. No exchange rate is applied.

Clinic creation is admin-only. A clinic manager can update that clinic and can manage availability for dietitians in that clinic. The manager can read clinic appointments. The appointment trigger does not define a clinic-manager status transition, so the script does not grant appointment updates to the manager.

Private photo bytes are limited to the folder owner and an assigned dietitian. Policies do not grant administrators access to those objects. Folder names must be lowercase UUIDs; any other first segment fails closed.

Helper functions that read across row-level security are `SECURITY DEFINER`, schema-qualified, and granted to `authenticated` only as boolean checks. Trigger functions are revoked from `PUBLIC`, `anon`, and `authenticated`, and granted to `smartnutrition_trusted`, so a client cannot call them directly.

No additional defect in this review could be corrected without either executing the script or inventing a business rule.

## Residual risks

- `postgres` owns the tables and has `BYPASSRLS`. The script does not force row-level security, so `DefaultConnection` ignores the policies.
- `smartnutrition_trusted` also bypasses row-level security. The appointment trigger returns before the schedule lock for that login, so it can change a booked time. Other privileged writes still pass through the payment, role, verification, and feature-usage triggers.
- A meal-slot update and its `MealChanges` insert are not atomic. The application must do both in one transaction as the plan owner. The database does not enforce that pair.
- An application admin can read and write profile and media metadata through `is_admin()`. The admin still has no storage policy for photo bytes.
- Policies apply to the `authenticated` role. They do nothing until a session is actually that role and `auth.uid()` is the user validated by the API.

## Repeatability and failure

If the role statement fails, do not continue. If the transaction fails, it rolls back. The role statement has already committed and will remain.

A second run of the whole file fails at `CREATE ROLE`. A second run that starts at `BEGIN` is safe to review as idempotent: constraints are created only when missing, functions are replaced, and policies and triggers are dropped by name and recreated. Default privileges are granted again to the same role.

## Apply later

1. Do not run `dotnet ef database update` or `Scripts/ReviewOnly_IdempotentMigrations.sql`.
2. In the Supabase SQL editor, as `postgres`, run only the `CREATE ROLE` statement when the role is absent.
3. Run from `BEGIN` through `COMMIT`.
4. Do not set a password in the script or the editor. When a privileged writer is built, use `psql` `\password smartnutrition_trusted` and store it only as User Secrets key `ConnectionStrings:TrustedConnection`.

## Verify later

Use catalog reads. Do not treat them as proof that one user cannot see another user's rows.

```sql
SELECT c.relname, c.relrowsecurity, c.relforcerowsecurity
FROM pg_class AS c
JOIN pg_namespace AS n ON n.oid = c.relnamespace
WHERE n.nspname = 'public' AND c.relkind = 'r'
ORDER BY c.relname;

SELECT polrelid::regclass AS table_name, polname
FROM pg_policy
ORDER BY 1, 2;

SELECT proname, prosecdef
FROM pg_proc
WHERE pronamespace = 'public'::regnamespace
ORDER BY proname;
```

Expected static shape: row-level security enabled and not forced on the 62 application tables, policies present, and `is_trusted_backend` not security definer. Behavioral isolation remains unverified until it is tested with a non-owner login.
