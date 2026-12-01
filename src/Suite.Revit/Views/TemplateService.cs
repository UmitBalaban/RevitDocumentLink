using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>A view template row (View Templates tab).</summary>
public sealed record TemplateInfo(long Id, string Name, string ViewType, string ViewTypeLabel, string Discipline, int UsedBy);

/// <summary>One transferable setting of a template: a template parameter, or a special group (V/G categories, filters).</summary>
public sealed record TemplateSetting(string Key, string Label, string Kind)
{
    public bool Copyable => Kind != TemplateService.NotAvailable;
}

/// <summary>View Templates + Template Transfer (docs/suite/20 cl. 2–3). API context.</summary>
public static class TemplateService
{
    public const string VgKey = "VG", FiltersKey = "FILTERS", LinksKey = "LINKS";

    public static List<TemplateInfo> ReadTemplates(Document doc)
    {
        var views = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().ToList();
        var used = views.Where(v => !v.IsTemplate && v.ViewTemplateId != ElementId.InvalidElementId)
            .GroupBy(v => v.ViewTemplateId.Id()).ToDictionary(g => g.Key, g => g.Count());
        return views.Where(v => v.IsTemplate)
            .Select(v => new TemplateInfo(v.Id.Id(), v.Name, v.ViewType.ToString(), ViewService.Label(v.ViewType),
                v.get_Parameter(BuiltInParameter.VIEW_DISCIPLINE) is { } p && Enum.IsDefined(typeof(ViewDiscipline), p.AsInteger())
                    ? ((ViewDiscipline)p.AsInteger()).ToString() : "",
                used.TryGetValue(v.Id.Id(), out var n) ? n : 0))
            .OrderBy(t => t.ViewTypeLabel).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Settings a template carries: V/G categories, filters, and every template parameter by name.</summary>
    public static List<TemplateSetting> ReadSettings(Document doc, long templateId)
    {
        var t = doc.GetElement(templateId.ToElementId()) as View ?? throw new InvalidOperationException("template not found");
        var list = new List<TemplateSetting>();
        if (t.AreGraphicsOverridesAllowed()) // schedule templates have no V/G
        {
            list.Add(new(VgKey, "Visibility/Graphics – model, annotation, analytical and import categories (visibility + overrides)", "V/G"));
            list.Add(new(FiltersKey, $"Filters ({t.GetFilters().Count}) – with their overrides and visibility", "V/G"));
#if REVIT2024_OR_GREATER
            list.Add(new(LinksKey, "Revit Links – display settings per link (by host view, by linked view, custom)", "V/G"));
#else
            list.Add(new(LinksKey, "Revit Links – display settings per link (needs Revit 2024 or newer)", NotAvailable));
#endif
        }
        foreach (var id in t.GetTemplateParameterIds())
        {
            var raw = id.Id();
            if (VgGroup.Contains(raw)) continue; // covered by the V/G and Filters rows above
            var p = FindParam(t, id);
            if (p is not null) { list.Add(new TemplateSetting(raw.ToString(), p.Definition.Name, "Parameter")); continue; }
            // Template settings that are not parameters (Model Display, View Range, Color Scheme…): label from Revit.
            string label;
            try { label = LabelUtils.GetLabelFor((BuiltInParameter)(int)raw); } catch { label = raw.ToString(); }
            list.Add(Special.Contains(raw)
                ? new TemplateSetting(raw.ToString(), label, "Display")
                : new TemplateSetting(raw.ToString(), $"{label} – not reachable through the Revit API, copy it in Revit", NotAvailable));
        }
        return list.GroupBy(s => s.Key).Select(g => g.First())
            .OrderBy(s => s.Kind switch { "V/G" => 0, "Display" => 1, "Parameter" => 2, _ => 3 }).ThenBy(s => s.Label).ToList();
    }

    public const string NotAvailable = "Not available";

    private static long B(BuiltInParameter p) => (long)(int)p;

    /// <summary>V/G template settings handled by the V/G and Filters rows.</summary>
    private static readonly HashSet<long> VgGroup = new()
    {
        B(BuiltInParameter.VIS_GRAPHICS_MODEL), B(BuiltInParameter.VIS_GRAPHICS_ANNOTATION), B(BuiltInParameter.VIS_GRAPHICS_ANALYTICAL_MODEL),
        B(BuiltInParameter.VIS_GRAPHICS_IMPORT), B(BuiltInParameter.VIS_GRAPHICS_FILTERS),
    };

    /// <summary>Non-parameter template settings we can copy with dedicated API calls.</summary>
    private static readonly HashSet<long> Special = new()
    {
        B(BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_MODEL), B(BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_SKETCHY_LINES),
        B(BuiltInParameter.PLAN_VIEW_RANGE), B(BuiltInParameter.VIEW_SCHEMA_SETTING_FOR_BUILDING),
        B(BuiltInParameter.VIEW_SCHEMA_SETTING_FOR_SYSTEM_TEMPLATE),
    };

    /// <summary>Copies one of the <see cref="Special"/> settings; returns a short result text.</summary>
    private static string CopySpecial(Document doc, View src, View dst, long raw)
    {
        if (raw == B(BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_MODEL)) { dst.SetViewDisplayModel(src.GetViewDisplayModel()); return "model display copied"; }
        if (raw == B(BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_SKETCHY_LINES)) { dst.SetSketchyLines(src.GetSketchyLines()); return "sketchy lines copied"; }
        if (raw == B(BuiltInParameter.PLAN_VIEW_RANGE))
        {
            if (src is not ViewPlan sp || dst is not ViewPlan dp) throw new InvalidOperationException("view range exists on plan templates only");
            dp.SetViewRange(sp.GetViewRange());
            return "view range copied";
        }
        // Color schemes: one per category that can have one.
        var n = 0;
        foreach (Category c in doc.Settings.Categories)
        {
            try
            {
                var scheme = src.GetColorFillSchemeId(c.Id);
                if (scheme == dst.GetColorFillSchemeId(c.Id)) continue;
                dst.SetColorFillSchemeId(c.Id, scheme);
                n++;
            }
            catch { /* category can't carry a color scheme in this view type */ }
        }
        return $"{n} color schemes copied";
    }

    private static Parameter? FindParam(View v, ElementId id)
    {
        var raw = id.Id();
        if (raw < 0) return v.get_Parameter((BuiltInParameter)(int)raw);
        foreach (Parameter p in v.Parameters) if (p.Id == id) return p;
        return null;
    }

    /// <summary>How filters are copied (docs/suite/20 cl. 3).</summary>
    public static class FilterMode
    {
        public const string AddNew = "Add new only";
        public const string AddOverwrite = "Add + overwrite";
        public const string ReplaceAll = "Replace all";
        public static readonly string[] All = { AddOverwrite, AddNew, ReplaceAll };
    }

    /// <summary>Which V/G categories and filters are copied; null = all.</summary>
    public sealed class TransferOptions
    {
        public HashSet<long>? Categories { get; init; }
        public HashSet<long>? Filters { get; init; }
        public string FilterMode { get; init; } = TemplateService.FilterMode.AddOverwrite;
    }

    /// <summary>Top-level categories whose V/G the source template controls, labelled "Model · Walls".</summary>
    public static List<(long Id, string Label)> VgCategories(Document doc, long templateId)
    {
        var src = doc.GetElement(templateId.ToElementId()) as View;
        if (src is null || !src.AreGraphicsOverridesAllowed()) return new();
        var list = new List<(long, string)>();
        foreach (Category c in doc.Settings.Categories)
        {
            if (!src.CanCategoryBeHidden(c.Id)) continue;
            var group = c.CategoryType switch
            {
                CategoryType.Model => c.BuiltInCategory == BuiltInCategory.INVALID ? "Imports" : "Model",
                CategoryType.Annotation => "Annotation",
                CategoryType.AnalyticalModel => "Analytical",
                _ => "Other",
            };
            list.Add((c.Id.Id(), $"{group} · {c.Name}"));
        }
        return list.OrderBy(l => l.Item2, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Filters of the source template in their order.</summary>
    public static List<(long Id, string Name)> TemplateFilters(Document doc, long templateId) =>
        doc.GetElement(templateId.ToElementId()) is View src && src.AreGraphicsOverridesAllowed()
            ? src.GetOrderedFilters().Select(f => (f.Id(), doc.GetElement(f)?.Name ?? f.Id().ToString())).ToList()
            : new();

    /// <summary>Copies the chosen settings from the source template to each destination template; one Undo.</summary>
    public static List<ReportRow> Transfer(Document doc, long sourceId, IReadOnlyList<long> destinationIds, IReadOnlyCollection<string> keys, TransferOptions? options = null)
    {
        options ??= new TransferOptions();
        var report = new List<ReportRow>();
        var src = doc.GetElement(sourceId.ToElementId()) as View ?? throw new InvalidOperationException("source template not found");
        using var t = new Transaction(doc, "DocumentLink: template transfer");
        t.Start();
        foreach (var did in destinationIds)
        {
            if (doc.GetElement(did.ToElementId()) is not View dst || !dst.IsTemplate) { report.Add(new ReportRow($"template {did}", "skip", ReportResult.Error, "not a view template")); continue; }
            if (dst.Id == src.Id) continue;
            var dstIds = new HashSet<long>(dst.GetTemplateParameterIds().Select(i => i.Id()));
            foreach (var key in keys)
            {
                try
                {
                    if ((key is VgKey or FiltersKey or LinksKey) && !dst.AreGraphicsOverridesAllowed())
                        report.Add(new ReportRow(dst.Name, key == VgKey ? "V/G" : "Filters", ReportResult.Warning, "this view type has no Visibility/Graphics"));
                    else if (key == VgKey) report.Add(CopyCategories(doc, src, dst, options.Categories));
                    else if (key == FiltersKey) report.Add(CopyFilters(src, dst, options));
                    else if (key == LinksKey) report.Add(CopyLinks(doc, src, dst));
                    else
                    {
                        var id = long.Parse(key).ToElementId();
                        if (Special.Contains(id.Id()))
                        {
                            string label;
                            try { label = LabelUtils.GetLabelFor((BuiltInParameter)(int)id.Id()); } catch { label = key; }
                            if (!dstIds.Contains(id.Id())) { report.Add(new ReportRow(dst.Name, label, ReportResult.Warning, "this template type has no such setting – not forced")); continue; }
                            report.Add(new ReportRow(dst.Name, label, ReportResult.Ok, CopySpecial(doc, src, dst, id.Id())));
                            continue;
                        }
                        var sp = FindParam(src, id);
                        if (sp is null)
                        {
                            string label;
                            try { label = LabelUtils.GetLabelFor((BuiltInParameter)(int)id.Id()); } catch { label = key; }
                            report.Add(new ReportRow(dst.Name, label, ReportResult.Warning, "not reachable through the Revit API – copy it in Revit"));
                            continue;
                        }
                        if (!dstIds.Contains(id.Id()) || FindParam(dst, id) is not { } dp)
                        { report.Add(new ReportRow(dst.Name, sp?.Definition.Name ?? key, ReportResult.Warning, "this template type has no such setting – not forced")); continue; }
                        if (sp is null) continue;
                        if (dp.IsReadOnly) { report.Add(new ReportRow(dst.Name, dp.Definition.Name, ReportResult.Warning, "read-only on the destination")); continue; }
                        CopyValue(sp, dp);
                        report.Add(new ReportRow(dst.Name, dp.Definition.Name, ReportResult.Ok, sp.AsValueString() ?? sp.AsString() ?? ""));
                    }
                }
                catch (Exception ex) { report.Add(new ReportRow(dst.Name, key, ReportResult.Error, ex.Message)); }
            }
        }
        t.Commit();
        return report;
    }

    private static void CopyValue(Parameter s, Parameter d)
    {
        switch (s.StorageType)
        {
            case StorageType.Integer: d.Set(s.AsInteger()); break;
            case StorageType.Double: d.Set(s.AsDouble()); break;
            case StorageType.String: d.Set(s.AsString() ?? ""); break;
            case StorageType.ElementId: d.Set(s.AsElementId()); break;
        }
    }

    /// <summary>Category visibility and graphic overrides for every category the destination can show.</summary>
    private static ReportRow CopyCategories(Document doc, View src, View dst, HashSet<long>? only)
    {
        int n = 0, skipped = 0;
        foreach (Category c in doc.Settings.Categories)
        {
            if (only is not null && !only.Contains(c.Id.Id())) continue; // sub-categories follow their parent
            foreach (var cat in new[] { c }.Concat(c.SubCategories.Cast<Category>()))
            {
                var id = cat.Id;
                if (!src.CanCategoryBeHidden(id) || !dst.CanCategoryBeHidden(id)) { skipped++; continue; }
                try
                {
                    dst.SetCategoryHidden(id, src.GetCategoryHidden(id));
                    dst.SetCategoryOverrides(id, src.GetCategoryOverrides(id));
                    n++;
                }
                catch { skipped++; }
            }
        }
        return new ReportRow(dst.Name, "V/G categories", ReportResult.Ok, $"{n} categories / sub-categories copied, {skipped} not applicable");
    }

    /// <summary>
    /// Filters with the source's overrides and visibility. Add + overwrite: add missing, overwrite existing, keep the destination's own;
    /// Add new only: existing filters untouched; Replace all: the destination ends with exactly the (chosen) source filters in source order.
    /// </summary>
    private static ReportRow CopyFilters(View src, View dst, TransferOptions o)
    {
        var n = 0;
        var removed = 0;
        var chosen = src.GetOrderedFilters().Where(f => o.Filters is null || o.Filters.Contains(f.Id())).ToList();
        if (o.FilterMode == FilterMode.ReplaceAll)
            foreach (var f in dst.GetFilters()) { dst.RemoveFilter(f); removed++; }
        foreach (var f in chosen)
        {
            var had = dst.IsFilterApplied(f);
            if (had && o.FilterMode == FilterMode.AddNew) continue;
            if (!had) dst.AddFilter(f);
            dst.SetFilterOverrides(f, src.GetFilterOverrides(f));
            dst.SetFilterVisibility(f, src.GetFilterVisibility(f));
#if REVIT2024_OR_GREATER
            dst.SetIsFilterEnabled(f, src.GetIsFilterEnabled(f));
#endif
            n++;
        }
        return new ReportRow(dst.Name, "filters", ReportResult.Ok, $"{o.FilterMode}: {n} filters copied with overrides" + (removed > 0 ? $", {removed} removed first" : ""));
    }

    /// <summary>Revit link display settings (per link type and instance) copied from the source.</summary>
    private static ReportRow CopyLinks(Document doc, View src, View dst)
    {
#if REVIT2024_OR_GREATER
        var set = 0;
        var ids = new FilteredElementCollector(doc).OfClass(typeof(RevitLinkType)).ToElementIds()
            .Concat(new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).ToElementIds());
        foreach (var id in ids)
        {
            // GetLinkOverrides returns the effective settings ("by host view" when none were set), so the source always wins.
            if (src.GetLinkOverrides(id) is { } s) { dst.SetLinkOverrides(id, s); set++; }
        }
        return new ReportRow(dst.Name, "Revit links", ReportResult.Ok, $"{set} link settings copied");
#else
        return new ReportRow(dst.Name, "Revit links", ReportResult.Warning, "needs Revit 2024 or newer");
#endif
    }

    /// <summary>View templates can't be duplicated with View.Duplicate; copying the element works (Revit adds a number to the name).</summary>
    public static ElementId DuplicateTemplate(Document doc, View template) =>
        ElementTransformUtils.CopyElements(doc, new List<ElementId> { template.Id }, doc, Transform.Identity, new CopyPasteOptions()).First();

    // ---------- View Templates tab actions ----------

    public static List<ReportRow> Apply(Document doc, IReadOnlyList<(long Id, string? NewName, bool Delete, bool Duplicate)> items)
    {
        var report = new List<ReportRow>();
        using var t = new Transaction(doc, "DocumentLink: view templates");
        t.Start();
        foreach (var (id, newName, delete, duplicate) in items.Where(i => i.Duplicate))
        {
            try
            {
                var v = (View)doc.GetElement(id.ToElementId());
                var copy = (View)doc.GetElement(DuplicateTemplate(doc, v));
                if (!string.IsNullOrEmpty(newName)) copy.Name = newName;
                report.Add(new ReportRow(copy.Name ?? "", "duplicated", ReportResult.Ok, $"from {v.Name}"));
            }
            catch (Exception ex) { report.Add(new ReportRow($"template {id}", "duplicate failed", ReportResult.Error, ex.Message)); }
        }
        // Two-pass rename for swaps.
        var renames = items.Where(i => !i.Duplicate && !i.Delete && !string.IsNullOrEmpty(i.NewName))
            .Select(i => (View: doc.GetElement(i.Id.ToElementId()) as View, i.NewName)).Where(x => x.View is not null && x.View.Name != x.NewName).ToList();
        var k = 0;
        foreach (var (v, _) in renames) { try { v!.Name = $"DL tmp {DateTime.Now:HHmmssfff} {k++}"; } catch { /* reported below */ } }
        foreach (var (v, name) in renames)
        {
            try { v!.Name = name!; report.Add(new ReportRow(name!, "renamed", ReportResult.Ok)); }
            catch (Exception ex) { report.Add(new ReportRow(name!, "rename failed", ReportResult.Error, ex.Message)); }
        }
        foreach (var (id, _, _, _) in items.Where(i => i.Delete))
        {
            var name = doc.GetElement(id.ToElementId())?.Name ?? id.ToString();
            try { doc.Delete(id.ToElementId()); report.Add(new ReportRow(name, "deleted", ReportResult.Ok, "views using it keep their settings, without template")); }
            catch (Exception ex) { report.Add(new ReportRow(name, "delete failed", ReportResult.Error, ex.Message)); }
        }
        t.Commit();
        return report;
    }
}
