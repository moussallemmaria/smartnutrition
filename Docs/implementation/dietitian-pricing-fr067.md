# FR-067 Dietitian Pricing

**Status:** **CV** (complete and verified) — implemented 2026-12-12, manual Android verification completed 2026-12-13.

**SRS (v0.2):** The dietitian shall be able to define their consultation price. The system shall allow a dietitian to set their consultation price, with the same price applying to online and in-person consultations unless a future business rule changes this. **Acceptance:** a dietitian can set and update a consultation price and the price is displayed to users. Primary user: Dietitian. Priority: Must.

**Related:** BR-018 (one price for online and in-person), BR-019 / FR-068 (50% deposit), FR-060 (browse shows price), FR-063 (booking), FR-065 (rescheduling keeps the original price).

**Business rules:** the eight approved decisions below are recorded as BR-042–BR-049 in [`Docs/requirements/business-rules-addendum-fr065.md`](../requirements/business-rules-addendum-fr065.md) (not yet in the SRS).

**No EF migration. No SQL script. No new table.** The implementation reuses the existing `Dietitians.ConsultationPrice` (numeric(10,2)) and `Dietitians.ConsultationCurrency` (char(3)) columns and their existing checks (`CK_Dietitians_Price`, `CK_Dietitians_PriceCurrency`, `CK_Dietitians_CurrencyCode`). Database permissions were not changed.

## Approved business decisions (2026-12-12)

| # | Decision | How it is implemented |
|---|---|---|
| 1 | One price per dietitian for both Online and In-Person consultations. | Single price on `Dietitians`; no per-mode price. The response states it applies to both. |
| 2 | Supported currencies USD and LBP. No automatic conversion. | Only `USD` / `LBP` accepted; the selected currency is used for display and for the deposit. |
| 3 | USD: > 0, max 1,000, up to 2 decimals. LBP: > 0, max 100,000,000, whole numbers. Enforced on frontend **and** backend. | `ConsultationPriceRules` (server) and `consultationPriceUi.js` (app), same messages. |
| 4 | Existing appointments keep their original price, currency and deposit (including PendingDeposit). New bookings use the new price. Rescheduling keeps the original price and deposit. | Appointments keep their stored snapshot; booking reads the current price; reschedule uses the original snapshot. |
| 5 | A dietitian can clear their price. Profile stays; no price shown; new bookings blocked until a valid price is set; existing appointments unaffected. | `PUT` with both fields `null` clears; booking refuses "no price configured". |
| 6 | Only the authenticated dietitian edits their own price. Not other dietitians, clinic managers or administrators. Enforced in the backend. | Target is always the caller's own row; no dietitian id in the request; non-Dietitian roles get 403. |
| 7 | Pending dietitians may set a price; it stays hidden and unbookable until Verified. Verification workflow unchanged. | Existing Verified-only gating in browse, profile, directory and booking; pricing never changes `VerificationStatus`. |
| 8 | No price history. Only the current price and currency are stored. | No history table or screen; appointment snapshots preserve historical prices. |

## Backend

| Item | Detail |
|---|---|
| Service | `Professional/DietitianPricingService.cs` (`DietitianPricingService`, `ConsultationPriceRules`) |
| Controller | `Controllers/DietitianPricingController.cs` |
| DTOs | `Models/Professional/DietitianPricingDtos.cs` |
| Registration | `Program.cs` (`AddScoped<DietitianPricingService>()`) |

**API — `api/account/consultation-price`** (authenticated)

| Method | Body | Result |
|---|---|---|
| GET | — | Caller's price, currency, `hasPrice`, 50% deposit preview (same rounding as booking), `appliesToOnline` / `appliesToInPerson`, verification status, `visibleToUsers`, supported currencies. |
| PUT | `{ consultationPrice, consultationCurrency }` | Sets or updates the price. Both `null` clears it. Only one of them present is rejected. |

| Code | Meaning |
|---|---|
| 200 | Current pricing after the read or change. |
| 400 | Validation failure with the specific rule in the title. |
| 401 | Not signed in. |
| 403 | User, ClinicAdmin or Admin account. |
| 404 | Unknown account or no dietitian profile. |
| 503 | User database unavailable. |

Writes go through the user-scoped (RLS) connection and change only `ConsultationPrice` and `ConsultationCurrency`.

