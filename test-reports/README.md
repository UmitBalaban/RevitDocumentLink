# Test reports — feedback from the Windows/Revit machine

This folder is the bridge between the Revit test machine and Claude. Claude (in any session) reads it to learn what was tested, how long it took and where things got stuck.

## Who writes here
- **Claude Code on the Windows machine** after each milestone: it builds, gives the owner a test list, then writes the report from the owner's answers and the runtime log.
- **The owner** can also add notes by hand or open a GitHub issue with the *Test report* template.

## File naming
`YYYY-MM-DD_<module>_<milestone>_<revit-version>.md` — e.g. `2026-12-02_DocumentLink_M1_R2025.md`. Use `_template.md`.

## Rules
- One report per milestone test run and Revit version.
- Paste only the relevant log lines (`%AppData%\DocumentLink\Logs\<date>.log`, later `%AppData%\<Suite>\Logs`), never whole project data, client names or file paths with client names.
- Timings: wall-clock seconds for every acceptance step, element counts, model size.
- `reference/`: black-box observations of the reference tools (see `docs/suite/70_REFERENCE_SOURCES.md`) — what was done, what came out, screenshots of *our* test model only.
- Open problems stay listed under "Open issues" until a later report marks them fixed.
