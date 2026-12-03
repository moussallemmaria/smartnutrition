# User-scoped database access

The user-scoped session and the profile endpoints (FR-002) are implemented in code. They are inactive until `ConnectionStrings:UserConnection` is configured: until then every profile request answers 503, and role lookup stays unavailable. Nothing in this change has been run against the live database.

## Why the owner connection cannot be used

`ApplicationDbContext` uses `ConnectionStrings:DefaultConnection`. That login is `postgres`. It owns the application tables and has `rolbypassrls = true`. Row-level security, including a policy of `UserID = auth.uid()`, does not apply to it. These steps are not a substitute for a restricted login:

- trusting a user id, role, or header from the request
- trusting the JWT `role` claim
- setting an application session variable chosen by this repository
- running `SET ROLE authenticated` on the `postgres` connection

`postgres` can set session values itself, and it bypasses the policies. A successful test on that connection would not show the security boundary.

## Implemented design

`Data/UserScopedDatabase.cs` (`NpgsqlUserDatabase`) follows the same pattern Supabase's own API uses:

1. JwtBearer validates the Supabase access token. The subject claim is the only user id. The `email` claim is also kept, and is used only to create the caller's own `Users` row.
2. A separate connection string, `ConnectionStrings:UserConnection`, logs in as `smartnutrition_api` (`LOGIN NOINHERIT NOBYPASSRLS`, member of `authenticated`). The API refuses to start if that key names `postgres`, `supabase_admin`, or `smartnutrition_trusted`.
3. Each request opens one transaction, runs `SET LOCAL ROLE authenticated`, and sets `request.jwt.claims`, `request.jwt.claim.sub`, and `request.jwt.claim.role` with `set_config(..., true)`.
4. Before any application query, it reads `auth.uid()`, `current_user`, and whether the login has `rolsuper` or `rolbypassrls`. The request is refused unless `auth.uid()` equals the validated subject, `current_user` is `authenticated`, and the login bypasses nothing. This means the installed `auth.uid()` body is checked by the database on every request instead of being assumed.
5. EF Core joins that transaction. Commit or rollback discards the `LOCAL` settings before the connection returns to the pool.
6. `UserScopedApplicationRoleReader` resolves `Users.Role` through this session when it is configured. Otherwise `UnconfiguredApplicationRoleReader` stays registered and denies every request.

Only the server issues SQL on this connection, through EF Core with parameters, so a client cannot change the session settings.

## Profile endpoints

| Method | Path | Purpose |
| --- | --- | --- |
| GET | `/api/profile/options` | Allergy, dietary-preference, and cuisine lists, plus the allowed values for gender, activity level, workout type, goal, and currency |
| GET | `/api/profile` | The caller's profile, or 404 when none exists |
| PUT | `/api/profile` | Create or replace the caller's profile |

- The first save creates the caller's `Users` row. `users_insert` and the `protect_user_role` trigger allow only the caller's own row with role `User`.
- The request has no user id field. The profile key is always the token subject.
- Required fields are the inputs the nutrition assessment needs: full name, date of birth (18+), gender, height, weight, activity level, and goal.
- A goal change on an existing profile writes a `GoalChanges` row (FR-082).
- New medical conditions are stored `Pending` with automatic planning off (FR-039). Existing conditions keep their review status. The response reports `requiresDietitianReview`.
- Food dislikes are stored as custom names until the food catalog is populated.
- Accounts whose stored role is not `User` get 403.

## Enabling it

Follow `Scripts/ProposedUserSessionLogin.sql`, in order, after review:

1. Read `auth.uid()` (read-only).
2. Apply `Scripts/ProposedSupabaseAuthRlsAndStorage.sql`.
3. Create `smartnutrition_api` and grant it `authenticated`.
4. Set its password interactively and store `ConnectionStrings:UserConnection` in User Secrets.
5. Run `dotnet run -- migrate-database` to apply `SeedProfileLookups`.

## Privileged boundary

Payments, role changes, dietitian verification, and feature-usage writes need `smartnutrition_trusted`. That role is not created yet. It is a bypass-RLS login and must not be used for ordinary profile reads or writes. Its connection string key is `ConnectionStrings:TrustedConnection`. The application does not read that key.

## Profile slice acceptance criteria

Covered by code and unit tests; the cross-user behavior still needs a test against the live database with the restricted login:

- missing or invalid tokens are rejected (`[Authorize]` with JwtBearer)
- the profile key is the token subject
- a user can create and read only that profile (RLS plus explicit `UserID` filters)
- a missing profile does not reveal another user's data (404 with no detail)
- another user's id in the body is ignored (the request has no id field)
- database calls are asynchronous and take a cancellation token
- secrets are not written to the response or logs
