using System.Text;

namespace DocumentLink.Core.SharedParams;

/// <summary>One group of a shared parameter file.</summary>
public sealed class SpGroup
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

/// <summary>One definition (PARAM line). Unknown columns are kept in <see cref="Extra"/> and written back.</summary>
public sealed class SpParam
{
    public Guid Guid { get; set; }
    public string Name { get; set; } = "";
    /// <summary>File token, e.g. TEXT, LENGTH, autodesk.spec... – opaque; mapped to a spec by the caller.</summary>
    public string DataType { get; set; } = "TEXT";
    public string DataCategory { get; set; } = "";
    public int GroupId { get; set; }
    public bool Visible { get; set; } = true;
    public string Description { get; set; } = "";
    public bool UserModifiable { get; set; } = true;
    public bool HideWhenNoValue { get; set; }
    public Dictionary<string, string> Extra { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

    public SpParam Clone()
    {
        var c = (SpParam)MemberwiseClone();
        c.Extra = new Dictionary<string, string>(Extra, StringComparer.OrdinalIgnoreCase);
        return c;
    }
}

/// <summary>
/// Revit's shared parameter file (tab-separated text, *META / *GROUP / *PARAM sections), read and written without Revit
/// so definitions can be renamed, moved, deleted or given new GUIDs (the API can't). Column order follows the file's own
/// header lines; unknown columns and lines are preserved.
/// </summary>
public sealed class SharedParamFile
{
    public static readonly string[] DefaultParamColumns =
        { "GUID", "NAME", "DATATYPE", "DATACATEGORY", "GROUP", "VISIBLE", "DESCRIPTION", "USERMODIFIABLE", "HIDEWHENNOVALUE" };

    public List<string> Header { get; } = new()
    {
        "# This is a Revit shared parameter file.",
        "# Do not edit manually.",
    };
    public string MetaVersion { get; set; } = "2";
    public string MetaMinVersion { get; set; } = "1";
    public List<SpGroup> Groups { get; } = new();
    public List<SpParam> Params { get; } = new();
    public List<string> ParamColumns { get; } = new(DefaultParamColumns);

    public string GroupName(int id) => Groups.FirstOrDefault(g => g.Id == id)?.Name ?? "";

    public SpGroup GetOrAddGroup(string name)
    {
        var g = Groups.FirstOrDefault(x => string.Equals(x.Name, name, StringComparison.Ordinal));
        if (g is not null) return g;
        g = new SpGroup { Id = Groups.Count == 0 ? 1 : Groups.Max(x => x.Id) + 1, Name = name };
        Groups.Add(g);
        return g;
    }

    public static SharedParamFile Load(string path) =>
        Parse(File.ReadAllText(path, DetectEncoding(path)));

    public static SharedParamFile Parse(string text)
    {
        var f = new SharedParamFile();
        f.Header.Clear();
        string[]? groupCols = null, metaCols = null;
        foreach (var raw in text.Replace("\r\n", "\n").Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith("#", StringComparison.Ordinal)) { f.Header.Add(line); continue; }
            var cells = line.Split('\t');
            switch (cells[0])
            {
                case "*META": metaCols = cells; break;
                case "*GROUP": groupCols = cells; break;
                case "*PARAM":
                    f.ParamColumns.Clear();
                    f.ParamColumns.AddRange(cells.Skip(1));
                    break;
                case "META":
                    f.MetaVersion = Cell(cells, metaCols, "VERSION", 1);
                    f.MetaMinVersion = Cell(cells, metaCols, "MINVERSION", 2);
                    break;
                case "GROUP":
                    f.Groups.Add(new SpGroup
                    {
                        Id = int.TryParse(Cell(cells, groupCols, "ID", 1), out var gid) ? gid : 0,
                        Name = Cell(cells, groupCols, "NAME", 2),
                    });
                    break;
                case "PARAM":
                    var p = new SpParam();
                    for (var i = 0; i < f.ParamColumns.Count && i + 1 < cells.Length; i++)
                        Assign(p, f.ParamColumns[i], cells[i + 1]);
                    f.Params.Add(p);
                    break;
            }
        }
        if (f.Header.Count == 0) f.Header.AddRange(new SharedParamFile().Header);
        return f;
    }

    private static string Cell(string[] cells, string[]? header, string column, int fallbackIndex)
    {
        var i = header is null ? -1 : Array.FindIndex(header, h => string.Equals(h, column, StringComparison.OrdinalIgnoreCase));
        if (i < 0) i = fallbackIndex;
        return i < cells.Length ? cells[i] : "";
    }

