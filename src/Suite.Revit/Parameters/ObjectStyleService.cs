using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Object Styles (Project Standards): read every category / subcategory and write edited rows back in one Undo. API context.</summary>
public static class ObjectStyleService
{
    public static List<ObjectStyleRow> Read(Document doc)
    {
        var patterns = PatternNames(doc);
        var rows = new List<ObjectStyleRow>();
        foreach (Category c in doc.Settings.Categories)
        {
            var kind = Kind(c);
            if (kind is null) continue;
            rows.Add(Row(c, kind, c.Name, "", patterns));
            foreach (Category s in c.SubCategories)
                rows.Add(Row(s, kind, c.Name, s.Name, patterns));
        }
        return rows.OrderBy(r => r.Kind).ThenBy(r => r.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.Subcategory, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string? Kind(Category c) => c.CategoryType switch
    {
        CategoryType.Model => c.BuiltInCategory == BuiltInCategory.INVALID ? "Imported" : "Model",
        CategoryType.Annotation => "Annotation",
        CategoryType.AnalyticalModel => "Analytical",
        _ => null,
    };

    private static ObjectStyleRow Row(Category c, string kind, string category, string sub, Dictionary<long, string> patterns)
    {
        // Some categories report 0 or -1 (crop boundaries, viewports, symbols): no editable line weight.
        static int? W(int? w) => w is >= 1 and <= 16 ? w : null;
        var cut = W(c.GetLineWeight(GraphicsStyleType.Cut));
        var color = c.LineColor;
        var pid = c.GetLinePatternId(GraphicsStyleType.Projection);
        var hasMaterial = c.CategoryType == CategoryType.Model;
        return new ObjectStyleRow
        {
            Id = c.Id.Id(), Kind = kind, Category = category, Subcategory = sub,
            Projection = W(c.GetLineWeight(GraphicsStyleType.Projection)),
            Cut = cut, HasCut = cut is not null,
            Color = color is { IsValid: true } ? ObjectStyleText.Color(color.Red, color.Green, color.Blue) : "",
            Pattern = pid == LinePatternElement.GetSolidPatternId() || pid == ElementId.InvalidElementId ? ObjectStyleText.Solid
                : patterns.TryGetValue(pid.Id(), out var n) ? n : "",
            Material = hasMaterial ? c.Material?.Name ?? "" : "",
            HasMaterial = hasMaterial,
        };
    }

    private static Dictionary<long, string> PatternNames(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).ToDictionary(e => e.Id.Id(), e => e.Name);

    /// <summary>Line pattern names for the dropdown ("Solid" first).</summary>
    public static List<string> Patterns(Document doc) =>
        new[] { ObjectStyleText.Solid }.Concat(PatternNames(doc).Values.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase)).ToList();

    public static List<string> Materials(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(Material)).Select(m => m.Name).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>
    /// Writes the rows that differ from the model (matched by Id). Bad values are reported and skipped; everything else
    /// goes into one transaction. Item = "Category / Subcategory".
    /// </summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<ObjectStyleRow> edited, IReadOnlyList<ObjectStyleRow>? lineStyles = null)
    {
        var report = new List<ReportRow>();
        var current = Read(doc).ToDictionary(r => r.Id);
        var patterns = new FilteredElementCollector(doc).OfClass(typeof(LinePatternElement)).ToDictionary(e => e.Name, e => e.Id, StringComparer.OrdinalIgnoreCase);
        var materials = new FilteredElementCollector(doc).OfClass(typeof(Material)).Cast<Material>()
            .GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        using var t = new Transaction(doc, "DocumentLink: object styles");
        t.Start();
        var all = edited.ToList();
        if (lineStyles is not null) all.AddRange(PrepareLineStyles(doc, lineStyles, current, report));
        foreach (var e in all)
        {
            if (!current.TryGetValue(e.Id, out var now)) { report.Add(new ReportRow($"{e.Category} / {e.Subcategory}".TrimEnd(' ', '/'), "skipped", ReportResult.Warning, "category not in this model")); continue; }
            var label = now.Subcategory.Length == 0 ? now.Category : $"{now.Category} / {now.Subcategory}";
            var cat = Category.GetCategory(doc, e.Id.ToElementId());
            if (cat is null) continue;
            void Try(string what, Action set)
            {
                try { set(); report.Add(new ReportRow(label, $"{what} set", ReportResult.Ok)); }
                catch (Exception ex) { report.Add(new ReportRow(label, $"{what} not set", ReportResult.Error, ex.Message)); }
            }
            if (e.Projection != now.Projection && e.Projection is { } p) Try("projection weight", () => cat.SetLineWeight(p, GraphicsStyleType.Projection));
            if (e.Cut != now.Cut && e.Cut is { } cw)
            {
                if (!now.HasCut) report.Add(new ReportRow(label, "cut weight", ReportResult.Warning, "this category has no cut line weight"));
                else Try("cut weight", () => cat.SetLineWeight(cw, GraphicsStyleType.Cut));
            }
            if (!string.Equals(e.Color, now.Color, StringComparison.OrdinalIgnoreCase) && e.Color.Length > 0)
            {
                if (ObjectStyleText.ParseColor(e.Color) is { } rgb) Try("colour", () => cat.LineColor = new Color(rgb.R, rgb.G, rgb.B));
                else report.Add(new ReportRow(label, "colour", ReportResult.Error, $"'{e.Color}' is not a colour (use RGB 000-128-255)"));
            }
            if (!string.Equals(e.Pattern, now.Pattern, StringComparison.OrdinalIgnoreCase) && e.Pattern.Length > 0)
            {
                if (e.Pattern.Equals(ObjectStyleText.Solid, StringComparison.OrdinalIgnoreCase)) Try("line pattern", () => cat.SetLinePatternId(LinePatternElement.GetSolidPatternId(), GraphicsStyleType.Projection));
                else if (patterns.TryGetValue(e.Pattern, out var pid)) Try("line pattern", () => cat.SetLinePatternId(pid, GraphicsStyleType.Projection));
                else report.Add(new ReportRow(label, "line pattern", ReportResult.Error, $"no line pattern '{e.Pattern}' in this model"));
            }
            if (now.HasMaterial && !string.Equals(e.Material, now.Material, StringComparison.OrdinalIgnoreCase))
            {
                if (e.Material.Length == 0) Try("material", () => cat.Material = null);
                else if (materials.TryGetValue(e.Material, out var m)) Try("material", () => cat.Material = m);
                else report.Add(new ReportRow(label, "material", ReportResult.Error, $"no material '{e.Material}' in this model"));
            }
        }
        t.Commit();
        if (report.Count == 0) report.Add(new ReportRow("Object Styles", "nothing changed", ReportResult.Ok));
        return report;
    }

    /// <summary>
    /// Line Styles sheet rows: a row without Id (or with an Id that is not a line style) names a line style; a missing one is
    /// created as a Lines subcategory. Returns the rows with their real Ids. Inside the caller's transaction.
    /// </summary>
    private static IEnumerable<ObjectStyleRow> PrepareLineStyles(Document doc, IReadOnlyList<ObjectStyleRow> rows,
        Dictionary<long, ObjectStyleRow> current, List<ReportRow> report)
    {
        var lines = Category.GetCategory(doc, BuiltInCategory.OST_Lines);
        var byName = new Dictionary<string, Category>(StringComparer.OrdinalIgnoreCase);
        foreach (Category s in lines.SubCategories) byName[s.Name] = s;
        var patterns = PatternNames(doc);
        var result = new List<ObjectStyleRow>();
        foreach (var r in rows)
        {
            if (r.Id != 0 && current.TryGetValue(r.Id, out var now) && now.Category == LineStyleTable.Lines)
            {
                if (!string.Equals(now.Subcategory, r.Subcategory, StringComparison.Ordinal))
                    report.Add(new ReportRow($"Lines / {now.Subcategory}", "name", ReportResult.Warning, $"renaming line styles is not supported – '{r.Subcategory}' ignored"));
                result.Add(r);
                continue;
            }
            var label = $"Lines / {r.Subcategory}";
            if (!byName.TryGetValue(r.Subcategory, out var cat))
            {
                try
                {
                    cat = doc.Settings.Categories.NewSubcategory(lines, r.Subcategory);
                    byName[r.Subcategory] = cat;
                    current[cat.Id.Id()] = Row(cat, "Model", LineStyleTable.Lines, cat.Name, patterns);
                    report.Add(new ReportRow(label, "line style created", ReportResult.Ok));
                }
                catch (Exception ex) { report.Add(new ReportRow(label, "line style not created", ReportResult.Error, ex.Message)); continue; }
            }
            result.Add(new ObjectStyleRow
            {
                Id = cat.Id.Id(), Kind = r.Kind, Category = LineStyleTable.Lines, Subcategory = cat.Name,
                Projection = r.Projection, Color = r.Color, Pattern = r.Pattern,
            });
        }
        return result;
    }
}