**Consistency fixes made for FR-067**
- A zero or negative stored price is treated as "no price" everywhere: browse, directory (including its price filter), the bookable-times list and booking. Previously the bookable-times list accepted 0 while booking rejected it.
- The bookable-times list for a reschedule shows the original appointment's stored price and deposit and no longer depends on the dietitian's current (possibly cleared) price.

## Frontend

| Item | Detail |
|---|---|
| Screen | `src/app/consultation-price/index.js` (route `/consultation-price`) |
| API client | `src/api/consultationPrice.js` |
| Helpers | `src/lib/consultationPriceUi.js` |
| Navigation | Dietitian Home tile "Consultation price"; Profile → Dietitian tools → "Consultation price". Not in the regular-user menu. |
| Wording | Dietitian list shows "Consultation {price}" instead of "From {price}". |

The screen shows the current price and deposit and who can see it, offers USD or LBP, validates the amount, shows a live 50% deposit preview (100 USD → 50.00 USD, 80 USD → 40.00 USD, 100,000 LBP → 50,000 LBP), and supports save, update and clear (with confirmation). It explains that the price covers both consultation types, the 50% deposit, that changes affect new bookings only, and that clearing pauses new bookings.

## Automated tests

| Suite | Result |
|---|---|
| `SmartNutrition.Tests/AppointmentBookingServiceTests.Fr067.cs` | 35 / 35 passed |
| `src/lib/consultationPriceUi.test.js` | 11 / 11 passed |
| Full .NET suite (excluding the live-database `FoodPhotoConfirmConcurrencyPostgres` test) | 1,062 / 1,062 passed (after the FR-063 correction below) |
| Full JS suite (`npm test`) | 549 / 549 passed |
| Android bundle export (`npx expo export --platform android`) | succeeded |

Backend coverage: read / set / update / currency change / clear; User, ClinicAdmin and Admin refused (including the manager of the dietitian's clinic); a dietitian cannot change another dietitian's price; missing account or profile; every validation rule and boundary; only the two price fields change; Booked and PendingDeposit snapshots and the paid deposit unchanged after a price change; new bookings use the new price and a 50% deposit; clearing blocks new bookings but keeps appointments and the profile; rescheduling keeps the original price after a change or a clear; a zero price is never bookable; Pending dietitians can set a price that stays hidden and unbookable until Verified; controller status codes.

Frontend coverage: validation messages, currencies, deposit examples and rounding, save and clear payloads, response handling, the explanatory notes, screen wiring, the API path (no dietitian id), dietitian-only navigation, and the removal of "From".

## Manual verification (Android, isolated environment `oyfkgluxjnflnppkijyb`)

Completed 2026-12-13 by the project team:
- Dietitian account: Home → Consultation price showed the stored price; the price was updated from 55 USD to 80 USD and the screen showed 80 USD.
- Regular user: the dietitian listing showed 80 USD; a new booking used 80 USD with a 40 USD deposit (after the FR-063 correction below).
- The dietitian's isolated test price was then restored to **55 USD**.

Read-only database check after verification (2026-12-13): the dietitian's price is 55.00 USD. All 14 earlier appointments (Booked 7, Cancelled 5, Rescheduled 2) still hold their original 55.00 USD snapshot. The one appointment created during verification (PendingDeposit) holds 80.00 USD and kept that snapshot after the price was restored to 55 USD.

Two problems found during manual testing were resolved:
1. "Your dietitian profile was not found." — the running API process predated the FR-067 code, so the route did not exist; restarting the API fixed it. No code defect in the pricing service.
2. A new booking showed 55 USD / 27.50 USD — an FR-063 duplicate-protection defect. Fixed; see [`appointment-booking-idempotency-fr063.md`](appointment-booking-idempotency-fr063.md).

## Environment and safety

- Only the isolated Supabase project `oyfkgluxjnflnppkijyb` was used. The shared/production project was not accessed or modified.
- No migration, schema change, SQL script or database-setting change.
- Existing appointment price, currency and deposit snapshots were preserved.

## Known limitations

- The deposit uses booking's 2-decimal rounding (matching the database deposit check), so an odd LBP price gives a half-pound deposit (for example 100,001 LBP → 50,000.50 LBP).
- The `dietitians_manage` RLS policy (unchanged) still allows a dietitian, clinic manager or admin to update other Dietitians columns directly through the database. The FR-067 API does not widen this.
