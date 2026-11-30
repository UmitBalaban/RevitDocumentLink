# 20 — ViewManager (views, view templates, template transfer, view range, align views)

Job: manage all views and view templates of the project from one window, copy template settings between templates, change view ranges in bulk, and align viewports across sheets.

Window *Views* (modeless) with tabs **Views**, **View Templates**, **Template Transfer**, **View Range**. Separate window **Align Views** (own ribbon button).

## 1. Views tab
- Table of all views (no templates, no sheets): name, type, plus chosen columns. Filter by view type (All / Floor Plan / Ceiling / Section / Elevation / 3D / Drafting / Legend / Schedule / …), discipline, set, "placed on sheet" yes/no, search.
- **Editable properties in cells** (dropdowns with names, never ids): view template, scope box, detail level, visual style, discipline, scale, phase, phase filter, far clipping, sub-discipline, browser organisation parameters, title on sheet; any other writable view parameter via column chooser (value rules from `docs/08_VALUE_RULES.md`).
- Row actions: Open, Duplicate (none / with detailing / as dependent — not from a dependent view), Delete, Apply view template, Remove view template.
- Batch: duplicate, delete, rename, build name, apply/remove template, add to set.
- Excel round-trip (names and editable properties; the file can be imported into another project as a template where names match).

## 2. View Templates tab
- Table of view templates: name, view type, discipline, number of views using it ("has associated views" filter).
- Actions: open Revit's template editor for the highlighted template, duplicate, delete (warn if used), rename, build name; filters by discipline and view type; "checked only".

## 3. Template Transfer tab
- Source template (search) → list of its settings (what `View.GetTemplateParameterIds()` exposes plus V/G overrides, filters, view range where applicable) with checkboxes, search, "checked only".
- Destination templates (multi-select, discipline/type filter, "checked only").
- Apply copies the checked settings; settings that do not exist on a destination template are reported, not forced.
- Also: copy templates between **open documents** (choose source document) — our improvement.

## 4. View Range tab
- Table of plan views (floor/ceiling/structural/area) with the six view-range values (top/cut/bottom/depth: level + offset) shown as *Level name + offset in display units*.
- Edit per row or batch-set (choose which of the values to change, relative or absolute offset). Views controlled by a template show the template's value read-only and offer "edit template instead".

## 5. Align Views (separate window)
- **Reference**: sheet + view on it; preselect the active sheet and its first viewport if the active view is a sheet.
- **Mode**
  - *By viewport position on sheet* — works for every view type.
  - *By model coordinates* — plan-type views only: the target viewport is moved so the same model point lands at the same sheet point as on the reference (uses each view's model-to-sheet transform); falls back to viewport position for non-matching views and says so in the report.
- **Options**: apply the reference's scope box to targets; align the viewport title (position, length — where the API allows in the given Revit version; disabled with a tooltip where not).
- **Targets**: Project-Browser-style tree of sheets → viewports, set filter, search, "similar views only" (same view family; plan types count as one family; scale must match except drafting views), "checked only".
- Report: aligned, aligned by fallback mode, not aligned (+ reason), scope box / title not applied (+ reason).

## Our improvements over the reference tool
- Edit view properties directly in the grid (not only names) with Revit-style dropdowns.
- Template transfer across documents, and a diff view "what will change" before Apply.
- View-range editing shows levels by name and offsets in project units with relative edits.
- Align Views can save the reference + options as a profile to re-run after sheets change.

## Acceptance (summary, details in 60)
Rename 200 views with a builder recipe and apply a template to 100 views in one Apply ≤ 30 s; template transfer of V/G + filters to 5 templates verified in Revit's dialog; align 30 plan viewports by model coordinates within 1 mm.
