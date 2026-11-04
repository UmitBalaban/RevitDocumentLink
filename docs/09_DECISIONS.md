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
<<<<<<< HEAD
| 10 | The repo becomes a **five-module suite** with DocumentLink as its first module and shared Core/Revit/UI projects (see `docs/suite/00_SUITE_OVERVIEW.md`). Same repo (`RevitDocumentLink`). | 2026-11-30 |
| 11 | Module order: DocumentLink v1 → ParamManager → ViewManager (+ Align Views) → SheetBuilder → FamilyManager. | 2026-11-30 |
| 12 | Clean-room: specs from public docs + black-box tests on our own models; no decompiling of reference tools (`docs/suite/70_REFERENCE_SOURCES.md`). | 2026-11-30 |
| 13 | Test feedback lives in `test-reports/` (one report per milestone and Revit version, with timings). | 2026-11-30 |
| 14 | Product name stays **DocumentLink**; all five tools are modules inside it: Excel Sync, Sheets, Views, Parameters, Families. | 2026-11-30 |
| 15 | Ribbon: own tab **DocumentLink**, one panel per module (replaces decision 5). | 2026-11-30 |
| 16 | Self-testing: L1 unit tests + L2 tests inside Revit via ricaun.RevitTest, run by `tools/run-tests.ps1`, reports pushed to `test-reports/auto/` (`docs/suite/80_AUTOMATED_TESTING.md`). Comparison with reference tools only by black-box outputs. | 2026-11-30 |
=======
| 10 | Later-milestone features stay visible but **disabled** with a "coming in Mx" tooltip (not hidden). | 2026-11-04 |
| 11 | Model tab categories = CategoryType Model **and AnalyticalModel** (Analytical Spaces/Surfaces) plus **Model/Detail Groups**; imported CAD categories (`*.dwg`, no BuiltInCategory) are not listed. | 2026-11-04 |
| 12 | One parameter name = one row where Revit only duplicates it for other element kinds: `VIEW_FAMILY` / `VIEW_FAMILY_SCHEDULES` (sheets) fold into `ELEM_FAMILY_PARAM` ("Family"). | 2026-11-04 |
>>>>>>> 2ba90f6 (M2: Export popup, batched export with progress/cancel, Excel contract fixes)
