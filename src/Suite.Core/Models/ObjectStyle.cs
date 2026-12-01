using System.Text.RegularExpressions;

namespace DocumentLink.Core.Models;

/// <summary>One row of Object Styles (a category or a subcategory) as Revit's Object Styles dialog shows it.</summary>
public sealed class ObjectStyleRow
{
    public long Id { get; set; }
    /// <summary>"Model", "Annotation", "Analytical" or "Imported".</summary>
    public string Kind { get; set; } = "";
    public string Category { get; set; } = "";
    /// <summary>"" for the category itself.</summary>
    public string Subcategory { get; set; } = "";
    public int? Projection { get; set; }
    /// <summary>null when the category has no cut line weight.</summary>
    public int? Cut { get; set; }
    public bool HasCut { get; set; }
    /// <summary>"RGB 000-128-255", the way Revit shows colours.</summary>
    public string Color { get; set; } = "";
    public string Pattern { get; set; } = "";
    public string Material { get; set; } = "";
    public bool HasMaterial { get; set; }
}

public static class ObjectStyleText
{
    public const string Solid = "Solid";

    public static string Color(byte r, byte g, byte b) => $"RGB {r:000}-{g:000}-{b:000}";

    private static readonly Regex ThreeNumbers = new(@"^\D*(\d{1,3})\D+(\d{1,3})\D+(\d{1,3})\D*$", RegexOptions.CultureInvariant);

    /// <summary>Accepts "RGB 000-128-255", "0,128,255", "0 128 255", "#0080FF".</summary>
    public static (byte R, byte G, byte B)? ParseColor(string text)
    {
        var s = text.Trim();
        if (s.StartsWith("#") && s.Length == 7 &&
            int.TryParse(s.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out var hex))
            return ((byte)(hex >> 16), (byte)(hex >> 8 & 0xFF), (byte)(hex & 0xFF));
        var m = ThreeNumbers.Match(s);
        if (!m.Success) return null;
        var v = new int[3];
        for (var i = 0; i < 3; i++) { v[i] = int.Parse(m.Groups[i + 1].Value); if (v[i] > 255) return null; }
        return ((byte)v[0], (byte)v[1], (byte)v[2]);
    }

    /// <summary>Line weight 1..16 (blank = null).</summary>
    public static bool TryWeight(string text, out int? weight)
    {
        weight = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (int.TryParse(text.Trim(), out var w) && w is >= 1 and <= 16) { weight = w; return true; }
        return false;
    }
}

/// <summary>Object Styles ⇄ plain workbook (GridExcel): one row per category / subcategory, Id read-only.</summary>
public static class ObjectStyleTable
{
    public const string Sheet = "Object Styles";
    public const string HId = "Id", HKind = "Kind", HCategory = "Category", HSub = "Subcategory", HProj = "Projection", HCut = "Cut",
        HColor = "Line Color", HPattern = "Line Pattern", HMaterial = "Material";

    public static (List<Excel.GridColumn> Columns, List<string[]> Rows) ToGrid(IEnumerable<ObjectStyleRow> rows, IReadOnlyList<string> patterns, IReadOnlyList<string> materials)
    {
        var weights = Enumerable.Range(1, 16).Select(i => i.ToString()).ToList();
        var cols = new List<Excel.GridColumn>
        {
            new(HId, ReadOnly: true, Width: 11), new(HKind, ReadOnly: true, Width: 11), new(HCategory, ReadOnly: true, Width: 30),
            new(HSub, ReadOnly: true, Width: 30), new(HProj, weights, Width: 11), new(HCut, weights, Width: 9), new(HColor, Width: 17),
            new(HPattern, patterns.ToList(), Width: 20), new(HMaterial, materials.ToList(), Width: 26),
        };
        var data = rows.Select(r => new[]
        {
            r.Id.ToString(), r.Kind, r.Category, r.Subcategory, r.Projection?.ToString() ?? "", r.HasCut ? r.Cut?.ToString() ?? "" : "",
            r.Color, r.Pattern, r.HasMaterial ? r.Material : "",
        }).ToList();
        return (cols, data);
    }

