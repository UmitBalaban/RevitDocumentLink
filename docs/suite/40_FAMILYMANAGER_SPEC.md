# 40 — FamilyManager (families, types, worksets, library, health)

Job: keep the families in a model clean and consistent — batch rename families and types, put families on the right worksets by rule, export them to a library and load them back, and check their health.

Window *Families* (modeless) with tabs **Rename**, **Worksets**, **Library Export**, **Library Import**, **Health**. Worksets tab hidden in family documents and non-workshared models.

## 1. Rename tab
- Scope: all / visible in active view / current selection. Kinds: loadable families, system family types, model groups, assemblies. Category filter.
- Table: category, family name, type name (+ count of instances), new family name, new type name, state.
- Target toggle: family name or type name (family name only for loadable families).
- Find next / find all, replace next / replace all, match case (default on), regex option; prefix/suffix for checked or all rows (never added twice); manual edit; Name Builder (parameter tokens such as category, manufacturer, width).
- Validation: empty, duplicate family name, duplicate type name in family, forbidden characters. Two-phase apply (temporary unique name first, final name second) so swaps like A↔B work.
- Excel export/import of the rename table; export element ids of highlighted rows to CSV.
- Reload from model, Revert edits, Discard staging, Apply.

## 2. Worksets tab
- Scope: whole model / active view / selection; category picker.
- Table: category, family, type, current workset, new workset (dropdown), instances count.
- Workset panel: list, create, rename.
- **Rules**: ordered list of conditions `category ∈ {…}` AND `<field> [equals | not equals | contains | begins with | ends with] <value>` (field = family name, type name, or any parameter), target workset; multiple rules evaluated top-down, first match wins; preview which rows each rule hits.
- Save/load rule sets as files (JSON, our format) for reuse across projects; Apply; Revert.

## 3. Library Export tab
- Family tree by category → family → type, or flat by family/type name; all or checked; "checked only".
- Table: family, target library, target folder (computed), status.
- Library settings: libraries (name + root folder, add/remove), group by category folder, sub-folder depth, keep N backups (move previous file to `_backup\<date>\`), delete Revit's `.0001.rfa` backup files, existing-file policy (overwrite / keep both / skip).
- Export saves each family document to its target path; progress + cancel; report with file sizes.
- Families from linked models: list and export (read-only source) — our improvement.

## 4. Library Import tab
- Browse configured libraries (tree with search), check families, load into the model with a chosen policy (keep existing / overwrite parameter values / overwrite family), report loaded/updated/skipped.

## 5. Health tab
- Lists editable loadable families by type (system families excluded).
- **Run check** opens families one at a time (progress, cancel keeps collected results):
  - Revit warnings stored in the family document (`Document.GetWarnings()`), shown as Revit's text.
  - Source file: path stored by Revit exists? File size (from the file; if no path, from a temporary save that is deleted afterwards).
  - Category valid, family valid, type name valid, has parameters.
  - Our extra checks (configurable, each Warning or Error): nested family count, imported CAD in family, in-place families in the project, unused types, missing required shared parameters (list from a profile), naming convention regex, file size over a limit.
- Status per type: OK / Warning / Error (or "could not check"); click shows messages; right-click select instances; export to Excel.

## Our improvements over the reference tool
- Regex + naming-convention checks in rename and health.
- Rule preview before applying worksets; rules can use any parameter, not only names.
- Linked-model family export; configurable health rules with company standards stored in a profile.
- Every family-document operation is batched with time per family logged (performance is a key requirement).

## Acceptance (summary, details in 60)
Rename 300 types with find/replace + prefix and swap two names in one Apply; worksets by 3 rules on a workshared test model; export 100 families to a library with backups ≤ 3 min; health check of 50 families reports at least one seeded broken family correctly.
