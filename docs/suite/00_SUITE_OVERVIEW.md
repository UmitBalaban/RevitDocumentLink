# 00 — Suite overview

**DocumentLink** is the product: one Revit add-in that grows from a single Excel tool into **five modules** that share one core. The tools cover the same jobs as the DiRoots One tools SheetLink, SheetGen, ViewManager (+ ViewAligner), FamilyReviser and ParaManager. We build our **own** product: same problems, our own design, code, UI, icons and texts — and wherever we can, better (see "Our improvements" in each module spec).

Owner: Ümit Balaban. Targets: Revit 2023–2026 (net48 for 2023/2024, net8.0-windows for 2025/2026), English UI. In-house distribution for now.

## Modules (all inside the DocumentLink add-in — decision 17)

| # | Module | Covers the job of | Spec |
|---|---|---|---|
| 1 | **Excel Sync** (folder `ExcelSync`, the original DocumentLink tool) | SheetLink — Revit ⇄ Excel data round-trip | `docs/01…08` (existing) |
| 2 | **Sheets** (folder `SheetBuilder`) | SheetGen — batch sheets, views on sheets, revisions, placeholder sheets | `10_SHEETBUILDER_SPEC.md` |
| 3 | **Views** (folder `ViewManager`) | ViewManager + ViewAligner — views, view templates, template transfer, view range, viewport alignment | `20_VIEWMANAGER_SPEC.md` |
| 4 | **Parameters** (folder `ParamManager`) | ParaManager — project/shared/family parameters, categories, transfer, nested families, shared parameter file editor | `30_PARAMMANAGER_SPEC.md` |
| 5 | **Families** (folder `FamilyManager`) | FamilyReviser — family/type renaming, worksets by rule, library export/import, health check | `40_FAMILYMANAGER_SPEC.md` |

Shared building blocks used by all five: `50_SHARED_COMPONENTS.md`.
Work plan, milestones and acceptance tests: `60_SUITE_MILESTONES.md`.
Automated testing (self-testing loop inside Revit): `80_AUTOMATED_TESTING.md`.
Where the requirements came from and what is allowed as a reference: `70_REFERENCE_SOURCES.md`.
How test results flow back from the Windows/Revit machine: `/test-reports/README.md`.

## Target solution layout (built in milestone S0, see 60)

```
src/
  Suite.sln
  Suite.Core/            no Revit types; net48 + net8.0; unit-tested
    Models/  Excel/  Staging/  Naming/  Profiles/  Reports/
  Suite.Revit/           everything that touches Autodesk.Revit.*
    Infrastructure/      RevitTask, Compat, Log, TextUtil (moved from DocumentLink)
    Parameters/          ValueReader, ValueWriter, ParamResolver, RevitNames, ParameterScanner
    Collectors/          ElementSource, ProjectBrowserTree, SheetsAndViews
    Transactions/        ChangeApplier base, failure preprocessor, result reporting
    Storage/             Extensible Storage helper (our own schema GUIDs)
  Suite.UI/              WPF theme (light/dark), shared controls (BatchGrid, CategoryTree,
                         ParameterPicker, NameBuilder, ProgressWindow, ReportWindow, ProfileBar)
  Modules/
    ExcelSync/  SheetBuilder/  ViewManager/  ParamManager/  FamilyManager/
  Suite.App/             IExternalApplication, ribbon, the single .addin manifest
tests/
  Suite.Core.Tests/      L1 unit tests (xUnit)
  Suite.Revit.Tests/     L2 tests inside Revit (NUnit + ricaun.RevitTest)
tools/
  run-tests.ps1          build + L1 + L2 per Revit version → test-reports/auto/
```

The `Suite.*` project names are internal; everything the user sees says **DocumentLink** (ribbon tab, window titles, AppData folder `%AppData%\DocumentLink\`, the single `DocumentLink.addin`).

Rules for the layout:
- A module references `Suite.Core`, `Suite.Revit`, `Suite.UI` — never another module. Anything two modules need goes into the shared projects.
- One `.addin` file, one `IExternalApplication` (`Suite.App`). Each module registers its ribbon buttons and commands through a small `IModule` interface.
- Every module window is modeless and talks to Revit only through `RevitTask.RunAsync`.

## Ribbon (decision 18)
Own ribbon tab **DocumentLink**, one panel per module. Buttons:
- Excel: *Excel Sync*
- Sheets: *Sheets*
- Views: *Views*, *Align Views*
- Parameters: *Parameters*
- Families: *Families*

Icon style as in the owner's earlier add-ins (light/dark pairs, 16 + 32 px). Own icons only.

## Order of work
S0 suite restructure → T0 automated tests → Excel Sync v1 (M1.5–M7, already planned) → Parameters → Views → Sheets → Families. Rationale: each module reuses the layer built by the previous one (parameters → views → sheets → family documents, the heaviest performance work last). See 60.