    private static void Assign(SpParam p, string column, string value)
    {
        switch (column.ToUpperInvariant())
        {
            case "GUID": p.Guid = Guid.TryParse(value, out var g) ? g : Guid.Empty; break;
            case "NAME": p.Name = value; break;
            case "DATATYPE": p.DataType = value; break;
            case "DATACATEGORY": p.DataCategory = value; break;
            case "GROUP": p.GroupId = int.TryParse(value, out var id) ? id : 0; break;
            case "VISIBLE": p.Visible = value != "0"; break;
            case "DESCRIPTION": p.Description = value; break;
            case "USERMODIFIABLE": p.UserModifiable = value != "0"; break;
            case "HIDEWHENNOVALUE": p.HideWhenNoValue = value == "1"; break;
            default: p.Extra[column] = value; break;
        }
    }

    private static string Value(SpParam p, string column) => column.ToUpperInvariant() switch
    {
        "GUID" => p.Guid.ToString(),
        "NAME" => p.Name,
        "DATATYPE" => p.DataType,
        "DATACATEGORY" => p.DataCategory,
        "GROUP" => p.GroupId.ToString(),
        "VISIBLE" => p.Visible ? "1" : "0",
        "DESCRIPTION" => Clean(p.Description),
        "USERMODIFIABLE" => p.UserModifiable ? "1" : "0",
        "HIDEWHENNOVALUE" => p.HideWhenNoValue ? "1" : "0",
        _ => p.Extra.TryGetValue(column, out var v) ? v : "",
    };

    /// <summary>Tabs and line breaks would break the file format.</summary>
    private static string Clean(string s) => s.Replace("\t", " ").Replace("\r", " ").Replace("\n", " ");

    public string Write()
    {
        var sb = new StringBuilder();
        foreach (var h in Header) sb.Append(h).Append("\r\n");
        sb.Append("*META\tVERSION\tMINVERSION\r\n");
        sb.Append($"META\t{MetaVersion}\t{MetaMinVersion}\r\n");
        sb.Append("*GROUP\tID\tNAME\r\n");
        foreach (var g in Groups) sb.Append($"GROUP\t{g.Id}\t{Clean(g.Name)}\r\n");
        sb.Append("*PARAM\t").Append(string.Join("\t", ParamColumns)).Append("\r\n");
        foreach (var p in Params)
            sb.Append("PARAM\t").Append(string.Join("\t", ParamColumns.Select(c => Value(p, c)))).Append("\r\n");
        return sb.ToString();
    }

    /// <summary>Revit writes shared parameter files as UTF-16 LE; it reads UTF-8 too. We keep the file's own encoding.</summary>
    public void Save(string path)
    {
        var encoding = File.Exists(path) ? DetectEncoding(path) : new UnicodeEncoding(false, true);
        File.WriteAllText(path, Write(), encoding);
    }

    private static Encoding DetectEncoding(string path)
    {
        var bom = new byte[3];
        using (var s = File.OpenRead(path)) _ = s.Read(bom, 0, 3);
        if (bom[0] == 0xFF && bom[1] == 0xFE) return new UnicodeEncoding(false, true);
        if (bom[0] == 0xFE && bom[1] == 0xFF) return new UnicodeEncoding(true, true);
        if (bom[0] == 0xEF && bom[1] == 0xBB && bom[2] == 0xBF) return new UTF8Encoding(true);
        return new UTF8Encoding(false);
    }

    /// <summary>Problems Revit would choke on or users would regret: duplicate GUIDs, duplicate names in a group, empty names, unknown groups.</summary>
    public List<string> Check()
    {
        var problems = new List<string>();
        foreach (var g in Params.GroupBy(p => p.Guid).Where(g => g.Count() > 1))
            problems.Add($"GUID {g.Key} is used by {string.Join(", ", g.Select(p => p.Name))}");
        foreach (var g in Params.GroupBy(p => (p.GroupId, p.Name)).Where(g => g.Count() > 1))
            problems.Add($"'{g.Key.Name}' appears {g.Count()} times in group '{GroupName(g.Key.GroupId)}'");
        foreach (var p in Params.Where(p => p.Name.Trim().Length == 0)) problems.Add($"definition {p.Guid} has no name");
        foreach (var p in Params.Where(p => Groups.All(g => g.Id != p.GroupId))) problems.Add($"'{p.Name}' points to missing group {p.GroupId}");
        return problems;
    }

    public static string BackupPath(string path) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
            $"{Path.GetFileNameWithoutExtension(path)}.{DateTime.Now:yyyyMMdd_HHmmss}.bak{Path.GetExtension(path)}");
}
