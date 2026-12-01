# 09 — Product decisions (owner: Ümit Balaban)

| # | Decision | Date |
|---|---|---|
| 1 | Product name **DocumentLink** (repo `RevitDocumentLink`). | 2026-11-03 |
| 2 | Supported Revit versions: **2023, 2024, 2025, 2026** — all from one code base. | 2026-11-03 |
| 3 | UI language **English** (strings in `.resx`). | 2026-11-03 |
| 4 | Excel / Preview cell colours: editable instance = no fill, type = yellow, read-only = red, missing = dark grey. | 2026-11-03 |
| 5 | Ribbon: Revit **Add-Ins** tab, panel "DocumentLink". Icon family style as in FilterManager (light/dark pair). | 2026-11-03 |
| 6 | One Windows test machine with Revit 2023–2026 installed (same machine as the IFC/NWC add-in). Primary dev/test version 2025; every milestone smoke-tested in 2023, 2024 and 2026 as well. | 2026-11-03 |
| 7 | OpenXml/ClosedXML DLL clash with other add-ins on 2023/2024: tested on the other Revit versions during M2; if it occurs, merge/internalize the Excel libraries. | 2026-11-03 |
| 8 | Distribution: **in-house only** for now. No code signing, installer or Autodesk Store until that changes. | 2026-11-03 |
| 9 | Google Drive/Sheets, Morta, Panel tab: not in v1. | 2026-11-03 |
| 10 | Later-milestone features stay visible but **disabled** with a "coming in Mx" tooltip (not hidden). | 2026-11-04 |
| 11 | Model tab categories = CategoryType Model **and AnalyticalModel** (Analytical Spaces/Surfaces) plus **Model/Detail Groups**; imported CAD categories (`*.dwg`, no BuiltInCategory) are not listed. | 2026-11-04 |
| 12 | One parameter name = one row where Revit only duplicates it for other element kinds: `VIEW_FAMILY` / `VIEW_FAMILY_SCHEDULES` (sheets) fold into `ELEM_FAMILY_PARAM` ("Family"). | 2026-11-04 |
| 13 | The repo becomes a **five-module suite** with DocumentLink as its first module and shared Core/Revit/UI projects (see `docs/suite/00_SUITE_OVERVIEW.md`). Same repo (`RevitDocumentLink`). | 2026-11-30 |
| 14 | Module order: DocumentLink v1 → ParamManager → ViewManager (+ Align Views) → SheetBuilder → FamilyManager. | 2026-11-30 |
| 15 | Clean-room: specs from public docs + black-box tests on our own models; no decompiling of reference tools (`docs/suite/70_REFERENCE_SOURCES.md`). | 2026-11-30 |
| 16 | Test feedback lives in `test-reports/` (one report per milestone and Revit version, with timings). | 2026-11-30 |
| 17 | Product name stays **DocumentLink**; all five tools are modules inside it: Excel Sync, Sheets, Views, Parameters, Families. | 2026-11-30 |
| 18 | Ribbon: own tab **DocumentLink**, one panel per module (replaces decision 5). | 2026-11-30 |
| 19 | Self-testing: L1 unit tests + L2 tests inside Revit via ricaun.RevitTest, run by `tools/run-tests.ps1`, reports pushed to `test-reports/auto/` (`docs/suite/80_AUTOMATED_TESTING.md`). Comparison with reference tools only by black-box outputs. | 2026-11-30 |
| 20 | Automated (L2) and manual tests run in **Revit 2025 only**; 2023/2024/2026 must still build. | 2026-11-30 |
| 21 | S0 layout deviations from 00: `DiffEngine` lives in Suite.Revit (it reads the model); `Log`, `TextUtil`, `SettingsStore`, `ProfileStore` live in Suite.Core (Revit-free, needed by UI and tests); `IModule`/`RibbonUtil`/`AddinInfo` in Suite.Revit so modules never reference Suite.App. Assemblies are named `DocumentLink.*`, namespaces unchanged. | 2026-11-30 |
| 22 | Excel Sync paused after 0.9.0 (owner: move on to the other modules). Still open there: Export by type, Include linked files, keep-formatting schedule export, Preview/Edit tab, view tools, profiles on Elements/Schedules. | 2026-11-30 |
| 23 | Parameters window: parameter table on the left, category tree as a side panel on the right (checks apply to all selected rows) instead of a separate Categories tab + popup picker. | 2026-11-30 |
| 24 | New shared parameters go to the shared parameter file set in Revit by default (changeable in the window); a timestamped backup is written before the file is changed. | 2026-11-30 |
| 25 | Every module window uses the Excel Sync style (custom title bar, Suite.UI theme, light/dark). | 2026-11-30 |
| 26 | Views window: left panel = view-type list with counts + "on sheet" and set filters (not a Project Browser tree). | 2026-11-30 |
| 27 | Name Builder opens as its own dialog with live preview (shared by Views, Sheets, Families); recipes are kept in profiles. | 2026-11-30 |
| 28 | Sheets window: left panel = title block types with counts + sheet sets and Revit print sets (same store as view sets, `NamedSet.Kind = "Sheets"`). | 2026-11-30 |
| 29 | New sheets from a template / duplicates copy views **with detailing** by default (dialog remembers the last choice). | 2026-11-30 |
| 30 | Revisions tab gets its own small revision editor (not Revit's dialog). | 2026-11-30 |
| 31 | New sheets are committed in chunks of 8 inside one TransactionGroup: Revit 2025 commits many with-detailing view copies in one transaction much slower than linearly (150 copies 45 s, chunked 6 s). | 2026-11-30 |
| 32 | Placeholders tab reuses the Sheets table: the same grid moves into the tab and binds to a placeholder model (title block / views / revisions columns hidden). Convert = new sheet from a template or empty, takes the placeholder's number, name and values, placeholder deleted, one Undo. | 2026-11-30 |
| 33 | Sheets and Placeholders get a plain .xlsx round-trip (Element Id column; rows without id create new ones). | 2026-11-30 |
| 34 | Module profiles: one shared ProfileBar (Suite.UI) + ModuleProfileStore (JSON per profile in %AppData%\DocumentLink\Profiles\Modules\<module>, import/export for team shares, last profile reloads). Sheets and Views use it; Excel Sync keeps its own (older) profile format. | 2026-12-01 |
| 35 | Families window: left panel = categories with counts + kind filter (loadable / system / model groups / assemblies) + scope (whole model / active view / selection). | 2026-12-01 |
| 36 | Library export default for an existing file: overwrite and move the old file to `_backup\<date>\` (max 10 backups per family). | 2026-12-01 |
| 37 | Family library folders are set in the window and stored per user (settings), and go into module profiles so a team can share them. | 2026-12-01 |
| 38 | Library "sub-folder depth" = number of leading family-name parts (split at _ - space) used as sub-folders under the (optional) category folder; the last part always stays the file name. Backups go to `<folder>\_backup\<yyyy-MM-dd HHmmss>\` (time added so two exports on one day don't collide). | 2026-12-01 |
| 39 | Library Export / Import tabs use flat tables (category / folder columns + search + "checked only") instead of trees; import shows the Revit version each .rfa was saved in. | 2026-12-01 |
| 40 | Health: each family is read once per run (facts kept), rules are evaluated on top and re-evaluated live when a rule changes. Rules (Off / Warning / Error + value) live in module profiles. Defaults: Revit warnings, no own parameters, nested > 10, size > 5 MB = Warning; imported CAD = Error; in-place = Warning; source path, unused types, required shared, naming = Off. | 2026-12-01 |
| 41 | Excel Sync "Include linked files" (owner): linked elements go into the same category sheet with a **Source** column (link name; empty = this model), whole row red/locked; UniqueId stored as `LINK:<link>\|<UniqueId>`; import reports one ✗ per sheet ("N rows from linked models are not imported"). Only Model, Annotation and Spatial tabs (Elements / Schedules list host types / schedules). Active view scope = links shown in the view (whole link); Selection scope = no linked elements. Select / Show / Isolate / Section box act on host elements only. | 2026-12-01 |
| 42 | PanelLink (owner): a **Panels** tab in Excel Sync (not a separate window). Source rows = electrical equipment grouped by distribution system; export = the panels (Electrical Equipment sheet) + the circuits they feed in slot order (Electrical Circuits sheet), editable and imported through the normal diff. Keep formatting = each panel schedule as Revit draws it, one sheet per panel; a panel without a schedule view is read from a temporary one that is rolled back. | 2026-12-01 |
| 43 | Project Standards = one workbook: Object Styles + Line Styles (editable; a Line Styles row without Id creates that line style; renaming not supported) + Families (read-only list). Project Information stays on the Model tab. | 2026-12-01 |
| 44 | 1.0 name **Tessera** (owner; "TesseraOne" dropped as too close to "DiRoots One"). Visible text, DLLs (Tessera.*.dll), Tessera.addin, Addins\<ver>\Tessera\ and %AppData%\Tessera renamed; code namespaces stay DocumentLink.*. Old %AppData%\DocumentLink is copied once on first start; deploy / installer remove the old DocumentLink add-in. Workbook format marker "DocumentLink/1" and the extensible storage schema name stay (old workbooks / models keep working). | 2026-12-01 |
| 45 | User guide = one HTML file shipped in Tessera\Help (opened at the window's section by the ? button) + a PDF in the release folder. Screenshots come from the GuideShots L2 tests (explicit) on code-made fixtures only, with neutral paths (Public Documents) – never client data. | 2026-12-01 |
