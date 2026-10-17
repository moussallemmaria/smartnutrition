# Remaining SmartNutrition database work

This list is the outstanding integration work. It does not add product features. Facts below were checked against the local repository. Live database facts are included only where an earlier read-only check already established them. Those checks were not repeated for this document.

## Verified facts

- The web app is ASP.NET Core MVC on .NET 9. EF Core and Npgsql are 9.0.0.
- `Data/ApplicationDbContext.cs` maps 62 application tables. The model snapshot also has 62 tables.
- Seven EF Core migrations exist. They were previously recorded in `public."__EFMigrationsHistory"`. This document does not re-query that table.
- The live server was previously reported as PostgreSQL 17. The login was `postgres`, with `rolcreaterole = true`, `rolsuper = false`, and `rolbypassrls = true`.
- `ConnectionStrings:DefaultConnection` is an empty string in `appsettings.json`. Development loads the real value from .NET User Secrets. The tested login for that value was `postgres`.
- `Data/ApplicationDbContextFactory.cs` uses an offline design-time connection and throws before a socket opens.
- `Data/DatabaseMigrationRunner.cs` runs only when the process arguments contain `migrate-database`. `Program.cs` returns before the web host starts in that case.
- JWT validation rejects a missing signature, the `none` algorithm, and a `service_role` claim. Application roles come from `public."Users".Role`, not from the token.
- `UnconfiguredApplicationRoleReader` returns `Unavailable` and does not query the database. No controller constructor takes `ApplicationDbContext`.
- `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` has not been executed. `smartnutrition_trusted` has not been created.
- `public."Users"` was previously reported to contain zero rows.

## Assumptions

- Supabase Auth, Storage, `anon`, `authenticated`, and `btree_gist` were reported present. Their definitions were not read again.
- The installed body of `auth.uid()` was not read. It must not be guessed.
- The reported catalog totals of 154 indexes and 385 checks were not reconciled row by row with the model. The model has 95 foreign keys, which matched the reported foreign-key count, 127 named checks, and 90 secondary indexes plus 62 primary keys.

## Outstanding tasks

### 1. Apply the security script

- Depends on the seven migrations already being recorded, and on Auth, Storage, `anon`, `authenticated`, and `btree_gist`.
- Depends on creating `smartnutrition_trusted` once, outside the script transaction, before `BEGIN`.
- Risk: `postgres` bypasses row-level security. Applying the script does not change the .NET connection.
- Risk: `CREATE ROLE` commits on its own. A later transaction failure leaves the role in place. Running the role statement twice fails.
- Acceptance: a later read-only catalog check shows row-level security enabled on all 62 application tables, policies present, and no privilege on `__EFMigrationsHistory` for `smartnutrition_trusted`. That check is not a behavioral test.

### 2. Establish a user-scoped database session

- Depends on task 1 and on reading the installed `auth.uid()` definition.
- Depends on a database login that is not `postgres`, is not `BYPASSRLS`, and cannot set the configuration values `auth.uid()` reads.
- Risk: `SET ROLE authenticated` or a client-supplied session value on the owner connection is not a trustworthy identity.
- Acceptance: a request validated as one user cannot read or write another user's row, and the test uses that non-owner login. Until then, no user-data endpoint is registered.

### 3. Resolve application role from `Users`

- Depends on task 2. The reader must see only the caller's row through `users_select`.
- Risk: using `ApplicationDbContext` would read every role because `postgres` bypasses row-level security.
- Acceptance: `KnownApplicationUser` succeeds only when `Users.Role` is `User`, `Dietitian`, `ClinicAdmin`, or `Admin`, and the source of that value is the database.

### 4. Authenticated profile slice

- Depends on tasks 2 and 3. The table and entity already exist: `UserProfiles.UserID` is the profile key and the user foreign key.
- Risk: an endpoint on `DefaultConnection` could read or write any profile.
- Acceptance: the caller can create and read only the profile whose `UserID` equals the validated token `sub`. A missing profile does not reveal whether another user exists. Cross-user access is denied. This endpoint is not implemented.

### 5. Privileged writes

- Depends on task 1 and a separate User Secrets key, `ConnectionStrings:TrustedConnection`.
- The role is `smartnutrition_trusted` (`NOINHERIT LOGIN BYPASSRLS`). Its password is not set and is not stored.
- Risk: this role bypasses row-level security. Triggers are its only write limits. It is not required for the profile slice.
- Acceptance: ordinary requests never receive this connection. It is used only by an explicit server operation for payments, role changes, dietitian verification, or feature-usage rows.

### 6. Business rules that are still unspecified

These are not implementation tasks until the SRS states a value:

- Numeric Free-tier limits for AI chat, food-photo analysis, and restaurant recommendations.
- A currency code and any conversion rule.
- What happens to the remaining half of a consultation fee, and to a deposit after cancellation or rescheduling.
- The clinic platform-fee amount.
- How long a deleted account is retained.

Age 18 cannot be a stable `CHECK` constraint because `CURRENT_DATE` is volatile. That rule belongs in application validation later, not in a new migration now.