    /// <summary>Rows read back by header; bad line weights are reported and left as they are.</summary>
    public static (List<ObjectStyleRow> Rows, List<string> Problems) FromGrid(IEnumerable<Dictionary<string, string>> grid)
    {
        var rows = new List<ObjectStyleRow>();
        var problems = new List<string>();
        foreach (var x in grid)
        {
            string Get(string h) => x.TryGetValue(h, out var v) ? v : "";
            if (!long.TryParse(Get(HId), out var id)) continue;
            var label = Get(HSub).Length == 0 ? Get(HCategory) : $"{Get(HCategory)} / {Get(HSub)}";
            int? Weight(string h)
            {
                if (ObjectStyleText.TryWeight(Get(h), out var w)) return w;
                problems.Add($"{label}: {h} '{Get(h)}' is not a line weight 1-16 – skipped");
                return null;
            }
            rows.Add(new ObjectStyleRow
            {
                Id = id, Kind = Get(HKind), Category = Get(HCategory), Subcategory = Get(HSub),
                Projection = Weight(HProj), Cut = Weight(HCut), Color = Get(HColor).Trim(), Pattern = Get(HPattern).Trim(), Material = Get(HMaterial).Trim(),
            });
        }
        return (rows, problems);
    }
}

/// <summary>
/// Line Styles (subcategories of Lines) ⇄ workbook. A row without Id is a new line style: import creates it.
/// </summary>
public static class LineStyleTable
{
    public const string Sheet = "Line Styles";
    public const string Lines = "Lines";
    public const string HId = "Id", HName = "Line Style", HWeight = "Line Weight", HColor = "Line Color", HPattern = "Line Pattern";

    /// <summary>Line styles are the Lines subcategories of the Object Styles rows.</summary>
    public static IEnumerable<ObjectStyleRow> Of(IEnumerable<ObjectStyleRow> objectStyles) =>
        objectStyles.Where(r => r.Category == Lines && r.Subcategory.Length > 0);

    public static (List<Excel.GridColumn> Columns, List<string[]> Rows) ToGrid(IEnumerable<ObjectStyleRow> objectStyles, IReadOnlyList<string> patterns)
    {
        var cols = new List<Excel.GridColumn>
        {
            new(HId, ReadOnly: true, Width: 11), new(HName, Width: 34),
            new(HWeight, Enumerable.Range(1, 16).Select(i => i.ToString()).ToList(), Width: 12),
            new(HColor, Width: 17), new(HPattern, patterns.ToList(), Width: 22),
        };
        var data = Of(objectStyles).Select(r => new[] { r.Id.ToString(), r.Subcategory, r.Projection?.ToString() ?? "", r.Color, r.Pattern }).ToList();
        return (cols, data);
    }

    /// <summary>Rows read back; Id 0 = new line style. Bad weights are reported and left as they are.</summary>
    public static (List<ObjectStyleRow> Rows, List<string> Problems) FromGrid(IEnumerable<Dictionary<string, string>> grid)
    {
        var rows = new List<ObjectStyleRow>();
        var problems = new List<string>();
        foreach (var x in grid)
        {
            string Get(string h) => x.TryGetValue(h, out var v) ? v.Trim() : "";
            var name = Get(HName);
            if (name.Length == 0) continue;
            long.TryParse(Get(HId), out var id);
            if (!ObjectStyleText.TryWeight(Get(HWeight), out var w)) problems.Add($"{Lines} / {name}: {HWeight} '{Get(HWeight)}' is not a line weight 1-16 – skipped");
            rows.Add(new ObjectStyleRow { Id = id, Kind = "Model", Category = Lines, Subcategory = name, Projection = w, Color = Get(HColor), Pattern = Get(HPattern) });
        }
        return (rows, problems);
    }
}

/// <summary>Families sheet of the Project Standards workbook: every loaded family type, read-only.</summary>
public static class FamilyListTable
{
    public const string Sheet = "Families";

    public static (List<Excel.GridColumn> Columns, List<string[]> Rows) ToGrid(IEnumerable<(string Category, string Family, string Type, int Instances, bool InPlace)> types)
    {
        var cols = new[] { ("Category", 26.0), ("Family", 40.0), ("Type", 34.0), ("Instances", 11.0), ("In-place", 10.0) }
            .Select(c => new Excel.GridColumn(c.Item1, ReadOnly: true, Width: c.Item2)).ToList();
        var data = types.OrderBy(t => t.Category, StringComparer.CurrentCultureIgnoreCase).ThenBy(t => t.Family, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(t => t.Type, StringComparer.CurrentCultureIgnoreCase)
            .Select(t => new[] { t.Category, t.Family, t.Type, t.Instances.ToString(), t.InPlace ? "yes" : "" }).ToList();
        return (cols, data);
    }
}
