# 80 — Automated testing (the self-testing loop)

Goal: the coding agent on the Windows/Revit machine can **build → test inside real Revit → read results → fix → re-test** without the owner clicking through every step. The owner only does the final UI check per milestone.

## Three test layers

| Layer | Project | Runs where | What it covers |
|---|---|---|---|
| L1 Unit | `tests/Suite.Core.Tests` (xUnit) | plain `dotnet test`, no Revit | Excel read/write round-trip, mapping row + tamper hash, staging state machine, rename/builder rules, rule engine (worksets), shared-parameter file parser/writer, value formatting. Fast, run on every change. |
| L2 Revit integration | `tests/Suite.Revit.Tests` (NUnit + `ricaun.RevitTest.TestAdapter`, MIT) | `dotnet test` opens Revit, runs the tests inside it, closes Revit | Every service that touches the API, against fixture models: collectors, ValueReader/Writer, ChangeApplier, parameter creation/binding, sheet/view creation and duplication, viewport alignment, family document open/edit/reload, worksets. Asserts on the model *and* on timings. |
| L3 UI smoke (manual, short) | — | owner | Window opens, layout matches mockup, theme follows Revit, one end-to-end click path per module. Kept to ≤ 10 steps per milestone. |

Why ricaun.RevitTest: multi-version (one test project, run per Revit version), runs from the command line with `dotnet test`, no manual add-in installation, works with Revit 2023–2026. If it ever blocks us, alternatives to evaluate: Nice3point.TUnit.Revit, RevitTestLibrary (MSTest).

## Test project rules (L2)
- Multi-target like the add-in: `-p:RevitVersion=2023|2024|2025|2026` selects net48 / net8.0-windows and the Revit API package.
- Tests call **services**, not UI: e.g. `ValueReader.Read(doc, element, key)`, `SheetService.CreateFromTemplate(...)`. This is why ViewModels must stay thin and services must not need a window.
- Each test opens its fixture with `Application.OpenDocumentFile` (detached copy), works inside a transaction it rolls back, or saves to a temp copy — **fixtures are never modified**.
- Timing: wrap measured steps in a `Stopwatch` helper that writes `TIMING <test> <step> <ms>` lines; the runner collects them into the report and compares with budgets in `tests/budgets.json`.
- Name tests `Module_Feature_Expectation` (e.g. `Sheets_CreateFromTemplate_PlacesViewsAtTemplatePositions`).

## Fixture models (`tests/fixtures/`, Git LFS or kept outside the repo)
Small, purpose-built, owner-approved, no client data:
- `basic_arch.rvt` — 3 levels, walls/doors/windows/rooms, 2 phases, materials.
- `mep_small.rvt` — ducts/pipes/fittings/equipment, systems, spaces.
- `sheets.rvt` — 2 title blocks, 1 template sheet with plan + section + legend + schedule, 3 revisions, placeholders.
- `workshared_central.rvt` + worksets.
- `families/` — 20 loadable families incl. 1 deliberately broken, 1 with nested shared families.
- `shared_params.txt` — 50 definitions in 5 groups.
If fixtures are too big for the repo, store them in OneDrive and set `DL_FIXTURES` (path) on the test machine; the runner checks it.

## The runner: `tools/run-tests.ps1`
```
./tools/run-tests.ps1                      # L1 + L2 for 2025
./tools/run-tests.ps1 -Versions 2023,2024,2025,2026
./tools/run-tests.ps1 -Filter Sheets       # only tests whose name contains "Sheets"
./tools/run-tests.ps1 -Push                # commit + push the generated report
```
It builds, runs L1, runs L2 per version (Revit must be closed), collects `.trx` results and TIMING lines, and writes `test-reports/auto/<date>_<time>_<versions>.md` with pass/fail per test, failures with messages, timings vs. budget. With `-Push` it commits only that report file and pushes, so Claude in any session can read the latest results from GitHub.

## The agent's loop (Claude Code on Windows)
1. Read the newest `test-reports/` (auto + manual). Open failures first.
2. Implement the milestone; write/extend L1 and L2 tests **with** the code (each acceptance criterion in 60 becomes at least one L2 test).
3. `./tools/run-tests.ps1 -Versions 2025` until green; then all four versions.
4. Push code + the auto report. Give the owner the short L3 list; write the manual report from his answers.
5. Stop.

## Comparing with the reference tools (black-box)
To check that our module does the job at least as well as the reference tool, run **the same scenario on the same fixture** with both, and compare *results*, not code:
- Scenario files in `tests/scenarios/<module>/*.md` (steps + expected outcome).
- Reference run is done by the owner in Revit with the reference tool; outputs (exported workbook, saved model copy, timings, messages) go to `test-reports/reference/`.
- `tools/compare-outputs.ps1` (to be written in T0) compares: workbook structure (sheets, columns, values), model state after apply (exported with our own DocumentLink), timings. The comparison report lists where we differ and whether that is intended.
No decompiling: we compare what both tools *produce*, which is also what users care about.

## Milestone T0 (do right after S0)
1. Create `tests/Suite.Core.Tests` (xUnit) and `tests/Suite.Revit.Tests` (NUnit + ricaun.RevitTest.TestAdapter), both building for 2023–2026.
2. One L2 smoke test: open `basic_arch.rvt`, count walls, read one parameter via `ValueReader`, assert, log TIMING.
3. Finish `tools/run-tests.ps1` (skeleton exists) and `tests/budgets.json`; generate the first auto report and push it.
- Accept: `./tools/run-tests.ps1 -Versions 2023,2024,2025,2026 -Push` runs unattended (Revit opens and closes by itself four times) and a report appears on GitHub.
