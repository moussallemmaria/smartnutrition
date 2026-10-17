# User-scoped database access

The authenticated profile endpoint is not implemented. A safe session for `auth.uid()` cannot be built or tested from the current connection.

## Blocker

`ApplicationDbContext` uses `ConnectionStrings:DefaultConnection`. That login is `postgres`. It owns the application tables and has `rolbypassrls = true`. Row-level security, including a policy of `UserID = auth.uid()`, does not apply to it. Forcing row-level security would still not make `auth.uid()` equal the validated token subject, because this connection does not go through Supabase's authenticated session.

Supabase sets the database identity used by `auth.uid()` inside the `authenticated` role, from JWT claims installed for that session after the token is verified. The exact function body on this project has not been read. These steps are not a substitute:

- trusting a user id, role, or header from the request
- trusting the JWT `role` claim
- setting an application session variable chosen by this repository
- running `SET ROLE authenticated` on the `postgres` connection

`postgres` can set session values itself, and it bypasses the policies. A successful local test on that connection would not show the security boundary.

## Required design before any user-data endpoint

1. Validate the Supabase access token in the API. The subject claim is the only user id.
2. Open a second connection whose login is not `postgres`, does not have `BYPASSRLS`, and is not `smartnutrition_trusted`.
3. Read `auth.uid()` from the database and use only the settings that function actually reads.
4. Set those values for the current transaction after the API has verified the token. Abort the transaction if the setting fails. Reset the session before the connection returns to the pool.
5. Confirm the non-owner role cannot overwrite those settings.
6. Resolve `Users.Role` through that session. `users_select` already allows a user to read their own role.
7. Only then add the profile endpoint. It may create and read `UserProfiles` where `UserID` equals the validated subject. It must not accept a user id from the body.

`UnconfiguredApplicationRoleReader` stays registered until step 6 exists. `KnownApplicationUser` therefore denies every request. No controller receives `ApplicationDbContext`.

## Privileged boundary

Payments, role changes, dietitian verification, and feature-usage writes need `smartnutrition_trusted`. That role is not created yet. It is a bypass-RLS login and must not be used for ordinary profile reads or writes. Its connection string key is `ConnectionStrings:TrustedConnection`. The application does not read that key.

## Profile slice acceptance criteria

These apply only after the session above is tested with a non-owner login:

- missing or invalid tokens are rejected
- the profile key is the token subject
- a user can create and read only that profile
- a missing profile does not reveal another user's data
- another user's id in the body is ignored
- database calls are asynchronous and take a cancellation token
- secrets are not written to the response or logs
