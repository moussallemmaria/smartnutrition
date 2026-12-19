# FR-001 – FR-082 implementation status (canonical)

**Baseline:** full FR/NFR inspection of 2026-12-15 on `master` (HEAD `54995a1` plus the uncommitted FR-069/FR-070 work), reconciled against the 53-CV audit of 2026-12-14. Earlier: SRS numbering alignment and the independent FR-001–040 verification.  
**SRS source of truth:** `Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_v0.2_Merged_2026-12-12.docx` (82 FRs, 12 NFRs; checked 2026-12-15). [`srs-numbering-baseline.md`](../requirements/srs-numbering-baseline.md) still names the older Desktop tables and is stale on that point.  
**FR-001–040 evidence matrix:** [`fr-verification-fr001-fr040.md`](fr-verification-fr001-fr040.md) — do not trust older Complete claims without that matrix.  
**Repo SRS `.docx`:** outdated copy; do not use its FR-037+ summary numbering.  
**Related feature docs:** files under `Docs/implementation/`.

**Status meanings**

| Status | Meaning |
|---|---|
| **CV** | Complete and verified — AC satisfied in code and covered by tests that assert those criteria. |
| **IT** | Implemented but insufficiently tested. |
| **P** | Partially implemented — one or more AC or system-level criteria unmet. |
| **M** | Missing. |
| **B** | Blocked by product decision, data, or external dependency. |
| **Out of Scope** | Explicitly removed (not a live FR id). |
| **Pending Approval** | Scripts/code ready; shared/production apply needs approval. |

**Pinned migration (do not change):** `DatabaseMigrationRunner.TargetMigration` = `20261114105432_AddMealCatalogSeed`. Later migrations/scripts for quotas, retention, and FoodLog uniqueness are **not** auto-applied by `migrate-database`.

**Numbering note:** Approved detailed tables: Allergies **FR-037**, Photo Analysis **FR-040**, Confirmation **FR-041**. Ingredient-level Budget Planning is not a live FR id; restaurant budgets remain **FR-028**.

**Approved product decisions (preserve)**

| Topic | Decision |
|---|---|
| FR-004 | 30-day deletion waiting period. Permanent deletion processing **disabled** outside approved isolated hosts. |
| FR-006 | Simulated body-assessment AI provider is intentional (no real composition estimates). |
| Guest | Limited guest experience (landing/auth/intro); no full dietitian booking. |
| FR-023 | Free: **5** AI questions per calendar month. Premium unlimited. |
| FR-024 | Free: **3** Food Photo Analyses per calendar month (`PendingConfirmation` \| `Confirmed`). Premium unlimited. |
| Quotas | No `FeatureUsageEvents`. Restaurant recommendations have no numeric monthly Free cap. |

---

## Executive summary

### Status totals (82 FRs) — updated 2026-12-20 (FR-076 verified, IT → CV)

| Status | Count | FRs |
|---|---:|---|
| **CV** | 61 | FR-005, FR-007–FR-009, FR-011, FR-013–FR-020, FR-022, FR-025–FR-051, FR-053, FR-055–FR-057, FR-059, FR-060, FR-063–FR-076 |
| **IT** | 9 | FR-001, FR-003, FR-012, FR-023, FR-024, FR-058, FR-061, FR-062, FR-082 |
| **P** | 10 | FR-002, FR-004, FR-006, FR-010, FR-021, FR-052, FR-054, FR-078, FR-079, FR-081 |
| **M** | 2 | FR-077, FR-080 |
| **Total** | **82** | 61 + 9 + 10 + 2 = 82; each FR appears exactly once |

*2026-12-19 (FR-076):* FR-076 moved **P → IT**. Application flow, System Administrator review, Verified gate, professional profile and directory label implemented; backend 1,689/1,689 and frontend 673/673 pass; the isolated-database script was applied on owner approval; database-login probes 24/24 and HTTP checks 44/44 pass. Not CV until the iPhone scenario passes ([`independent-dietitian-accounts-fr076.md`](independent-dietitian-accounts-fr076.md)). Totals: CV 60 · IT 10 · P 10 · M 2.

*2026-12-20 (FR-076 verified):* FR-076 moved **IT → CV**. iPhone steps 1–15 passed (owner-confirmed); optional step 16 not performed (covered by automated tests). Backend 1,697/1,697, frontend 680/680, iOS export 2,117 modules, database-login probes 25/25, HTTP 44/44 (run before BR-105; the BR-105 removal behaviour is covered by the backend regression and iPhone steps 12–15). Final read-only database check: Verified, role Dietitian, `ClinicID` NULL; exactly two membership-history entries (add and removal, by the Clinic Administrator); the independent booking unchanged. Totals CV 61 · IT 9 · P 10 · M 2.

*2026-12-19 (FR-076, BR-105):* iPhone steps 1–10 passed. BR-105 (owner-approved) lets independent appointments not block clinic removal; backend 1,697/1,697. FR-076 stays **IT** until steps 11–15 pass.

*2026-12-16 (FR-075 closed by owner acceptance):* FR-075 moved **IT → CV** on the project owner's approval. Totals: CV 60 · IT 9 · P 11 · M 2 (previously CV 59 · IT 10 · P 11 · M 2). **Owner-accepted exception (2026-12-16):** The implementation, database protections, backend, frontend, HTTP integration and the disposable iPhone payment lifecycle have been tested. The January 2027 live billing cycle has **not yet occurred and has not been tested against the actual isolated project**. That verification is deferred to January 2027 and is accepted by the project owner as a post-submission task; it is not passed or completed. The procedure is preserved unchanged in [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md) ("January 2027 verification procedure": first fee generation; 30.00 USD, period 2027-01-01 to 2027-01-31, due 2027-01-10; simulated payment; receipt and payment history; transition and deletion protection on the real fee payment). Separate open issues stay open: payment-history latency (FR-070, NFR-002) and the `TRUNCATE` grants on `Payments` and `Clinics` (deployment blocker).

*2026-12-16 (FR-075 integrated):* FR-075 moved **M → IT**. Implemented and tested end to end up to January 2027: approved rules BR-077–BR-094; schema, transition and deletion protection applied to the isolated project; initial price 30.00 USD from January 2027 (no December fee). Evidence: backend 1,605/1,605, frontend 657/657, API build 0 warnings/0 errors, Android/iOS/Web exports; 38/38 HTTP security checks against the isolated API; data fingerprint unchanged. iPhone checks before January: 21/21 PASS (user-confirmed: Clinic Administrator 7, System Administrator 8, Dietitian 3, Regular User 3). It is not CV because the live January path (first fee, simulated payment, receipt, D1–D6/D12/R5 on a real fee payment) can only run from 2027-01-01. See [`platform-clinic-fee-fr075.md`](platform-clinic-fee-fr075.md).

