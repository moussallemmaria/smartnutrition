# FR-060 Dietitian Search and Profiles

**SRS:** The user shall be able to browse and select dietitians. The system shall display dietitian profiles and allow users to select dietitians using relevant information such as specialty, language, price, availability, clinic affiliation, and online/in-person availability. **Acceptance:** the user can view available dietitian information and select a suitable dietitian. Priority: Must.

No EF migration. One companion SQL script, **not applied automatically**: `Scripts/ApplyDietitianPublicNames.sql`.

## Data and access

| Data | Source | Readable by a signed-in user |
|---|---|---|
| Specialty, price + currency, clinic, online / in-person | `Dietitians` | Yes (`dietitians_read`) |
| Languages | `DietitianLanguages` | Yes |
| Open times | `DietitianAvailability` (`Status = Open`) | Yes |
| Clinic name and address | `Clinics` | Yes |
| **Name** | `Users.FullName` | **No** — `users_select` allows only the user's own row |

Only `VerificationStatus = 'Verified'` dietitians are listed.

### Names: `public.dietitian_public_names(uuid[])`

A `SECURITY DEFINER` SQL function with a fixed `search_path` returns `DietitianID` and `FullName` **only** for users whose role is Dietitian and whose dietitian row is Verified. `EXECUTE` is granted to `authenticated` only (revoked from `PUBLIC` and `anon`). It changes no table, policy, or Users row-level security. A function is used instead of a view so the filter cannot be bypassed and callers get no table access.

`PostgresDietitianNameSource` calls it inside a savepoint. Until the script is applied, the call fails with "undefined function", the savepoint is rolled back, names are left empty, and the app shows "Specialty dietitian" instead of a name. Nothing is invented.

## API

Mounted under `/api/account/dietitian-directory` so it coexists with the browse/booking API at `/api/account/dietitians`.

| Method | Path | Purpose |
|---|---|---|
| GET | `/api/account/dietitian-directory` | Search. Query: `specialty` (contains), `language`, `mode` (`Online`/`InPerson`), `clinicId`, `availableWithinDays` (1–60), `maxPrice` + `currency` (same currency only; never converted) |
| GET | `/api/account/dietitian-directory/{id}` | Profile with open times in the next 14 days (max 20); 404 for unverified or unknown |

Results are ordered by soonest open time, then name. The response includes the filter choices that exist among verified dietitians, so the app never offers an empty filter. Regular users only (403 otherwise).

## Selecting a dietitian

"Select this dietitian" saves the choice **on the device** (`src/selectedDietitianStore.js`). It is not stored on the server: `client_assignments_write` lets only the dietitian create an assignment after a booked appointment (FR-062 onward), so a user-created assignment would be refused. Booking will use this selection.

## Mobile

- `/dietitians`: selected dietitian card, filter chips (visit type, availability, specialty, language, clinic), dietitian cards with visit types, languages, clinic, price and next open time, and honest notes (no dietitians yet, no matches, names unavailable).
- `/dietitians/[dietitianId]`: About (specialty, languages, visits, price, clinic and address), open times, Select / Remove selection.
- Entry points: Profile → "Find a dietitian"; the plan's medical-condition banner (FR-039) → "Find a dietitian".

## Current live data

The shared database has no dietitian accounts yet (0 Dietitian users, 0 profiles). The directory shows "No verified dietitians are available yet." until dietitians register and are verified (FR-076 / FR-077).

## Tests

`SmartNutrition.Tests/DietitianDirectoryFr060Tests.cs`: verified-only listing and details, availability counting and ordering, every filter, invalid filters, profile and 404s, missing names, empty directory, SQL script safety. JS: `src/lib/dietitianUi.test.js`.
