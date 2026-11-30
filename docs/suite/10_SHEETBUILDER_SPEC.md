# 10 — SheetBuilder (sheets, views on sheets, revisions)

Job: create and manage many drawing sheets at once — from a template sheet, from placeholder sheets or from Excel — place views on them, and manage sheet revisions. Built on the shared BatchGrid / staging / builder (50).

Window: modeless, four tabs — **Sheets**, **Views on Sheets**, **Revisions**, **Placeholders** — plus the common bottom bar (batch actions, Apply, Revert edits, Discard staging) and profile bar.

## 1. Sheets tab
- Table of all sheets: number, name + any chosen parameter columns (sheet parameters, title-block instance parameters, project information shown read-only).
- Edit number/name/parameters in cells; Sheet Name column lockable.
- **New sheets**
  - *From template sheet*: pick an existing sheet as template (search); options: number of sheets, copy views (none / duplicate / with detailing / as dependent), keep legends, keep schedules, copy title-block parameter values, copy revisions. New rows appear with state *ToCreate* until Apply.
  - *Empty*: title block chooser (family + type).
  - *From placeholder sheets*: convert selected placeholders into real sheets using a template (or none); placeholder is replaced (same number/name).
- **Duplicate** (single or batch): number of copies, view duplication mode, keep legends/schedules, copy revisions, copy title-block values; single duplicate can switch the title block of the copies.
- **Delete** (batch, with confirmation listing views that become unplaced).
- **Rename / Build Number / Build Name** (shared builder, counter for numbers).
- Sets: save checked sheets as a set, add to set, filter by set (ours + Revit print sets); create/update Revit print sets (`ViewSheetSet`) from a set.
- Excel export/import: edit numbers, names, parameters; new rows create sheets (title block column with dropdown).

## 2. Views on Sheets tab
- Rows = sheets (new and existing; existing hidden by default, toggle "show existing sheets"); filter by template sheet and set.
- Views column: list of views on the sheet; **Add views** opens a picker (view type filter, parameter columns, "hide already placed views", search); **Remove view**, **Open view**.
- Placement: views placed on a new sheet take the position of the matching view on the template sheet (same view type + order); otherwise centre of the title block, then a simple grid layout for the rest. Schedules and legends are placed as schedule/legend instances.
- Excel round-trip of view assignments (one cell, `; ` delimited view names, validated against the model).
- Rules: a non-legend view can be on only one sheet (warn, offer duplicate); legends and schedules can repeat.

## 3. Revisions tab
- Table: sheet number, name, revisions on sheet (multi-select), current revision, its date and description; extra columns by right-click.
- **Manage revisions** opens a small editor for the project's revisions (sequence, number type, date, description, issued by/to, show) — or Revit's own dialog if simpler for v1.
- Assign/remove revisions per sheet and in batch (checked rows); filter by set.
- Excel round-trip.

## 4. Placeholders tab
- Same table as Sheets for placeholder sheets: create, edit number/name/parameters, duplicate (count), delete, rename/build, parameter columns from list or "match the fields of a schedule", Excel round-trip.

## 5. Apply & report
- One TransactionGroup; report per sheet (created, renamed, views placed, revisions set, errors such as "number already exists", "view already placed on sheet X").

## Our improvements over the reference tool
- Live preview of builder results in the grid before Apply.
- Plain `.xlsx` everywhere (no macro workbook needed), multi-value cells validated on import with clear error rows.
- View placement remembers the template position per view *role* (e.g. "main plan", "key plan", "legend"), not only by order.
- Duplicate-number and duplicate-name check against the model *before* Apply.
- Timing in every report (feeds test reports).

## Acceptance (summary, details in 60)
Create 50 sheets from a template with 3 views each (duplicated with detailing) + legend in ≤ 60 s on the test model; one Undo reverts all; Excel round-trip changes 10 names and adds 5 sheets.
