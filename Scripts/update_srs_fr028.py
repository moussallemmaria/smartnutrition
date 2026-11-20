"""Project scope revision: rewrite FR-028 and remove FR-037 from the SRS DOCX."""
from __future__ import annotations

from docx import Document
from docx.oxml.ns import qn
from docx.text.paragraph import Paragraph

PATH = r"Docs/requirements/Software_Requirements_Specification_Smart_Nutrition_Premium_Original_Title_Style.docx"

FR028_CELLS = {
    "Requirement ID": "FR-028",
    "Title": "Budget-Based Restaurant Meal Recommendations",
    "User-Level Requirement": (
        "The user shall be able to receive restaurant dish recommendations that match their "
        "available food budget and nutritional plan, choosing either one meal within the full "
        "daily budget or a combination of multiple restaurant meals whose combined prices do "
        "not exceed that budget, with advanced nutritional ranking available through Premium."
    ),
    "System-Level Requirement": (
        "The system shall recommend restaurant dishes from available menus using the user's "
        "profile budget and currency, meal plan categories where reliable category information "
        "exists, dietary preferences, nutritional goals, allergies, and food dislikes. Free "
        "users receive basic budget-compatible one-meal and multiple-meal recommendations. "
        "Premium users receive advanced nutritional ranking of affordable dishes and "
        "combinations. The system shall use actual menu prices only, never invent prices or "
        "exchange rates, never treat missing prices as zero, and never recommend a dish or "
        "combination above the user's daily budget."
    ),
    "Primary User(s)": "Regular User",
    "Priority": "Must",
    "Acceptance Criteria": (
        "A Free user receives basic one-meal and multiple-meal restaurant recommendations "
        "within their daily budget using recorded menu prices and applicable restrictions. "
        "A Premium user receives the same budget-valid results with advanced nutritional "
        "ranking and explanations. Combinations never exceed the daily budget; currency "
        "comparisons require an exact match; unavailable prices or nutrition are stated "
        "explicitly."
    ),
}

SCOPE_NOTE = (
    "Project scope revision (current prototype): FR-037 Budget Planning is removed from "
    "the current project scope because ingredient-level costing requires extensive external "
    "price data that varies by location, supplier, and date. FR-028 is redesigned as "
    "Budget-Based Restaurant Meal Recommendations using actual restaurant menu prices. "
    "This revision is recorded by the project team; supervisor approval is not claimed here."
)


def set_cell_text(cell, text: str) -> None:
    # Keep first paragraph; clear extras.
    if not cell.paragraphs:
        cell.text = text
        return
    cell.paragraphs[0].text = text
    for extra in cell.paragraphs[1:]:
        element = extra._element
        element.getparent().remove(element)


def table_requirement_id(table) -> str | None:
    for row in table.rows:
        cells = [c.text.strip() for c in row.cells]
        if len(cells) >= 2 and cells[0] == "Requirement ID":
            return cells[1]
    return None


def update_fr028_table(table) -> None:
    for row in table.rows:
        field = row.cells[0].text.strip()
        if field in FR028_CELLS:
            set_cell_text(row.cells[1], FR028_CELLS[field])


def delete_paragraph(paragraph: Paragraph) -> None:
    element = paragraph._element
    element.getparent().remove(element)


def delete_table(table) -> None:
    element = table._element
    element.getparent().remove(element)


def update_summary_and_traceability(doc: Document) -> None:
    for table in doc.tables:
        # Requirements summary (5 columns) or traceability (4 columns)
        header = [c.text.strip() for c in table.rows[0].cells] if table.rows else []
        if not header:
            continue
        # Summary table
        if "Requirement ID" in header[0] and len(header) >= 2 and "Title" in header[1]:
            rows_to_remove = []
            for row in table.rows[1:]:
                rid = row.cells[0].text.strip()
                if rid == "FR-028":
                    set_cell_text(row.cells[1], "Budget-Based Restaurant Meal Recommendations")
                    if len(row.cells) > 4:
                        set_cell_text(row.cells[4], "Revised")
                elif rid == "FR-037":
                    rows_to_remove.append(row)
            for row in rows_to_remove:
                row._tr.getparent().remove(row._tr)
            continue

        # Traceability / related requirement cells
        for row in table.rows:
            for cell in row.cells:
                text = cell.text.strip()
                if text == "FR-037":
                    # If this is a whole Requirement ID cell for FR-037 row, mark for deletion via row
                    pass
            rid = row.cells[0].text.strip() if row.cells else ""
            if rid == "FR-037":
                row._tr.getparent().remove(row._tr)
                continue
            # Strip FR-037 from related-requirement cells
            for cell in row.cells[1:]:
                raw = cell.text
                if "FR-037" not in raw:
                    continue
                cleaned = raw.replace(", FR-037", "").replace("FR-037, ", "").replace("FR-037", "").strip(" ,")
                set_cell_text(cell, cleaned)


def insert_scope_note_after_fr028_heading(doc: Document) -> None:
    for i, paragraph in enumerate(doc.paragraphs):
        if paragraph.text.strip().startswith("FR-028"):
            # Update heading title
            paragraph.text = "FR-028 — Budget-Based Restaurant Meal Recommendations"
            # Insert note after the FR-028 table if possible by appending after next empty para
            # Add as a Normal paragraph immediately after heading via XML clone of following empty para
            break


def main() -> None:
    doc = Document(PATH)

    # Update heading + table for FR-028; remove FR-037 heading + table
    fr037_heading = None
    fr037_table = None
    for paragraph in doc.paragraphs:
        text = paragraph.text.strip()
        if text.startswith("FR-028"):
            paragraph.text = "FR-028 — Budget-Based Restaurant Meal Recommendations"
        elif text.startswith("FR-037"):
            fr037_heading = paragraph

    for table in list(doc.tables):
        rid = table_requirement_id(table)
        if rid == "FR-028":
            update_fr028_table(table)
        elif rid == "FR-037":
            fr037_table = table

    if fr037_table is not None:
        delete_table(fr037_table)
    if fr037_heading is not None:
        delete_paragraph(fr037_heading)

    update_summary_and_traceability(doc)

    # Append scope note near the end of functional requirements if a suitable anchor exists
    inserted = False
    for paragraph in doc.paragraphs:
        if paragraph.text.strip().startswith("FR-029"):
            # Insert before FR-029 by adding text to a new paragraph before it
            new_p = paragraph.insert_paragraph_before(SCOPE_NOTE)
            new_p.style = paragraph.style
            inserted = True
            break
    if not inserted:
        doc.add_paragraph(SCOPE_NOTE)

    doc.save(PATH)
    print("Updated SRS:", PATH)


if __name__ == "__main__":
    main()