*2026-12-16 (FR-075 disposable billing test environment):* FR-075 stays **IT**. A real December 2026 fee was exercised end to end on a local, disposable PostgreSQL 17 copy of the isolated schema, not on the isolated project. Evidence: parity gate 1,476 objects with 0 real differences (all 234 functions, 28 triggers, 144 policies); backend services 8/8 through the real trusted and API logins, including the full fee-payment transition, deletion and immutability matrix; HTTP 116/116 through the real API, including the System Administrator routes; iPhone 11/11 (user-confirmed, matched against the request log and database). Backend 1,630/1,630, frontend 657/657. NFR-002 against the isolated project on a stable connection: FR-075 fee endpoints PASS (every call under 2 s, 2 × 30 calls); payment history (FR-070) still exceeds 2 s on 5–12 of 30 calls (separate open issue). The isolated project was unchanged afterwards (price, BillingStartMonth, 0 fees, fingerprints). The test-only guard `Fr075DisposableTestMode` is disabled by default.

*2026-12-16 (FR-074 verified):* FR-074 moved **P → CV** for the approved isolated university-project prototype scope.
- **Implemented:**
  - read-only clinic statistics and financial information for one managed clinic and a selected period (current month by default, earlier months, custom range, all time; `Asia/Beirut` boundaries);
  - appointment counts by status, with "Past Booked — completion not confirmed";
  - distinct clients, and per-dietitian figures with Former marked;
  - booked consultation value, labelled as not collected;
  - deposits received, refunded and being returned by currency, plus counts only for Reversed, Failed and Pending;
  - test-payment notice, and a link to FR-070 Payments.
- **Rules:** approved business rules BR-064 to BR-076 and the clarifications of 2026-12-15. No schema, migration, RLS or configuration change.
- **NFR-002:** the endpoint makes one query, and its data rows are gated on clinic ownership inside the database. Over HTTP against the isolated project: median about 0.9–1.0 s, p95 up to 1.6 s, none of 60 calls over 2 s.
- **Phone:** all 17 iPhone checks passed for the Clinic Admin (user-confirmed 2026-12-16).
- **Final read-only database verification:** passed. Independent SQL matched the endpoint for 11 periods, every listed figure and rule check passed, and the database was unchanged (70 table counts, content hashes, auth sessions).
- **Automated tests:** backend 1,553 / 1,553, frontend 644 / 644.
- **Not claimed as passed on PostgreSQL:**
  - LBP and unexpected-currency separation, refund/failed/reversed/pending amounts and platform-fee exclusion are **NOT VERIFIED** on PostgreSQL, because the isolated database has USD Succeeded deposits only and no fee records. They are covered by automated tests.
  - The platform Admin actor is **NOT TESTED** on the phone.
- FR-070 to FR-073 stay CV. FR-075 stays **M**.
- Totals: CV 59 · IT 9 · P 11 · M 3 (previously CV 58 · IT 9 · P 12 · M 3).
- See [`clinic-statistics-financial-fr074.md`](clinic-statistics-financial-fr074.md).

