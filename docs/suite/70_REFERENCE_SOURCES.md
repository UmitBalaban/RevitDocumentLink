# 70 — Reference sources (what we may use, and how)

We study the reference tools to understand the **job** and the **user's workflow**, then design our own solution. The rule in `CLAUDE.md` stays: never copy or decompile DiRoots (or any other vendor's) code, XAML, icons, texts or templates.

## Allowed sources
1. **Public documentation and videos** of the reference tools (e.g. the DiRoots One user guides). Use them for *what* a feature does; write our specs in our own words.
2. **Black-box behaviour**: run the reference tool in Revit on our own test models and observe results — files it writes (e.g. an exported workbook's structure), changes in the model, timings, error messages. Record findings in `/test-reports/reference/`.
3. **Static metadata already collected** (readable type/enum names, library list) — summarised in `docs/06_REA_FINDINGS.md` and the project notes. No further unpacking of obfuscated code.
4. **Revit API documentation**, Autodesk samples, The Building Coder, open-source Revit projects with compatible licences (MIT/Apache/BSD) — check the licence before reusing any snippet and note the source in a comment.

## Not allowed
- Decompiling, de-obfuscating or disassembling the reference tools' assemblies, or reading their BAML/XAML resources.
- Copying their UI texts, icons, screenshots, Excel templates or VBA macros.
- Bypassing their licensing or using their API keys/secrets found in binaries.

## Why
The owner wants a product he can keep, extend and possibly distribute. Building from specs + public behaviour keeps the code base clearly ours (clean-room), avoids licence disputes, and the hard parts are standard Revit API anyway.

## Where the current knowledge lives
- `docs/06_REA_FINDINGS.md` — DocumentLink-related findings.
- claude.ai project "Revit Eklenti": `Diroots/inceleme-ozeti.md`, `Diroots/ozellik-yuzeyi.md`, `Diroots/kilavuz-ozeti.md` (feature lists for all five tools).
- Module specs `10…40` in this folder already include those findings, rewritten as our requirements.
