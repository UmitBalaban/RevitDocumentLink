# 50 — Shared components (used by every module)

All four non-DocumentLink modules are, at their core, the same thing: **a table of Revit objects that the user edits in bulk, reviews, and applies in one go**. Build that once.

## 1. Staging model (Suite.Core/Staging)

- `StagedRow<TKey>`: identity (UniqueId or our own temp id for rows to create), original values, current values, `RowState` ∈ {Existing, ToCreate, Modified, ToDuplicate, ToDelete, Error}.
- Every edit (cell edit, rename, name/number builder, batch action, Excel import) changes only the staging layer. Nothing touches the model until **Apply**.
- **Apply** = one `TransactionGroup` (assimilated, so it is one Undo in Revit), one sub-transaction per logical step, failure preprocessor that turns Revit warnings into report rows instead of dialogs.
- **Revert edits** (names/numbers only) and **Discard staging** (everything not applied) are two separate commands — users need both.
- After Apply: re-read from the model, show the report, keep the window open.
- Staged edits survive closing/reopening the window during the same Revit session (in-memory cache keyed by document). Optional: persist to `%AppData%\<Suite>\Staging\<doc-hash>.json`.

## 2. BatchGrid (Suite.UI)

- Virtualized WPF DataGrid (no third-party controls) bound to `StagedRow`s.
- State column with icon + colour (create / modified / delete / error); tooltip explains the error.
- Column chooser: right-click header → add/remove parameter columns; column set is part of the profile.
- Per-column filter, global search (name, number, visible parameter values), sort, "show checked only".
- Checkbox column for batch actions; `Ctrl+A`, `Space` toggles, `Shift` range.
- Lockable columns (padlock in header) to prevent accidental edits.
- Context menu: Open in Revit, Select, Isolate, Show (zoom), module-specific actions.
- Batch-actions dropdown + Apply / Revert edits / Discard staging buttons in a common bottom bar.

## 3. Rename & Name/Number Builder (Suite.Core/Naming + Suite.UI)

- **Rename**: prefix, suffix, find → replace (plain or regex, match case toggle), apply to checked rows or all. Prefix/suffix not added twice.
- **Builder**: an ordered list of tokens — parameter value, project-information value, fixed text, separator, counter (start, step, digits/zero-pad). Default separator setting. Live preview column before applying.
- Validation: Revit's forbidden characters for names (`\ : { } [ ] | ; < > ? \` ~`), empty names, duplicates inside the table and against the model (sheet numbers, view names, family/type names). Invalid rows get `RowState.Error` and block Apply only for themselves.
- Builder recipes are saved in profiles.

## 4. Sets (view/sheet sets)

- Our own named sets of views/sheets (stored in the document via Extensible Storage, our schema), plus Revit's `ViewSheetSet`s (print sets) as read-only filter sources.
- Every view/sheet table can filter by set; batch action "Add to set".

## 5. Excel round-trip for tables (Suite.Core/Excel)

- Reuse DocumentLink's workbook conventions (hidden mapping row, hidden id column, kind colours, Instructions sheet, list validations from a hidden lists sheet) so every module's Excel looks and behaves the same.
- New rows in Excel = create requests (sheets, placeholder sheets, parameters).
- Multi-value cells (e.g. several views per sheet, several categories per parameter) use one cell with a fixed delimiter (`; `). We do **not** ship VBA macros (`.xlsm`) in v1 — plain `.xlsx` with list validation; multi-select editing happens in our UI. (Open decision whether to add an optional `.xlsm` later.)
- Import always goes through the staging layer and the module's review window — never straight into the model.

## 6. Profiles (Suite.Core/Profiles)

- JSON per module in `%AppData%\<Suite>\Profiles\<Module>\`, import/export file, custom/network folder option.
- A profile stores: visible columns + order, filters, builder recipes, module options. Missing items are kept but shown greyed.

## 7. Reports (Suite.UI/ReportWindow)

- One report window style for every module: rows = object, action, result (OK / warning / error), message; filter by result; export to Excel; "select in Revit".
- Every Apply, export and import writes a report and a log line with duration (feeds the test reports, see `/test-reports`).

## 8. Revit-side shared services (Suite.Revit)

- `ProjectBrowserTree`: rebuild the browser organisation (folders by browser-organisation parameters) for views, sheets and schedules, so lists look like Revit's Project Browser.
- `SheetsAndViews`: viewport placement, model-to-sheet transforms, view title placement, duplicate view (none / with detailing / as dependent), "is view placed", placeholder detection.
- `FamilyDocs`: open family document from a loaded family, edit, save to path, reload into project with an `IFamilyLoadOptions`, close without saving; always in try/finally; progress + cancel between families.
- `ParameterService`: shared parameter file read/write (Revit's own text format), `ExternalDefinition` creation, project parameter binding (instance/type, categories, group), `ForgeTypeId` group/spec mapping for 2023–2026.
- Category helpers: list categories that allow bound parameters, model/annotation/analytical/internal split, sub-categories, discipline mapping.

## 9. Performance rules (the owner's old add-ins were slow — this is a key requirement)

- Collect with `FilteredElementCollector` + quick filters first; never `doc.GetElement` in a loop where a collector can do it.
- Read only the parameters needed for visible columns; read on a background-friendly batch inside one RevitTask, chunked (2,000 elements per chunk) with progress.
- Grid virtualization on; no per-cell Revit calls from the UI.
- Log timings for every collect/apply step; acceptance tests have time budgets (see 60).
