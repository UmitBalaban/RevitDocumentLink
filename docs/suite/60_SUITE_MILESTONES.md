# 60 — Suite milestones and acceptance tests

For the coding agent (Claude Code on the Windows/Revit machine). Same working rules as `docs/05_AGENT_INSTRUCTIONS.md` (hard rules, stop after each milestone, build all four Revit versions, give the owner a numbered manual test list). In addition:

- After every manual test the owner (or you, from the log) fills a test report in `/test-reports/` — see its README. **Read the latest reports before starting a milestone**; open problems there come first.
- Every milestone records timings for its acceptance steps in the report. Time budgets below are targets on the owner's test model; if a budget is missed, say so and propose a fix before moving on.
- Ask the owner before any visible UI decision the specs leave open.
- From T0 on, every acceptance criterion below is also an automated L2 test (`80_AUTOMATED_TESTING.md`). Run `./tools/run-tests.ps1` until green before handing the short manual (L3) list to the owner; push the auto report with `-Push`.

## Phase S0 — Suite restructure (do this after DocumentLink M0–M1 build and load)
1. Create `src/Suite.sln` with `Suite.Core`, `Suite.Revit`, `Suite.UI`, `Suite.App`, `Modules/DocumentLink` per `00_SUITE_OVERVIEW.md`. Move existing code without changing behaviour: `Infrastructure/*` → `Suite.Revit/Infrastructure`, `Core/Models` + `Core/Excel` + `DiffEngine` → `Suite.Core`, theme → `Suite.UI`.
2. `IModule` interface + ribbon registration in `Suite.App`; one `DocumentLink.addin`; the existing tool becomes module `Modules/ExcelSync`. Ribbon tab **DocumentLink** per 00.
3. `Directory.Build.props` keeps per-version obj folders; `build-all.ps1` builds the solution for 2023–2026; deploy copies the whole suite folder.
4. `tests/Suite.Core.Tests` (xUnit) runs in CI-less mode on the owner's machine (`dotnet test`).
- Accept: all four builds pass; Revit shows the DocumentLink tab with the Excel Sync button working exactly as before; the old Add-Ins panel button is gone (tell the owner).

## Phase T0 — Automated tests
See `80_AUTOMATED_TESTING.md` §Milestone T0: test projects, first Revit smoke test, finished `tools/run-tests.ps1`, first pushed auto report.

## Phase D — Excel Sync v1
Milestones M1.5–M7 from `docs/05_AGENT_INSTRUCTIONS.md`, now inside `Modules/ExcelSync`. While doing M2/M3, put reusable pieces into the shared projects (staging, Excel conventions, report window) so P/V/S/F can use them.

## Phase P — ParamManager (`30_PARAMMANAGER_SPEC.md`)
- **P1** Shared components: `StagedRow`, BatchGrid, Rename, ReportWindow, ProfileBar in shared projects (50 §1–3, §6–7). Unit tests for staging and rename/builder logic.
- **P2** Parameters + Categories tabs: staging, category picker with groups, Apply (shared + project parameters, bindings). Accept: 30 shared parameters from Excel bound to 12 categories in one Apply; correct in Revit's Project Parameters dialog.
- **P3** Shared File Editor: load/edit/save with backup, groups, new GUID warning. Accept: round-trip a 500-definition file; Revit opens it without errors; diff with project works.
- **P4** Transfer tab + `FamilyDocs` service. Accept: 5 parameters to 20 families ≤ 2 min, cancel mid-way leaves already-processed families loaded and the rest untouched.
- **P5** Family-document tabs (family parameters, nested associate/create). Accept: associate 10 nested parameters in one Apply; family flexes in Revit.

## Phase V — ViewManager (`20_VIEWMANAGER_SPEC.md`)
- **V1** `ProjectBrowserTree`, Views tab with editable properties, Name Builder, sets. Accept: rename 200 views + apply template to 100 in one Apply ≤ 30 s.
- **V2** View Templates + Template Transfer (incl. across documents). Accept: V/G + filters copied to 5 templates, verified in Revit.
- **V3** View Range tab. Accept: batch +300 mm cut plane on 40 plans, template-controlled views reported, not changed.
- **V4** Align Views (`SheetsAndViews` service). Accept: 30 plan viewports aligned by model coordinates within 1 mm; mixed set falls back with report rows.

## Phase S — SheetBuilder (`10_SHEETBUILDER_SPEC.md`)
- **S1** Sheets tab: create from template / empty, duplicate, delete, rename/build number+name, sets, print sets. Accept: 50 sheets from a template with 3 views (with detailing) + legend ≤ 60 s, one Undo.
- **S2** Views on Sheets: picker, placement by template role, Excel round-trip. Accept: assign 40 views via Excel import, report flags 2 seeded conflicts.
- **S3** Revisions tab. Accept: assign 3 revisions to 60 sheets via Excel.
- **S4** Placeholders tab + convert placeholders to sheets.

## Phase F — FamilyManager (`40_FAMILYMANAGER_SPEC.md`)
- **F1** Rename tab (two-phase rename, builder, Excel). Accept: 300 types renamed incl. one A↔B swap in one Apply.
- **F2** Worksets tab with rules + rule files. Accept: 3 rules on workshared model, preview counts match result.
- **F3** Library Export/Import with backups and policies. Accept: 100 families ≤ 3 min, second run creates backups, `.0001.rfa` cleaned.
- **F4** Health tab with configurable checks. Accept: 50 families, seeded broken family reported correctly, Excel report.

## Definition of done (suite v1)
All phases accepted in Revit 2025 on a real project, smoke test of every module in 2023, 2024 and 2026, no unhandled exceptions in the logs, timings within budget or explained in `/test-reports`.
