using ClosedXML.Excel;

namespace DocumentLink.Core.Excel;

/// <summary>A cell of a schedule as Revit shows it.</summary>
public sealed record FormattedCell(string Text, bool Bold = false, bool Italic = false, bool Underline = false,
    string Align = "", string Fill = "", string Color = "");

/// <summary>A schedule as Revit draws it: header rows (title, column headings) then body rows, with merged ranges.</summary>
public sealed class FormattedTable
{
    public string Name { get; set; } = "";
    /// <summary>Rows of cells; every row has <see cref="Columns"/> entries.</summary>
    public List<FormattedCell[]> Rows { get; set; } = new();
    public int Columns { get; set; }
    /// <summary>Rows at the top that belong to the header section (bordered, repeated when printing).</summary>
    public int HeaderRows { get; set; }
    /// <summary>Merged ranges as (row, col, lastRow, lastCol), 0-based.</summary>
    public List<(int Row, int Col, int LastRow, int LastCol)> Merges { get; set; } = new();
    /// <summary>Column widths in millimetres on the sheet (0 = auto).</summary>
    public List<double> WidthsMm { get; set; } = new();
}

/// <summary>
/// "Keep schedule formatting" export (Schedules tab): one protected sheet per schedule with Revit's texts, merges, fonts and colours.
/// The file is for reading only – it has no DocumentLink metadata, so it can't be imported back.
/// </summary>
public static class ScheduleExcel
{
    public static void Write(string path, IReadOnlyList<FormattedTable> tables, bool replaceExisting = true, bool removeUnits = false)
    {
        using var wb = File.Exists(path) ? new XLWorkbook(path) : new XLWorkbook();
        var used = new HashSet<string>(wb.Worksheets.Select(w => w.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var t in tables)
        {
            var name = SheetName(t.Name);
            if (used.Contains(name))
            {
                if (replaceExisting) { wb.Worksheet(name).Delete(); used.Remove(name); }
                else name = Unique(name, used);
            }
            used.Add(name);
            Fill(wb.AddWorksheet(name), t, removeUnits);
        }
        wb.SaveAs(path);
    }

    private static void Fill(IXLWorksheet ws, FormattedTable t, bool removeUnits)
    {
        for (var r = 0; r < t.Rows.Count; r++)
            for (var c = 0; c < t.Columns && c < t.Rows[r].Length; c++)
            {
                var src = t.Rows[r][c];
                var cell = ws.Cell(r + 1, c + 1);
                if (removeUnits && r >= t.HeaderRows && Number(src.Text) is { } num) cell.SetValue(num);
                else cell.SetValue(src.Text);
                var s = cell.Style;
                s.Font.Bold = src.Bold;
                s.Font.Italic = src.Italic;
                if (src.Underline) s.Font.Underline = XLFontUnderlineValues.Single;
                if (src.Color.Length == 6) s.Font.FontColor = XLColor.FromHtml("#" + src.Color);
                if (src.Fill.Length == 6 && !src.Fill.Equals("FFFFFF", StringComparison.OrdinalIgnoreCase)) s.Fill.BackgroundColor = XLColor.FromHtml("#" + src.Fill);
                s.Alignment.Horizontal = src.Align switch
                {
                    "Center" => XLAlignmentHorizontalValues.Center,
                    "Right" => XLAlignmentHorizontalValues.Right,
                    _ => XLAlignmentHorizontalValues.Left,
                };
                s.Alignment.Vertical = XLAlignmentVerticalValues.Center;
                s.Alignment.WrapText = true;
            }
        foreach (var (row, col, lastRow, lastCol) in t.Merges)
            if (lastRow > row || lastCol > col) ws.Range(row + 1, col + 1, lastRow + 1, lastCol + 1).Merge();

        if (t.Rows.Count > 0 && t.Columns > 0)
        {
            var all = ws.Range(1, 1, t.Rows.Count, t.Columns);
            all.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            all.Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
            if (t.HeaderRows > 0)
            {
                ws.Range(1, 1, t.HeaderRows, t.Columns).Style.Border.OutsideBorder = XLBorderStyleValues.Medium;
                ws.PageSetup.SetRowsToRepeatAtTop(1, t.HeaderRows);
                ws.SheetView.FreezeRows(t.HeaderRows);
            }
        }
        for (var c = 0; c < t.Columns; c++)
        {
            var mm = c < t.WidthsMm.Count ? t.WidthsMm[c] : 0;
            if (mm > 0) ws.Column(c + 1).Width = Math.Max(4, mm / 2.0); // ~2 mm per character at 11 pt
            else ws.Column(c + 1).AdjustToContents();
        }
        ws.Protect().AllowElement(XLSheetProtectionElements.FormatColumns | XLSheetProtectionElements.SelectEverything);
    }

    private static readonly System.Text.RegularExpressions.Regex WithUnit = new(
        @"^s*([-+]?[0-9][0-9 ',.]*?)s*(mm|cm|dm|m|km|in|ft|'|""|m²|m³|ft²|ft³|SF|CF|°|%|L/s|l/s|m³/h|CFM|GPM|Pa|kPa|W|kW|V|A|kg|t|lb)?s*$",
        System.Text.RegularExpressions.RegexOptions.CultureInvariant);

    /// <summary>The number in a schedule cell like "3000 mm" or "12.5 m²" (unit symbol dropped); null when the cell isn't a single measured number.</summary>
    public static double? Number(string text)
    {
        var m = WithUnit.Match(text);
        if (!m.Success) return null;
        var s = m.Groups[1].Value.Replace(" ", "").Replace("'", "");
        if (s.Contains(",") && s.Contains(".")) s = s.Replace(",", "");          // 1,250.5
        else if (s.Contains(",") && !s.Contains(".")) s = s.Replace(",", "."); // 12,5
        return double.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    private static string SheetName(string name)
    {
        var bad = new[] { '\\', '/', '?', '*', '[', ']', ':' };
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim('\'').Trim();
        if (s.Length == 0) s = "Schedule";
        return s.Length > 31 ? s.Substring(0, 31) : s;
    }

    private static string Unique(string name, HashSet<string> used)
    {
        for (var i = 2; ; i++)
        {
            var suffix = $" ({i})";
            var n = (name.Length + suffix.Length > 31 ? name.Substring(0, 31 - suffix.Length) : name) + suffix;
            if (!used.Contains(n)) return n;
        }
    }
}
