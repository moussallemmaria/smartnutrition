# FR-060 — Environment readiness

## Intended verification environment

Prefer the **isolated** Supabase project `oyfkgluxjnflnppkijyb` (same host used for OAuthLab / FR-017 isolated work).

Do **not** point FR-060 development or seeding at the shared project `punnhqbwgvprdjrvtwpf`.

| Environment | Auth | UserConnection | Suitable for FR-060 demo? |
| --- | --- | --- | --- |
| OAuthLab (`AuthOnly=true`) | Isolated auth project | Empty by design | No — auth-only, no user DB |
| Local User Secrets (if aimed at shared) | Shared | May already name `smartnutrition_api.<shared-ref>` | **No** — do not seed or probe shared |
| Isolated Fr017 / future Fr060 isolated JSON | Isolated | Must be set locally after approval | Yes, after steps below |
| In-memory automated fixtures | N/A | N/A | Yes — acceptance coverage without shared DB |

## Why UserConnection returns 503

`NpgsqlUserDatabase` leaves `IsConfigured = false` when `ConnectionStrings:UserConnection` is blank. Every FR-060 request then surfaces as **503** via `UserDatabaseUnavailableException`.

OAuthLab example keeps `UserConnection` empty because that profile is authentication testing only.

## Safe local configuration (approval required)

Do **not** run these automatically:

1. On the **isolated** project only, review and apply `Scripts/ProposedUserSessionLogin.sql` (creates `smartnutrition_api`, no passwords in-repo).
2. Review and apply `Scripts/ProposedSupabaseAuthRlsAndStorage.sql` only with explicit approval.
3. Review and apply `Scripts/ProposedVerifiedDietitianPublicNames.sql` so verified dietitian `FullName` remains visible under restrictive `users_select` RLS without opening the Users table.
4. Store `ConnectionStrings:UserConnection` in User Secrets or a gitignored `appsettings.*.json` aimed **only** at `oyfkgluxjnflnppkijyb`.
5. Seed **fake** verified dietitians only into that isolated database, never into shared/production.

Until those steps are approved and completed, live Regular User device demos stay blocked; automated in-memory API/UI tests remain the verified path.

## Display name under proposed Users RLS

`users_select` allows only the caller’s own Users row (or admin). Joining `Users.FullName` for other dietitians fails closed after that policy is applied.

Secure fix prepared (not applied): `Scripts/ProposedVerifiedDietitianPublicNames.sql` — `SECURITY DEFINER` function returning only `(dietitian_id, full_name)` for `Role = Dietitian` and `VerificationStatus = Verified`. The browse service prefers that projection on Npgsql when present and otherwise falls back to a FullName-only Users query (InMemory / pre-RLS hosts).
