# SRS numbering baseline (approved)

**Approved:** detailed functional requirement tables in the Desktop SRS are the operational source of truth.

**Desktop (authoritative) file:**  
`C:\Users\DELL\Desktop\fyp\Software_Requirements_Specification_Smart_Nutrition_Premium_Original_Title_Style.docx`  
(~140 KB; LastWrite ~2026-11-26). Not byte-identical to the repo copy.

**Repository copy (outdated):**  
`Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_Premium_Original_Title_Style.docx`  
(~123 KB; LastWrite ~2026-11-21). This is the **previous** SRS used during earlier implementation. **Do not treat its FR-037+ numbering as current.**

## Operational numbering (detailed tables)

- **82** functional requirements: **FR-001** through **FR-082**.
- **FR-001–FR-036:** IDs unchanged from the previous SRS.
- **FR-037 onward** (new detailed tables):

| ID | Title |
|---|---|
| FR-037 | Allergies |
| FR-038 | Preferences and Filtering |
| FR-039 | Medical Consideration |
| FR-040 | Photo Analysis |
| FR-041 | Confirmation |
| FR-042 | Food Correction |
| FR-043 | Tracking |
| FR-044 | Water Tracking |
| FR-045 | Target |
| FR-046 | Reminders |
| FR-047 … FR-081 | Activity Tracking … Goal Progress (exact titles in Desktop detailed tables) |
| FR-082 | Goal Modification (final FR) |

**Removed from the detailed FR sequence:** ingredient-level **Budget Planning** (historical id FR-037 under the old numbering). Restaurant budget meal recommendations remain **FR-028**. Do not reintroduce Budget Planning as a live FR-037.

## Known inconsistency inside the Desktop SRS

The Desktop document’s **Requirements Summary** and **traceability** tables still list **old** numbering in places (for example FR-037 Budget Planning, FR-041 Photo Analysis). Those summary/traceability tables are **stale**.

**Working rule:** ignore summary/traceability IDs when they conflict with the **detailed requirement tables**. Project documentation and code comments follow the detailed tables.

**Required author action (outside this repo pass):** update the Desktop SRS summary and traceability tables to match the detailed sections, then replace the outdated repo `.docx` with that corrected Desktop file. This pass does **not** replace the repo binary with a guessed document (hashes differ; Desktop file may be locked by another process).

## Canonical implementation status

See [`Docs/implementation/fr-status-fr001-fr082.md`](../implementation/fr-status-fr001-fr082.md).

## FR-001–FR-040 verification

Independent AC verification (not numbering-only): [`Docs/implementation/fr-verification-fr001-fr040.md`](../implementation/fr-verification-fr001-fr040.md).