*2026-12-15 (FR-073 verified):* FR-073 moved **M → CV** for the approved isolated university-project prototype scope.
- **Implemented:** stored appointment ownership with historical attribution; read-only clinic appointments with former dietitians marked; clinic availability management; append-only membership history and availability audit; stored-ownership RLS policies; reschedules keep the original's clinic, attribution, price and deposit; FR-070/FR-071 clinic views read the stored ownership.
- **Database:** the schema was applied to the isolated project `oyfkgluxjnflnppkijyb` only (migration not recorded, pinned target unchanged, shared/production not applied). The rolled-back database verification passed 168 / 168.
- **Phone:** iPhone checks passed for the Clinic Admin, Regular User and Dietitian accounts (user-confirmed).
- **Final read-only database verification:** passed (reschedule ownership, no second charge, simulated Card deposit, former-dietitian appointment and deposit, membership history, availability audit, 29 legacy appointments unchanged and hidden from the clinic).
- **Automated tests:** backend 1,513 / 1,513, frontend 637 / 637. Two earlier FR-063/FR-065 issues found on the phone were fixed with approval and new tests: the appointment lists' query count, and the reschedule list offering the original time.
- **Not claimed as passed:** RLS policy byte-for-byte identity (**NOT VERIFIED**, no snapshot of the applied text) and the platform Admin actor (**NOT TESTED**, no Admin account). The 29 legacy appointments stay Unresolved with NULL `ClinicID` by approved decision; nothing was backfilled.
- FR-070, FR-071 and FR-072 stay CV.
- Totals: CV 58 · IT 9 · P 12 · M 3 (previously CV 57 · IT 9 · P 12 · M 4).
- See [`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md).

*2026-12-15 (FR-073, not applied; superseded by the note above):* FR-073 stays **M**; totals are unchanged (CV 57 · IT 9 · P 12 · M 4). The clinic appointments (read-only) and clinic availability implementation, stored appointment ownership, membership history, availability audit, and the FR-070/FR-071 cross-clinic fixes are written and tested in code: backend 1,475 / 1,475, frontend 637 / 637. Their schema (`Scripts/ApplyAppointmentClinicOwnership.sql`, EF migration `20261215122420_AddAppointmentClinicOwnership`) has **not** been applied to any database, and this API build needs it before it can run. FR-073 moves to IT only after the script is applied with approval and integration has been verified, and to CV only after the manual checks are confirmed. FR-070 and FR-071 stay CV on the condition that their regression and iPhone checks pass after apply ([`clinic-appointments-availability-fr073.md`](clinic-appointments-availability-fr073.md)).

*2026-12-15 (FR-072 verified):* FR-072 moved **IT → CV** for the approved isolated university-project prototype scope. All 10 checks passed. The iPhone checks were user-confirmed: roster view; removal blocked for the demo dietitian with upcoming appointments; search-length validation; successful add of a temporary Verified test dietitian (dashboard count 1 → 2); duplicate prevention; cancelled removal; confirmed removal (count 2 → 1); FR-071 and FR-070 regression. The database checks were database-confirmed: the test account was kept with no clinic and no related records, and the original data was unchanged. The temporary account (Auth user plus one `Users` and one `Dietitians` row) was created with approval, then removed with a guarded cleanup. The final read-only check matched the pre-seed baseline: Auth users 6, and Users, Dietitians, Appointments, Payments, ClientAssignments and Clinics counts and fingerprints. Business rule recorded: removal is blocked while the dietitian has upcoming Booked or PendingDeposit appointments, with no automatic cancellation, refund or reassignment. Limitation kept for later requirements (FR-073/FR-074): after removal, the clinic's views no longer show that dietitian's history. FR-071 stays CV. Totals: CV 57 · IT 9 · P 12 · M 4.

*2026-12-15 (FR-072):* FR-072 moved **M → IT**: the clinic administrator's Dietitians tile now opens the clinic's dietitian roster (name, specialization, visit modes, languages, verification status, upcoming appointment count; no contact details), with add (search among Verified dietitian accounts that belong to no clinic) and remove (after confirmation). Only `Dietitians.ClinicID` changes; no account, appointment, assignment or payment is created, cancelled, moved or deleted. A dietitian with upcoming Booked or PendingDeposit appointments cannot be removed (interim rule; decision pending, see `dietitian-management-within-clinic-fr072.md`). Role and ownership checked on every call (`ClinicDietitianService`); other clinics, unknown and ineligible dietitians answer 404 without saying why; other roles 403; duplicates 409; the dietitian row is locked during add and remove. No schema change. 26 backend and 7 frontend tests; backend 1,421 / 1,421 and frontend 632 / 632 (run 2026-12-15); Android, iOS and Web exports succeed. Not CV until the iPhone checks are confirmed. FR-071 stays CV. Totals: CV 56 · IT 10 · P 12 · M 4.

*2026-12-15 (FR-071 verified):* FR-071 moved **IT → CV** for the approved isolated university-project prototype scope. iPhone checks passed (user-confirmed): clinic administrator dashboard with clinic card and overview counts, no Regular User Today screen; FR-072–FR-075 tiles labelled and not openable; invalid name refused; name edit saved and the original name restored (database check: name, address and manager identical to the pre-test baseline); clients list without contact or health data; FR-070 payments scoped to the clinic; clinic administrator Profile; Dietitian and Regular User Home and Profile unchanged. Backend 1,395 / 1,395, frontend 625 / 625. FR-072–FR-075 unchanged (M, M, P, M). Previous totals: CV 55 · IT 10 · P 12 · M 5 (FR-071 was already counted under IT, so Missing stays 5).

*2026-12-15 (FR-071):* FR-071 moved **M → IT**: clinic administrator dashboard (Home no longer shows the Regular User Today screen to this role), clinic information view and edit, read-only clinic clients list, Profile view, and backend role and ownership checks on every call (other clinics answer 404, other roles 403). No schema change. 31 backend and 14 frontend tests; backend 1,395 / 1,395, frontend 625 / 625; Android, iOS and Web exports succeeded. CV after the iPhone checks in [`clinic-management-fr071.md`](clinic-management-fr071.md). FR-072–FR-075 have labelled dashboard entry points only. Previous totals: CV 55 · IT 9 · P 12 · M 6.

*2026-12-15 (full inspection):* every FR was re-checked against SRS v0.2, the current code, the automated tests (backend 1,364 / 1,364, frontend 611 / 611, both run 2026-12-15), the implementation documents and the recorded manual evidence. Baseline: the audit of 2026-12-14 (CV 53 · IT 9 · P 12 · M 8). Changes:

| FR | Baseline | Now | Reason |
|---|---|---|---|
| FR-069 Payment Methods | P | **CV** | Simulated Card, Whish and OMT flows, processing, verification, status handling, background workers and Expo screens complete; automated tests; iPhone checks with database evidence. Approved scope: the simulated university prototype; real merchant integrations are not implemented and no real money is collected ([`payment-methods-fr069.md`](payment-methods-fr069.md)) |
| FR-070 Payment History and Receipts | M | **CV** | History, details, receipts, role access for Regular User, Dietitian and Clinic Administrator, confirmation email and duplicate prevention; automated tests; iPhone checks for all three roles; one delivered email. Isolated project only; SMTP needs sender credentials ([`payment-history-fr070.md`](payment-history-fr070.md)) |
| FR-074 Clinic Statistics and Financial Information | M | **P** | New evidence, not a correction. The SRS acceptance criterion is "the clinic administrator can access the permitted clinic statistics and financial records". Since FR-070, a clinic administrator can list and open the payment records of their own clinic (deposits on appointments with its dietitians), scoped in the backend (`PaymentHistoryService` clinic filter; `PaymentHistoryTests` clinic-admin and cross-clinic cases) and checked on an iPhone 2026-12-14. Clinic statistics, totals and other financial information do not exist, so FR-074 is Partial, not CV |

All other 79 FRs keep their baseline category. The only code changed since the baseline is FR-069/FR-070 work (payments, the pay and appointment screens, the hold sweeper now also running the payment background work, profile links); every test the baseline cites still exists and the full suites pass. Resulting totals: CV 55 · IT 9 · P 12 · M 6 (without the FR-074 change it would be P 11 · M 7).

**Why this document's earlier totals differed.** Before this audit the table here still showed CV 45 · IT 5 · P 14 · M 18 because the FR-051–FR-066 and FR-076–FR-079 rows had not been updated after the 2026-12-14 audit (for example FR-060, FR-064–FR-066 were listed as Missing though implemented and verified, and FR-058/FR-059/FR-082 as Partial). Those rows are corrected below to the audited categories; they are corrections of this document, not changes to the requirements.

### Complete and verified (61)

FR-005, FR-007, FR-008, FR-009, FR-011, FR-013 (default three / BR-007), FR-014, FR-015, FR-016 (app), FR-017–FR-020, FR-022, FR-025–FR-050, FR-051, FR-053, FR-055, FR-056, FR-057, FR-059, FR-060, FR-063, FR-064, FR-065, FR-066, FR-067, FR-068, FR-069 (simulated prototype scope), FR-070 (isolated prototype scope), FR-071 (isolated prototype scope), FR-072 (isolated prototype scope), FR-073 (isolated prototype scope), FR-074 (isolated prototype scope), FR-075 (owner-accepted; January 2027 live billing verification deferred), FR-076 (isolated prototype scope).

### Implemented but insufficiently tested (9)

FR-001, FR-003, FR-012, FR-023, FR-024, FR-058, FR-061, FR-062, FR-082.

### Partial (10)

FR-002, FR-004, FR-006, FR-010, FR-021, FR-052, FR-054, FR-078, FR-079, FR-081.

### Missing (2)

FR-077, FR-080.

### Earlier status history (dated notes, kept as recorded)

*2026-12-13:* FR-068 moved **M → CV** (30-minute deposit hold, expiry for all users, background sweeper and database protections; companion script `Scripts/ApplyAppointmentHoldTimestamp.sql` applied to the isolated project only, rollback-only PostgreSQL check passed, manual phone verification by the project team 2026-12-13; [`deposit-fr068.md`](deposit-fr068.md)). Deposits remain test settlements; real charging is FR-069. Previous totals: CV 42 · IT 5 · P 14 · M 21.

*2026-12-15 (FR-070):* FR-070 moved **P → CV** for the approved isolated university-project prototype scope: iPhone checks passed for the Regular User, Dietitian and Clinic Administrator; one confirmation email delivered (USJ Outlook classified it as Junk); duplicate prevention confirmed (one `PaymentConfirmationEmails` row, Sent, Attempts 1, unchanged after repeat access). Backend 1,364 / 1,364, frontend 611 / 611. Limitations: the table is applied to the isolated project only, its migration is not recorded and the pinned target is unchanged, the shared/production schema is not changed, trusted-connection query filters (no RLS for ordinary-user reads) remain, and email needs configured SMTP sender credentials ([`payment-history-fr070.md`](payment-history-fr070.md)). Previous totals: CV 44 · IT 5 · P 15 · M 18.

*2026-12-14 (FR-070):* FR-070 moved **M → P**: payment history, details, receipts, role-based access and confirmation email processing implemented and tested; database script applied to the isolated project only, no email provider configured, no phone check yet ([`payment-history-fr070.md`](payment-history-fr070.md)). Previous totals: CV 44 · IT 5 · P 14 · M 19.

*2026-12-14 (scope correction):* FR-069 moved **P → CV**. The approved FR-069 project scope is the simulated university prototype, not real-money payment processing; within that scope the acceptance criteria are met in code, covered by automated tests (1,309 backend, 600 frontend) and verified on an iPhone with database evidence. Real Card/Visa, Whish and OMT merchant integrations are **not implemented** and **no real money can be collected**; these are outside the approved simulated prototype scope (Phase B, `payment-methods-fr069.md`). Scenario I was intentionally skipped; Scenario X was reported passed by the user but has no database evidence (late-payment handling is evidenced by automated tests). Previous totals: CV 43 · IT 5 · P 15 · M 19.

*2026-12-14 (earlier):* FR-069 moved **M → P**: Phase A (simulated provider, isolated environment only) is complete and tested; real Card/Visa, Whish and OMT collection needs a provider that has not been selected. FR-070 stays **M** (Not Implemented).

*2026-12-13:* FR-067 moved **M → CV** (implementation 2026-12-12, automated tests and manual Android verification 2026-12-13; [`dietitian-pricing-fr067.md`](dietitian-pricing-fr067.md)). FR-063 moved **M → CV** the same day, confirmed complete by the project team after the duplicate-protection and deposit-screen correction ([`appointment-booking-idempotency-fr063.md`](appointment-booking-idempotency-fr063.md)). Previous totals: CV 40 · IT 5 · P 14 · M 23. FR-060–FR-062 and FR-064–FR-066 have code from the 2026-12-09 to 2026-12-12 work but were **not re-audited** in this pass, so they stay counted under M.

*2026-12-10:* FR-050 moved **IT → CV** after the device chart pass. Previous totals: CV 39 · IT 6 · P 14 · M 23 (the summary below previously also listed FR-047/FR-048 as Missing, contradicting their CV rows; corrected to match the per-requirement table).

### Blocked / Pending Approval

- BR-008 custom option counts (undefined).  
- FR-010 / FR-021 home-plan budget ranking until real `FoodPrices`/rules.  
- FR-016 durable swap trigger; FR-023/024 UsageLimit SQL on hosts; UserConnection / SeedProfileLookups.  
- FR-073 schema (`Scripts/ApplyAppointmentClinicOwnership.sql`) on the shared and production projects (applied to the isolated project only; the FR-073 API build needs it).
- In-app Premium purchase unspecified.

### Out of Scope (not a live FR id)

Ingredient-level Budget Planning (historical old FR-037). **Current FR-037 is Allergies.**

---

## Per-requirement status (FR-001 – FR-036)

See [`fr-verification-fr001-fr040.md`](fr-verification-fr001-fr040.md) for AC text, files, and tests.

### FR-001 — Register & Sign In — **IT**
`AuthController`, Supabase Auth, sign-in/up UI. *2026-12-10:* automated gaps closed — `AuthJourneyFr001Tests` (6, HTTP + real JwtBearer: register → sign in → own `/api/sync` → sign out → refresh refused → sign in again; per-user isolation; wrong password/duplicate/validation; email confirmation; missing/forged/expired tokens) and `authSession.test.js` (runs real `session.js`: sign-out clears storage before remote revoke, offline sign-out, revoked refresh → sign in, account switch). Remaining: device pass (register, sign out, sign back in). Note: a Supabase access token stays valid until it expires (stateless JWT); sign-out revokes the refresh session and the app deletes the token.

### FR-002 — Profile — **P**
Profile APIs/UI + plan restriction re-apply. Gap: UserConnection/SeedProfileLookups; weak Profile API integration tests.

### FR-003 — Data — **IT**
`GET /api/sync` + force refresh (`56d591d`). Gap: no automated two-device proof.

### FR-004 — Deletion — **P** *(approved hold)*
Request/cancel + 30-day wait; permanent processing off by default.

### FR-005 — Assessment — **CV**
Calculator + assessment service/controller tests.

### FR-006 — AI Assessment — **P** / **B** *(simulated approved)*
Upload/analyze works; **no** body-composition estimates (`SimulatedBodyAssessmentAiProvider`).

### FR-007 — Body Private Assessment — **CV**
`BodyPhotoRetentionTests` + retention API.

### FR-008 — Comparison — **CV**
`BodyAssessmentComparisonTests` (text summaries).

### FR-009 — Review — **CV**
Readiness/recalc + dietitian blocker tests.

### FR-010 — Personal Plan — **P** / **B**
Targets + restrictions in generator; **no** budget/`FoodPrices` ranking.

### FR-011 — Plan Period — **CV**
Periods 3/7/14 + coverage tests.

### FR-012 — Daily Schedule — **IT**
Slots/drink/water target present. Gap: full-day UI AC tests. Occasions = **FR-044**.

### FR-013 — Meal Options — **CV** (default three)
BR-008 custom counts **Blocked**.

### FR-014 — Meal Selection — **CV**
Selection + Plan `FoodLog`; uniqueness/concurrency tests.

### FR-015 — Meal Swapping — **CV**
Restriction-safe new-options. SL budget deferred.

### FR-016 — Free Modification — **CV** (app) / trigger **Pending Approval**

### FR-017 — Subscription — **CV**
HTTP 402 + UI prompt. No in-app purchase.

### FR-018 — Nutrition Assessment Access — **CV**
### FR-019 — Basic Meal Plan Access — **CV**
### FR-020 — Daily Meal Swap — **CV**
### FR-021 — Multiple Meal Swaps — **P**
Multi-swap AC verified; budget filter missing.
### FR-022 — Multi-Day Plan Editing — **CV**
### FR-023 — AI Nutrition Assistant Access — **IT**
Free 5/month when `UsageLimit` seeded; host NULL-limit risk until SQL applied.
### FR-024 — Food Photo Analysis Access — **IT**
Free 3/month when seeded; same host risk; vision provider required.
### FR-025 — Adaptive Meal Plans — **CV**
### FR-026 — Smart Grocery Lists — **CV**
### FR-027 — Restaurant Recommendations — **CV**
### FR-028 — Budget-Based Restaurant Meal Recommendations — **CV**
### FR-029 — Progress Analytics — **CV**
### FR-030 — Weekly Nutrition Report — **CV**
### FR-031 — Favorite Meals — **CV**
### FR-032 — Home Cooking — **CV**
### FR-033 — Grocery — **CV**
### FR-034 — Restaurant Mode — **CV**
### FR-035 — Recommendations — **CV**
### FR-036 — Analysis — **CV**

---

## Per-requirement status (FR-037 – FR-046)

### FR-037 — Allergies — **CV**
Hard exclude in plan, recipes, restaurants. Tests: generator + `PlanRestrictionsFr038To040Tests` + restaurant allergen tests.

### FR-038 — Preferences and Filtering — **CV**
Prefs/dislikes; restaurant Veg/Vegan/Pescatarian when provable.

### FR-039 — Medical Consideration — **CV**
Pending conditions block generate/new-options (`AutomaticPlanningAllowed`).

### FR-040 — Photo Analysis — **CV**
Analyze-only API; items + nutrition; `PendingConfirmation`. **No FoodLog until FR-041.**

### FR-041 — Confirmation — **CV** (complete)
Confirm API + UI writes AI `FoodLog`/`FoodLogItems`, sets `Confirmed`/`FoodLogID`/`ConfirmedAt`, links items. Idempotent; ownership enforced. Hardening: PostgreSQL `FOR UPDATE` + `UX_FoodPhotoAnalyses_FoodLog`; missing/invalid AI grams refused (no `1 g` invent). Docs: `food-photo-confirm-fr041.md`. Tests: confirm suite + `FoodPhotoConfirmConcurrencyPostgresTests` + `foodPhotoUi.test.js`. Companion SQL / migration `20261203210000_AddFoodPhotoAnalysisFoodLogUniqueIndex`; `TargetMigration` unchanged.

### FR-042 — Food Correction — **CV**
Pending analysis item edit (name + grams) via `PUT …/items`; nutrition via catalog per-100g or proportional AI-portion scale; confirm uses corrected rows. Docs: `food-photo-correct-fr042.md`. No schema migration; `TargetMigration` unchanged.
### FR-043 — Tracking — **CV**
`PUT …/slots/{id}/status` sets `MealSlots.Status` Completed/Planned/Skipped; Plan FoodLog reused (no duplicate); consumed analytics count Plan logs only when Completed. Plan UI Mark as completed / Undo. Docs: `meal-tracking-fr043.md`. No migration; `TargetMigration` unchanged.
### FR-044 — Water Tracking — **CV**
Scheduled glasses seeded on plan generate + lazy backfill; `PUT …/days/{dayId}/water/{id}/status` completes/undos with linked `WaterLog`; plan UI Water today. Docs: `water-tracking-fr044.md`. No migration; `TargetMigration` unchanged.
### FR-045 — Target — **CV**
Weight × 35 ml/kg + documented activity extras; persisted on assessment + today/future `PlanDay.WaterTargetMl`; schedule reconcile with FR-044. Docs: `water-target-fr045.md`. No migration; `TargetMigration` unchanged.
### FR-046 — Reminders — **CV**
Local water reminders via `expo-notifications`; prefs on `NotificationPreferences` + schedule payload; Profile → Water reminders. Docs: `water-reminders-fr046.md`. No migration; `TargetMigration` unchanged. Device OS banner not covered by unit tests alone.
### FR-047 — Activity Tracking — **CV**
Phone step sync via `expo-sensors` Pedometer + `ActivityTrackingService` upsert into existing `ActivityLogs` (`ActivityType=Steps`); Profile/Progress → Activity tracking; contributes to existing progress analytics. Docs: `activity-tracking-fr047.md`. No migration; `TargetMigration` unchanged. **Manual iPhone / Expo Go verification 2026-12-04** (Asia/Beirut): real 636 steps saved as Phone/Steps, progress association, upsert without duplicates, disconnect + motion permission deny/restore. Android physical device and FitnessService/HealthKit **not** verified; client was Expo Go, not a custom iOS development build.
### FR-048 — Workout Tracking — **CV**
Manual workouts on existing `ActivityLogs` (`Source=Manual`, types Cardio/Legs/UpperBody/FullBody); create always inserts (multi same-day OK); Profile/Progress → Workout tracking; appears in workout history + progress activity; native date picker (`@react-native-community/datetimepicker`, Expo Go). Docs: `workout-tracking-fr048.md`. No migration; `TargetMigration` unchanged. Distinct from FR-047 Steps. **Manual iPhone / Expo Go verification 2026-12-04:** open screen, Cardio today, persistence, Legs past date, multi same-day, edit without duplicate, delete, progress integration, separation from phone steps, future-date rejection. **Native iOS date picker also physically verified:** day/month/year spinner opens, selection works, display correct, past dates OK, no timezone shift. Invalid workout type **not** manually tested (UI chips only); covered by automated backend tests.
### FR-049 — Progress Tracking — **CV**
Extends FR-029 progress analytics with a shared `tracking` history for Free + Premium (weight, measurements, body/nutrition assessments, steps vs workouts, meal adherence, nutrition intake, water + daily targets); 7/30/90 day windows; Progress screen sections + range chips. Docs: `progress-tracking-fr049.md`. No migration; `TargetMigration` unchanged. **Automated:** backend/frontend suites passed at implementation. **Manual iPhone / Expo Go verification 2026-12-04:** Progress opened; profile weight 50 kg; empty progress-weight/measurement history correct; November body-assessment history with private photos; 636 phone steps separate from 3 workouts; meal adherence; 355 kcal + macros; water 500/2000 ml with historical 1750 ml day targets; 7/30/90 ranges; navigation + refresh without duplicates. Acceptance criterion satisfied.
### FR-050 — Visualization — **CV**
View-based Expo Go charts on Progress Analytics (weight trend, per-measurement bars, steps, workouts, adherence stack, calories/macros, water vs daily targets); uses FR-049 `tracking` + `nutritionByDay`; no new native chart package. Docs: `visualization-fr050.md`. No migration; `TargetMigration` unchanged. **Automated tests pass. Device chart pass completed 2026-12-10** (checklist in `visualization-fr050.md`). Follow-up the same day: every daily chart uses one chronological date axis (one slot per calendar day of the 7/30/90-day window; days without records stay empty gaps), covered by `progressVisualization.test.js`.

---

## Per-requirement status (FR-047 – FR-082)

Audited 2026-12-15 (code, tests, documents and recorded manual evidence; see the change table in the summary).

| ID | Title | Status | Evidence | Remaining / limitations |
|---|---|---|---|---|
| FR-047 | Activity Tracking | CV | `ActivityTrackingServiceTests`; iPhone Expo Go 2026-12-04 (`activity-tracking-fr047.md`) | Android and fitness services not verified |
| FR-048 | Workout Tracking | CV | `WorkoutTrackingServiceTests`; iPhone 2026-12-04 incl. native date picker (`workout-tracking-fr048.md`) | — |
| FR-049 | Progress Tracking | CV | `ProgressAnalyticsServiceTests` (`FR049_…`); iPhone 2026-12-04 (`progress-tracking-fr049.md`) | — |
| FR-050 | Visualization | CV | `progressVisualization.test.js`; device chart pass 2026-12-10 (`visualization-fr050.md`) | — |
| FR-051 | Future Planning | CV | `NextPlanHistory` feeds `MealPlanGenerator`; `NextPlanFr051To053Tests` | Water, steps and weight give explanations and suggestions only; no device check recorded |
| FR-052 | Period Completion | P | Plan-period reminder (`planPeriodReminder.test.js`), Home renew tile, Plan redirects to review | **Intentional deviation (2026-12-08):** the app opens on Home, not on the planning review. Either show the review automatically or amend the SRS; check notification delivery on a device |
| FR-053 | Next-Plan | CV | Core and dynamic questions one at a time; `NextPlanFr051To053Tests`, `adaptivePlanUi.test.js` | No device check recorded |
| FR-054 | Access Rule | P | Server reports `mainAppLocked`; Plan redirects (`mainAppLock.test.js`) | **Intentional deviation:** the main app is not locked; restore the lock or amend the SRS. The "locked" section in `next-plan-cycle-fr051-fr055.md` is stale |
| FR-055 | Next Plan Generation | CV | `AdaptiveMealPlanServiceTests`, `adaptivePlanUi.test.js` | — |
| FR-056 | Review/Modifying | CV | Review & modify card (`describeDayModification`); `mealPlanUi.test.js`; actions from FR-014, FR-015, FR-034 | — |
| FR-057 | Free Day | CV | `PUT …/days/{id}/flexible`; `FreeDayFr057Tests`, `mealPlanUi.test.js` | Drinks on a free day only via food photos. Priority: Should |
| FR-058 | AI Assistant | IT | Ask AI on every tab; `bottomNav.test.js`, `AiAssistantServiceTests`, `NutritionAssistantUpstreamErrorTests` | Provider and host checks as for FR-023 |
| FR-059 | AI Assistant Scope Restriction | CV | `NutritionAssistantScope`; `NutritionAssistantScopeFr059Tests` | Keyword-based classifier |
| FR-060 | Dietitian Search and Profiles | CV | Directory and browse filters; `DietitianDirectoryFr060Tests`, `DietitianBrowseServiceTests`, `dietitianUi.test.js`; used in the Android FR-067 check and the FR-069/FR-070 iPhone bookings | Only Verified dietitians listed; name SQL function status per host not recorded |
| FR-061 | Dietitian Client Management | IT | `DietitianClientManagementServiceTests`, `dietitianClientUi.test.js` (email never returned) | No recorded dietitian-side manual check; apply `ProposedAssignedClientPublicNames.sql`. The FR-070 dietitian phone check covered payments, not client management |
| FR-062 | Dietitian Availability | IT | `DietitianAvailabilityServiceTests`, `AvailabilityEligibilityTests`, `dietitianAvailabilityUi.test.js` | No recorded dietitian-side device check of create, edit and remove |
| FR-063 | Appointment Booking | CV | Booking service incl. duplicate-request and concurrency tests; Android 2026-12-13; iPhone bookings during FR-069/FR-070 (`appointment-booking-idempotency-fr063.md`) | When online methods are enabled the deposit is paid through the FR-069 simulated screens; otherwise the labelled isolated test deposit is offered |
| FR-064 | Appointments | CV | Online and in-person modes; `AppointmentBookingServiceTests` (mode cases), `appointmentBookingUi.test.js`; Android booking check | — |
| FR-065 | Appointment Cancellation and Rescheduling | CV | `AppointmentBookingServiceTests.Fr065`, rollback-only PostgreSQL checks; manual testing confirmed by the project team (`appointment-cancellation-fr065.md`) | `Refunded` is a record only; that document still has stale "not yet run" lines |
| FR-066 | Appointments Notifications | CV | `AppointmentReminderServiceTests`, `appointmentReminders.test.js`; manual testing confirmed by the project team (`appointment-notifications-fr066.md`) | Device-local reminders; that document still says the Android check is to do |
| FR-067 | Dietitian Pricing | CV | Own-price GET/PUT, USD/LBP rules BR-042–BR-049; 35 backend + 11 frontend tests; Android 2026-12-13 (`dietitian-pricing-fr067.md`) | Broad `dietitians_manage` RLS policy |
| FR-068 | Deposit | CV | 50% deposit, 30-minute hold, sweeper, database trigger; isolated SQL applied; rollback-only check; phone check (`deposit-fr068.md`) | Shared project not applied. Since FR-069 the sweeper cycle also runs the payment background work after the sweep; hold rules unchanged |
| FR-069 | Payment Methods | CV | Simulated Card (refused/approved), Whish and OMT, method switching and cancel; server amount and currency; provider verification; workers; Expo screens; automated tests; iPhone checks with database evidence 2026-12-14 (`payment-methods-fr069.md`) | **Approved scope: simulated university prototype.** Real Card/Visa, Whish and OMT merchant integrations not implemented; no real money collected; never collects real card or wallet details (BR-061). Schema on the isolated project only, migrations not recorded, pinned target unchanged, shared/production not applied; trusted-connection query filters instead of RLS for ordinary-user reads |
| FR-070 | Payment History and Receipts | CV | History, details, in-app receipts; backend role scoping (user: own; dietitian: own appointments; clinic administrator: own clinic; others refused; out of view = 404); one confirmation email per verified Succeeded payment; iPhone checks for all three roles; one email delivered (USJ Outlook: Junk); one `PaymentConfirmationEmails` row Sent, Attempts 1, unchanged after repeat access; backend 1,364 / frontend 611 (`payment-history-fr070.md`) | `PaymentConfirmationEmails` on the isolated project only (migration not recorded, pinned target unchanged, shared/production not applied); trusted-connection query filters, no RLS for ordinary-user reads; SMTP needs configured sender credentials (password auth only); iPhone only |
| FR-071 | Clinic Management | CV | Clinic administrator dashboard; clinic information view and edit; read-only clinic clients; Profile view; `api/clinic-admin/clinics` with role and ownership checks (`ClinicManagementService`); `ClinicManagementTests` (31), `clinicAdminUi.test.js` (14); iPhone checks passed 2026-12-15 (user-confirmed; edit and restore checked in the database) (`clinic-management-fr071.md`) | Isolated prototype scope. FR-075 entry point labelled, not built (FR-072, FR-073 and FR-074 now built). Clinics, managers and the ClinicAdmin role are still seeded (FR-077). Tab bar still shows user tabs to this role; no Google-linking section on this Profile |
| FR-072 | Dietitian Management Within Clinic | CV | Clinic dietitian roster, add (Verified dietitians in no clinic) and remove after confirmation; only `Dietitians.ClinicID` changes; removal blocked while upcoming Booked/PendingDeposit appointments exist; `api/clinic-admin/clinics/{id}/dietitians` with role and ownership checks (`ClinicDietitianService`); `ClinicDietitianTests` (26), `clinicAdminUi.test.js` (+7); iPhone checks passed 2026-12-15 (user-confirmed), test account removed and baseline restored (database-confirmed) (`dietitian-management-within-clinic-fr072.md`) | Resolved by FR-073 (2026-12-15): appointments booked with the clinic stay with it after removal, marked as a former dietitian; each add and remove is recorded in the membership history |
| FR-073 | Clinic Appointments and Availability | CV | Stored appointment ownership and attribution, read-only clinic appointments (former dietitians marked), clinic availability management, append-only membership history and availability audit, stored-ownership RLS, reschedule keeps ownership; schema applied to the isolated project; rolled-back database verification 168 / 168; iPhone checks for Clinic Admin, Regular User and Dietitian (user-confirmed); final read-only database verification 2026-12-15; `ClinicAppointmentsTests`, `ClinicAvailabilityTests`, `ClinicOwnershipSchemaTests`, `AppointmentBookingServiceTests.Fr073`/`.ListBatching`/`.RescheduleSlots`, `PaymentHistoryFr073Tests`, `DeletionProfessionalAuditTests`, `clinicAdminUi.test.js` (`clinic-appointments-availability-fr073.md`) | Isolated prototype scope; shared/production not applied, migration not recorded. RLS policy byte-identity **NOT VERIFIED** (no snapshot of the applied text); platform Admin actor **NOT TESTED** (no Admin account). The 29 earlier appointments stay Unresolved (NULL `ClinicID`) by approved decision, with no backfill. In-person address still from the dietitian's current clinic |
| FR-074 | Clinic Statistics and Financial Information | CV | Read-only statistics and financial information for one managed clinic by period (BR-064–BR-076); `api/clinic-admin/clinics/{id}/statistics`, one ownership-gated query (`ClinicStatisticsService`); `ClinicStatisticsTests` (40), `clinicAdminUi.test.js` (+7); isolated PostgreSQL: endpoint = independent SQL for 11 periods, all 60 timed calls under 2 s; iPhone checks passed 2026-12-16 (user-confirmed); final read-only database verification passed, database unchanged (`clinic-statistics-financial-fr074.md`) | Isolated prototype scope. LBP, unexpected currencies, refunds and other non-Succeeded deposits and platform-fee exclusion NOT VERIFIED on PostgreSQL (USD Succeeded data only; automated tests only). On-screen only (no CSV/PDF). The 29 pre-FR-073 appointments are not in any clinic's statistics |
| FR-075 | Platform Clinic Fee | CV | Monthly per-clinic fee (BR-077–BR-094): append-only price schedule, snapshot fee per clinic and month due on the 10th, simulated payment, waiver; `api/clinic-admin/clinics/{id}/platform-fees`, `api/admin/platform-fees`; `PlatformClinicFeeTests` (52), `platformFeeUi.test.js` (13); database protection applied to the isolated project; 38/38 HTTP checks; disposable PG17 environment: parity 0 differences, services 8/8, HTTP 116/116, iPhone 11/11 | iPhone pre-January 21/21 PASS. NFR-002 fee endpoints PASS on the isolated project. CV by owner acceptance 2026-12-16; deferred (not yet performed): live January 2027 fee path (`platform-clinic-fee-fr075.md`) |
| FR-076 | Independent Dietitian Accounts | CV | Register as a Dietitian (Pending application), System Administrator Approve & Verify / reject with reason, Verified independent account (`ClinicID = NULL`), Verified gate on provider tools, own professional profile, "Independent" directory label; `DietitianApplicationTests`, `DietitianApplicationSchemaTests`, `dietitianApplicationUi.test.js` ([`independent-dietitian-accounts-fr076.md`](independent-dietitian-accounts-fr076.md)) | Schema applied to the isolated project 2026-12-19 (owner-approved hash); backend 1,697/1,697, frontend 680/680, iOS export 2,117 modules, database-login probes 25/25, HTTP 44/44 (before BR-105); BR-105 (independent appointments do not block clinic removal) covered by 8 backend tests and iPhone steps 12–15; iPhone steps 1–15 owner-confirmed 2026-12-19; optional step 16 not performed |
| FR-077 | System Administration | M | `Admin` role value only (FR-070 refuses Admin) | The admin module |
| FR-078 | Dietitian Verification | P | Only Verified dietitians shown or bookable; dietitians see their status | Administrator review and decision tool; no code writes `VerificationStatus` |
| FR-079 | Notifications | P | Local water, planning-period and appointment reminders with preferences (FR-046, FR-052, FR-066) | Meal, drink, new-plan and progress notifications; server-side delivery. FR-070 payment emails are confirmations, not FR-079 notifications |
| FR-080 | Progress Photos | M | `DomainRules` constant only | Save, view and compare (Priority: Should) |
| FR-081 | Goal Progress | P | Goal interpretation in Premium Detailed analytics; `ProgressAnalyticsServiceTests` | Free users; history across goal changes |
| FR-082 | Goal Modification | IT | Profile goal change records `GoalChanges`; assessment outdated, then recalculation and new plan; `NutritionAssessmentServiceTests.Goal_change_marks_assessment_outdated` | Test for the `GoalChanges` record; goal-to-plan journey test; device check |

## Non-functional requirements (NFR-001 – NFR-012) — audit of 2026-12-15

Not counted in the 82 FR totals. No NFR is CV: none has been measured or tested against its own criterion. NFR totals: IT 8 · P 2 · M 2 (unchanged categories from 2026-12-14).

| ID | Name | Status | Evidence | Remaining / verification gap |
|---|---|---|---|---|
| NFR-001 | Mobile Platform Compatibility | IT | Expo SDK 58; iOS and Android configured; Android checks (FR-063, FR-067, FR-068) and iPhone Expo Go checks (FR-047–FR-050, FR-069, FR-070); Android, iOS and Web bundle exports 2026-12-14 | Define supported OS versions; compatibility matrix; development build |
| NFR-002 | Performance | IT | Caching, indexes, paged payment history (limit 1–50) | Measured 2026-12-16 against the isolated project: FR-074 statistics and FR-075 fee endpoints under 2 s on every call; payment history (FR-070) median 1.6–1.9 s with 5–12 of 30 calls over 2 s, so the target is not yet met overall |
| NFR-003 | AI Processing Feedback | IT | Loading and processing states on AI screens | No test or recorded device check of those states |
| NFR-004 | Security | P | JWT validation; roles from `Users.Role`; ownership and role checks; clinic administrators now have one scoped function (FR-070 clinic payments) and Admin is refused; payment endpoints rate-limited; callbacks verified; no card or wallet data collected | No admin or clinic-management functions; ordinary-user RLS unverified and not applied to the shared project; the `authenticated` `TRUNCATE` grant on `Payments` is not revoked by any script |
| NFR-005 | Privacy | P | Owner and role scoping; payment reference hidden from professionals; client email never returned; SMTP values and recipients never logged; test-recipient override | Permanent deletion disabled; RLS unverified |
| NFR-006 | Data Integrity | IT | Triggers, unique and exclusion indexes, conditional updates; rollback-only PostgreSQL checks (FR-041, FR-068, FR-069); email claim/mark prevents duplicate sends | Cross-session concurrency on PostgreSQL; shared project not applied |
| NFR-007 | Availability | M | `/health` only | Hosting, monitoring, uptime measurement |
| NFR-008 | Reliability of External Services | IT | AI and photo upstream-error tests; payments answer 503 with Retry-After and keep data; email retries with a maximum attempt count | No end-to-end outage tests on a device; fitness service not integrated |
| NFR-009 | Usability | IT | Labelled primary actions; status labels and receipts in plain language | No usability study |
| NFR-010 | Accessibility | IT | `accessibilityRole` and labels across interactive screens, including the new payment screens; font scaling not disabled | No contrast check or screen-reader test |
| NFR-011 | Scalability | IT | Stateless API; indexes; paged queries | Per-instance rate limits; no load test |
| NFR-012 | Data Backup and Recovery | M | Nothing in the project | Recovery policy and a restore test |

---

## Operational & technical tasks

| Task | Status | Notes |
|---|---|---|
| PR #2 tip `debcf52` | Open — do not merge blindly | Cherry-pick provider quota message/tests; discard obsolete status numbering |
| AI / Food Photo provider credits | External | |
| UserConnection / SeedProfileLookups / RLS | Ops / Pending Approval | |
| Meal swap durable trigger | Pending Approval | FR-016 |
| Free AI/Photo UsageLimit SQL | Pending Approval if needed | FR-023/024 |
| TargetMigration | Locked | `20261114105432_AddMealCatalogSeed` |
| In-app Premium purchase | Blocked / unspecified | |

---

## Product decisions still required

3. BR-008 option counts.  
4. FR-010/021 home budget ranking vs FR-028-only.  
5. FR-006: keep simulated forever or require real composition AI.  
6. Desktop SRS summary/traceability fix + replace outdated repo `.docx`.

---

## Consistency review

| Check | Result |
|---|---|
| FR-001–040 | Independently verified; several demoted from Complete → IT/P |
| FR-037 | Allergies (**CV**) |
| FR-040 | Photo Analysis (**CV** analyze-only) |
| FR-041 | Confirmation (**CV**) — confirm + concurrency/quantity hardening complete |
| FR-023/024 | **IT** until host UsageLimit proven |
| FR-067 | Dietitian Pricing (**CV**) — no migration; existing appointment snapshots preserved; only the isolated Supabase project used |
| FR-069 / FR-070 | **CV** for the approved prototype scope; limitations kept in their rows |
| FR-068 | Deposit (**CV**) — migration `20261213120000_AddAppointmentCreatedAt` + companion SQL applied to the isolated project only (shared project **Pending Approval**); existing appointment and payment records verified unchanged; TargetMigration unchanged |
| Coverage | All 82 FRs listed exactly once (FR-001–FR-046 by section, FR-047–FR-082 in the table); totals 58 + 9 + 12 + 3 = 82 (2026-12-15, after FR-073 verification) |
| TargetMigration / app behavior | Unchanged in docs/verification passes |

---

*End of canonical FR-001–FR-082 status.*
