# FR-001 — Register & Sign In

**Status: CV (complete and verified, isolated prototype scope).** Closed 2026-12-22 (IT → CV) after live phone verification.
- **Automated:** `AuthJourneyFr001Tests` (6), `authSession.test.js` (10) and the existing auth and OAuth suites (below).
- **Live phone (2026-12-22, owner-confirmed):** results 1–16 below passed.
- **Not committed:** commits need owner approval.

## Requirement (SRS v0.2 Merged, 2026-12-12)

| Field | Text |
|---|---|
| User-level | "The user shall be able to create an account and log in using a preferred supported authentication method." |
| System-level | "The system shall support account registration and authentication through the authentication methods selected by the user from the available supported options." |
| Primary users | Regular User, Dietitian, Clinic Administrator, System Administrator |
| Priority | Must |
| Acceptance criterion | "A user can create an account, log in successfully, log out, and access their own account data." |
| Use case | UC-01 Account Management; alternative flow: "If authentication information is invalid, the system informs the user and requests correction." |
| Supported methods (SRS 8.5) | Supabase Auth: email/password and Google sign-in, with JWT validation in the API |

**Role scope:** Regular Users register themselves on the sign-up screen. Dietitians register through "Register as a Dietitian" (FR-076); that evidence stays under FR-076. Clinic Administrator and System Administrator accounts are provisioned for their users and do not self-register; they only sign in.

## Implementation

| Part | Files |
|---|---|
| Email sign-up | `src/app/sign-up.js`, `validateSignUp` (`src/validation.js`), `signUp` (`src/api/auth.js`), `POST /api/auth/signup` (`Controllers/AuthController.cs`), `SupabaseAuthService.SignUpAsync` |
| Email sign-in | `src/app/sign-in.js`, `POST /api/auth/signin`, `SignInAsync` (password grant, normalized email); 401 `invalid_credentials`, 403 `email_not_confirmed` (`src/lib/authFailure.js`) |
| Google sign-in | `runOAuthProvider` (`src/lib/oauthClient.js`, PKCE), `src/app/auth/callback.js`, `POST /api/auth/oauth/exchange` (allowed redirect addresses only); availability from `GET /api/auth/oauth/readiness` |
| Session storage, restore and refresh | `src/session.js`: SecureStore on the phone (sessionStorage on web); `loadSession` renews near expiry through `POST /api/auth/refresh` and clears the session if renewal fails; cold start in `src/app/index.js` routes to Home with a session, otherwise Welcome |
| Sign-out | Profile "Sign out" (`src/app/profile/index.js`) → `signOutSession`: clears the local session first, then `POST /api/auth/signout` revokes the refresh token at Supabase |
| Own data only | JWT validation (`Auth/SupabaseJwtAuthenticationExtensions.cs`, `SupabaseAccessTokenValidator`), `[Authorize]`, queries scoped to the signed-in user; `GET /api/sync` returns the token's account |

**Limitation (kept):** after sign-out the app deletes its session and the refresh token is revoked, but an access token already issued stays technically valid until it expires (stateless JWT, up to about an hour).

## Automated evidence (inspected 2026-12-22)

| Suite | What it verifies |
|---|---|
| `SmartNutrition.Tests/AuthJourneyFr001Tests.cs` (6) | Real `AuthController` and `SyncController` behind JwtBearer with the production validator rules; Supabase replaced by an in-memory fake (test HMAC tokens). Register → sign in → own `/api/sync` → sign out → refresh refused → anonymous refused → sign in again; per-user isolation; wrong password, unknown email and duplicate sign-up; sign-up validation before Supabase; email confirmation (202, then 403 until confirmed); missing, forged and expired tokens refused |
| `src/lib/authSession.test.js` (10) | Five behavioural tests on the real `src/session.js` with an in-memory store (sign-out clears storage before the server call; offline sign-out; no server call without a session; revoked refresh returns to sign-in; switching accounts leaves nothing behind); five source checks (Profile sign-out wiring, refresh and revoke functions, OAuth endpoints) |
| Other existing suites | `SupabaseAuthServiceTests`, `SupabaseAccessTokenValidatorTests`; frontend `authSignIn`, `authUi`, `authFailure`, `oauthProviders`, `oauthSecurity`, `oauthCallback`, `oauthLinking`, `oauthAuthScreens`, `oauthPkce` (all registered in `npm test`) |

Not covered automatically: real Supabase calls (revocation, email delivery, JWKS signing), the Google browser round trip, a successful token renewal and cold-start routing. The live results below cover the user-visible parts.

## Live phone verification (2026-12-22, isolated API, owner-confirmed)

| # | Check | Result |
|---|---|---|
| 1 | The Regular User sign-up screen is shown correctly | Passed |
| 2 | A password mismatch is rejected | Passed |
| 3 | A genuinely new Regular User account is registered (authorized test email belonging to a family member; address and password not recorded) | Passed |
| 4 | The confirmation email is delivered | Passed |
| 5 | Opening the confirmation link confirms the email | Passed |
| 6 | The new account signs in | Passed |
| 7 | Profile shows the new account's own identity | Passed |
| 8 | Force-closing and reopening Expo Go restores the same account session | Passed |
| 9 | Sign-out returns to Welcome | Passed |
| 10 | Force-closing and reopening after sign-out stays on Welcome | Passed |
| 11 | Signing in again with the existing university account succeeds | Passed |
| 12 | That account's existing data is still accessible | Passed |
| 13 | An incorrect password is rejected and the user stays signed out | Passed |
| 14 | Google sign-in with an existing Google account succeeds | Passed |
| 15 | Google sign-out succeeds | Passed |
| 16 | Force-closing and reopening after Google sign-out stays on Welcome | Passed |

**Accuracy notes:**
- **Google:** verified with an **existing** Google account; registering a new account through Google was not tested.
- **Signing in again:** item 11 used the existing university account, not the new test account.
- **Accounts:** the new test account was **not deleted** and stays in the isolated Auth project. The existing university account was not modified.
- **Dietitians:** dietitian self-registration evidence is recorded under FR-076 (2026-12-19).
