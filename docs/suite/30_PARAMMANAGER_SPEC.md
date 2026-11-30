# 30 — ParamManager (project, shared and family parameters)

Job: create, edit, bind, transfer, import and export parameters — in projects and in family documents — and edit shared parameter files, without Revit's one-at-a-time dialogs.

Window *Parameters* (modeless). Its tabs depend on the active document:
- **Project document**: Parameters → Categories → Transfer → Shared File Editor.
- **Family document**: Family Parameters → Nested Instances → Nested Types → Nested Families → Shared File Editor.

## 1. Parameters tab (project)
- Table of new (staged) parameters, optionally together with existing project parameters ("show existing").
- Columns: name, source (project / shared — for shared: file group + GUID), discipline, data type (spec), group (where it appears in Properties), instance/type, varies across group instances, plus optional columns (tooltip/description, user modifiable, visible, hide when no value) via header right-click.
- Add, duplicate, delete (single + batch), rename (prefix/suffix/replace), search by name or value.
- Import/export: Excel (all columns + one categories column), shared parameter file (.txt) — pick which definitions to import.
- *Next* goes to Categories.

## 2. Categories tab
- Each staged parameter row shows its assigned categories; **Assign categories** opens a category picker: all categories that allow bound parameters, filter by discipline and by our saved *category groups*, show sub-categories, "checked only".
- Drag & drop categories from one parameter to another; save the current selection as a category group (stored in the profile).
- **Apply** creates the definitions (shared ones in the chosen shared parameter file and group) and binds them (instance/type binding, categories, group). Existing parameters: binding changes are applied as re-insert with confirmation.
- Report: created, rebound, skipped (+ reason, e.g. "name exists with different data type").

## 3. Transfer tab
- Left: families in the project (search, "select from model" pick button, right-click: copy family name, select/isolate instances). Middle: parameters of the highlighted source family with checkboxes; rename the copies (prefix/suffix/replace, manual edit, revert). Right: destination families (multi-select).
- Apply opens each destination family document, adds the checked parameters with the same definition (shared stays shared with the same GUID; family parameters copy data type, group, instance/type, formula where possible), loads it back, closes. Progress + cancel between families.

## 4. Shared File Editor
- Load a shared parameter file (or the one set in Revit), table of definitions: name, group, data type, GUID, description, visible, user modifiable, hide when no value.
- Add, duplicate, delete, new GUID (single + batch, with a strong warning that this breaks the link to existing data), rename, move to group; group manager (create, rename, delete non-empty with move).
- Save / Save as (Revit's text format). Never overwrite without a timestamped backup next to the file.

## 5. Family document tabs
- **Family Parameters**: table like Revit's Family Types dialog columns (name, data type, group, instance/type, shared/family, formula, value per type as optional columns). Add, duplicate, delete, rename; import/export Excel and shared file; "convert family parameter ↔ shared parameter".
- **Nested Instances / Nested Types / Nested Families**: tree of nested elements; for the highlighted one, its parameters with the associated host parameter; **Associate** an existing host parameter or **Create & associate** a new one (instance or type) in batch.

## Our improvements over the reference tool
- Validation before Apply: same name with different data type, reserved names, GUID collisions between file and project.
- Diff of a shared parameter file against the project ("which definitions are bound, which differ").
- Transfer also copies formulas and type values (optional), not only definitions.
- Excel import works the same in project and family documents (format detects its context and explains a mismatch instead of silently refusing).

## Acceptance (summary, details in 60)
Create 30 shared parameters from Excel bound to 12 categories in one Apply; Revit's Project Parameters dialog shows them with correct group and instance/type; transfer 5 parameters to 20 families ≤ 2 min with progress and cancel.
