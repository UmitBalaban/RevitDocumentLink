# 00 — Suite overview

This repository grows from a single add-in (DocumentLink) into a **suite of five Revit tools** that share one core. The tools cover the same jobs as the DiRoots One tools SheetLink, SheetGen, ViewManager (+ ViewAligner), FamilyReviser and ParaManager. We build our **own** product: same problems, our own design, code, UI, icons and texts — and wherever we can, better (see "Our improvements" in each module spec).

Owner: Ümit Balaban. Targets: Revit 2023–2026 (net48 for 2023/2024, net8.0-windows for 2025/2026), English UI. In-house distribution for now.

## Modules (working names — final names are an open decision, see 09_DECISIONS)

| # | Module | Covers the job of | Spec |
|---|---|---|---|
| 1 | **DocumentLink** | SheetLink — Revit ⇄ Excel data round-trip | `docs/01…08` (existing) |
| 2 | **SheetBuilder** | SheetGen — batch sheets, views on sheets, revisions, placeholder sheets | `10_SHEETBUILDER_SPEC.md` |
| 3 | **ViewManager** | ViewManager + ViewAligner — views, view templates, template transfer, view range, viewport alignment | `20_VIEWMANAGER_SPEC.md` |
| 4 | **ParamManager** | ParaManager — project/shared/family parameters, categories, transfer, nested families, shared parameter file editor | `30_PARAMMANAGER_SPEC.md` |
| 5 | **FamilyManager** | FamilyReviser — family/type renaming, worksets by rule, library export/import, health check | `40_FAMILYMANAGER_SPEC.md` |

Shared building blocks used by all five: `50_SHARED_COMPONENTS.md`.
Work plan, milestones and acceptance tests: `60_SUITE_MILESTONES.md`.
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
    DocumentLink/  SheetBuilder/  ViewManager/  ParamManager/  FamilyManager/
  Suite.App/             IExternalApplication, ribbon, the single .addin manifest
tests/
  Suite.Core.Tests/
```

Rules for the layout:
- A module references `Suite.Core`, `Suite.Revit`, `Suite.UI` — never another module. Anything two modules need goes into the shared projects.
- One `.addin` file, one `IExternalApplication` (`Suite.App`). Each module registers its ribbon buttons and commands through a small `IModule` interface.
- Every module window is modeless and talks to Revit only through `RevitTask.RunAsync`.

## Ribbon (default until decided otherwise)
One ribbon tab for the suite with one panel per module. Buttons:
- DocumentLink: *Excel Sync*
- SheetBuilder: *Sheets*
- ViewManager: *Views*, *Align Views*
- ParamManager: *Parameters*
- FamilyManager: *Families*

Icon style as in the owner's earlier add-ins (light/dark pairs, 16 + 32 px). Own icons only.

## Order of work
S0 suite restructure → DocumentLink v1 (M0–M7, already planned) → ParamManager → ViewManager → SheetBuilder → FamilyManager. Rationale: each module reuses the layer built by the previous one (parameters → views → sheets → family documents, the heaviest performance work last). See 60.
