# DocumentLink — notes for Claude Code

**Scope:** DocumentLink is growing from one Excel tool into one add-in with five modules (Excel Sync, Sheets, Views, Parameters, Families). Start with `docs/suite/00_SUITE_OVERVIEW.md`; work plan in `docs/suite/60_SUITE_MILESTONES.md` (phase S0 restructure comes after DocumentLink M0–M1, then T0 automated tests). Before every milestone read the newest files in `test-reports/` and fix open issues first; after every manual test write a report there from `test-reports/_template.md`.

Revit **2023–2026** add-in (C# 12, WPF; .NET Framework 4.8 for 2023/2024, .NET 8 for 2025/2026), UI in English, that round-trips model data to Excel. Specs live in `docs/` (product decisions: `docs/09_DECISIONS.md`); work plan and acceptance tests in `docs/05_AGENT_INSTRUCTIONS.md` — follow its milestones in order and stop after each one.

## Git workflow (every session)
- Repo: https://github.com/UmitBalaban/RevitDocumentLink — work on `main` unless told otherwise.
- **Start of every session:** `git pull` before reading anything, so docs, specs and `test-reports/` are current (other Claude sessions push there too).
- **End of every milestone:** commit code + test reports and `git push`, then stop.

## Commands (run on Windows)
- Build one version: `dotnet build src/Suite.App/Suite.App.csproj -c Release -p:RevitVersion=2025` (2023 | 2024 | 2025 | 2026; default 2025). Deploys to `%AppData%\Autodesk\Revit\Addins\<ver>\`.
- Layout (S0, 0.7.0): `Suite.Core` (DocumentLink.Core.dll, no Revit), `Suite.Revit` (DocumentLink.Revit.dll: Infrastructure, Parameters, Collectors, Transactions, `IModule`, `RibbonUtil`, `AddinInfo`), `Suite.UI` (DocumentLink.UI.dll: theme, ThemeManager, ChoiceDialog), `Modules/ExcelSync` (DocumentLink.ExcelSync.dll), `Suite.App` (DocumentLink.dll + DocumentLink.addin, builds and deploys everything). Namespaces kept as before (`DocumentLink.*`). Shared build settings + `<Version>` in `src/Directory.Build.props`; Revit API refs in `src/Revit.props`.
- Build all four: `./build-all.ps1` (add `-NoDeploy` while Revit is open). **Every milestone must build for all four versions.**
- Build without deploying (e.g. while Revit is running and DLLs are locked): add `-p:DeployToRevit=false`
- Tests (from T0 on): `./tools/run-tests.ps1 [-Versions 2023,2024,2025,2026] [-Filter X] [-Push]` — L1 unit tests + L2 tests inside Revit (Revit must be closed; it opens and closes by itself). Report goes to `test-reports/auto/`. See `docs/suite/80_AUTOMATED_TESTING.md`.
- Runtime log: `%AppData%\DocumentLink\Logs\<date>.log` — read it after every manual Revit test.

## Rules
- Original work only: never copy or decompile DiRoots (or any other vendor's) code, XAML, icons, texts or templates. The `docs/` specs are the source of truth. Allowed references are listed in `docs/suite/70_REFERENCE_SOURCES.md` (public docs, black-box behaviour on our own models, Revit API docs).
- Every Revit API call goes through `Infrastructure/RevitTask.RunAsync`; ViewModels hold ids/UniqueIds/ParamKeys, never `Element`/`Parameter`/`Document`.
- `Core/Excel` and `Core/Models` must stay free of Revit types so they are unit-testable.
- Version differences go through `Infrastructure/Compat.cs` (`id.Id()`, `long.ToElementId()`, `Compat.IsDarkTheme()`); never call `ElementId.Value`/`IntegerValue`/`new ElementId(long)` directly. Use `#if REVIT2024_OR_GREATER` etc. only inside Compat or for whole features. `ForgeTypeId` units everywhere (available since 2022), never `DisplayUnitType`.
- Code must compile on .NET Framework 4.8: no `string.Contains(string, StringComparison)`, `KeyValuePair` deconstruction, `Convert.ToHexString`, `SHA256.HashData`, `string.Join(char, …)` — use `Infrastructure/TextUtil.cs`. PolySharp provides records/init/required/ranges.
- UI follows `docs/07_UI_V2.md` and the mockups in `docs/mockups/` (`main-window`, `preview-edit`, `import-export-changes`) (colours = its CSS variables, light + dark). No third-party UI control libraries.
- The user wants to be consulted on design decisions: when the spec leaves a visible UI choice open, ask before building it.
- **Values must be exported the way Revit's Properties palette shows them** — level/phase/material/workset/type *names*, enum *labels*, numbers in project display units — never ids or internal units. `docs/08_VALUE_RULES.md` is binding; extend its table for any parameter type it doesn't cover instead of guessing.
- Revit must be closed for the deploy copy to succeed; if a build fails with "file in use", rebuild with `-p:DeployToRevit=false` and tell the user.
- You cannot click inside Revit yourself, but you can test inside Revit: write L2 tests for every acceptance criterion and run them with `tools/run-tests.ps1` until green. Only then give the user a short numbered manual UI test list (≤ 10 steps) and ask for the result and the log.
