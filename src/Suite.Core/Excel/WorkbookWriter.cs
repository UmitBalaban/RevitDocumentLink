using System.Globalization;
using ClosedXML.Excel;
using DocumentLink.Core.Models;
using static DocumentLink.Core.Excel.WorkbookFormat;

namespace DocumentLink.Core.Excel;

public sealed class WorkbookOptions
{
    public bool IncludeInstructions { get; init; } = true;
    public bool ProtectReadOnly { get; init; } = false;
    /// <summary>true = a sheet with the same name is replaced; false = the new sheet gets a " (2)" suffix.</summary>
    public bool ReplaceExistingSheets { get; init; } = true;
    public string DocumentTitle { get; init; } = "";
    public string DocumentGuid { get; init; } = "";
    public string RevitVersion { get; init; } = "";
}

/// <summary>Writes SheetData to .xlsx following docs/04_EXCEL_FORMAT.md. No Revit dependency.</summary>
public static class WorkbookWriter
{
    private const string SheetKeyPrefix = "sheet:";

    /// <summary>Data sheets of an existing DocumentLink-or-other workbook that the export would collide with.</summary>
    public static List<string> Conflicts(string path, IEnumerable<string> sheetNames)
    {
        if (!File.Exists(path)) return new();
        using var wb = new XLWorkbook(path);
        var existing = new HashSet<string>(wb.Worksheets.Select(w => w.Name), StringComparer.OrdinalIgnoreCase);
        var used = new HashSet<string>();
        return sheetNames.Select(n => SafeSheetName(n, used)).Where(existing.Contains).ToList();
    }

    /// <param name="progress">Called with (sheet index, sheet count) before each sheet.</param>
    public static void Write(string path, IReadOnlyList<SheetData> sheets, WorkbookOptions options,
        Action<int, int>? progress = null, CancellationToken ct = default)
    {
        using var wb = File.Exists(path) ? new XLWorkbook(path) : new XLWorkbook();

        // Mapping hashes of sheets from earlier exports into the same file must survive, or those sheets can't be imported.
        var meta = GetOrAdd(wb, MetaSheet);
        var sheetHashes = new Dictionary<string, string>();
        foreach (var row in meta.RowsUsed())
        {
            var k = row.Cell(1).GetString();
            if (k.StartsWith(SheetKeyPrefix, StringComparison.Ordinal)) sheetHashes[k] = row.Cell(2).GetString();
        }

        var lists = GetOrAdd(wb, ListsSheet);
        var listWriter = new ListWriter(lists);

        if (options.IncludeInstructions) WriteInstructions(wb, options);

        var used = new HashSet<string>(wb.Worksheets.Select(w => w.Name), StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < sheets.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            progress?.Invoke(i, sheets.Count);
            var sheet = sheets[i];

            var wanted = SafeSheetName(sheet.Name, new HashSet<string>());
            if (options.ReplaceExistingSheets && wb.Worksheets.TryGetWorksheet(wanted, out var old))
            {
                used.Remove(old.Name);
                old.Delete();
            }
            var name = SafeSheetName(sheet.Name, used);
            var ws = wb.Worksheets.Add(name);
            WriteSheet(ws, sheet, listWriter, options.ProtectReadOnly);
            sheetHashes[$"{SheetKeyPrefix}{name}:keys"] = KeysHash(sheet.Columns.Select(c => c.Key.ToString()));
        }
        ct.ThrowIfCancellationRequested();

        // forget hashes of sheets that no longer exist
        var names = new HashSet<string>(wb.Worksheets.Select(w => w.Name));
        meta.Clear();
        var metaRow = 1;
        void M(string k, string v) { meta.Cell(metaRow, 1).Value = k; meta.Cell(metaRow, 2).Value = v; metaRow++; }
        M("format", FormatVersion);
        M("revitVersion", options.RevitVersion);
        M("documentTitle", options.DocumentTitle);
        M("documentGuid", options.DocumentGuid);
        M("exportedAtUtc", DateTime.UtcNow.ToString("o"));
        M("culture", CultureInfo.InvariantCulture.Name);
        foreach (var kv in sheetHashes)
            if (names.Contains(SheetOfKey(kv.Key))) M(kv.Key, kv.Value);

        meta.Visibility = XLWorksheetVisibility.VeryHidden;
        lists.Visibility = XLWorksheetVisibility.VeryHidden;
        progress?.Invoke(sheets.Count, sheets.Count);
        wb.SaveAs(path);
    }

    private static string SheetOfKey(string metaKey)
    {
        var s = metaKey.Substring(SheetKeyPrefix.Length);
        var i = s.LastIndexOf(':');
        return i < 0 ? s : s.Substring(0, i);
    }

    /// <summary>Appends value lists after the ones already in _lists; identical lists are written once.</summary>
    private sealed class ListWriter
    {
        private readonly IXLWorksheet _ws;
        private readonly Dictionary<string, IXLRange> _written = new();
        private int _nextCol;

        public ListWriter(IXLWorksheet ws)
        {
            _ws = ws;
            _nextCol = (ws.LastColumnUsed()?.ColumnNumber() ?? 0) + 1;
        }

        public IXLRange Get(List<string> values)
        {
            var id = string.Join("\u001F", values);
            if (_written.TryGetValue(id, out var r)) return r;
            for (int i = 0; i < values.Count; i++)
            {
                var cell = _ws.Cell(i + 1, _nextCol);
                cell.Value = values[i];
                cell.Style.NumberFormat.Format = "@";
            }
            r = _ws.Range(1, _nextCol, Math.Max(1, values.Count), _nextCol);
            _nextCol++;
            return _written[id] = r;
        }
    }

    private static void WriteSheet(IXLWorksheet ws, SheetData sheet, ListWriter lists, bool protect)
    {
        int nCols = sheet.Columns.Count;
        int lastCol = FirstParamCol + nCols - 1;

        ws.Cell(KeyRow, UidCol).Value = Marker;
        ws.Cell(HeaderRow, UidCol).Value = "UniqueId";
        var titles = HeaderTitles(sheet.Columns);
        for (int c = 0; c < nCols; c++)
        {
            var info = sheet.Columns[c];
            ws.Cell(KeyRow, FirstParamCol + c).Value = info.Key.ToString();
            var h = ws.Cell(HeaderRow, FirstParamCol + c);
            h.Value = HeaderText(info, titles[c]);
            h.CreateComment().AddText(HeaderNote(info));
        }

        var header = ws.Range(HeaderRow, UidCol, HeaderRow, lastCol);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = Header;
        header.Style.Alignment.WrapText = true;
        header.Style.Alignment.Vertical = XLAlignmentVerticalValues.Top;
        ws.Row(HeaderRow).Height = 4 * 15;

        int r = FirstDataRow;
        foreach (var row in sheet.Rows)
        {
            ws.Cell(r, UidCol).Value = row.UniqueId;
            for (int c = 0; c < nCols; c++)
            {
                var cell = ws.Cell(r, FirstParamCol + c);
                SetValue(cell, row.Values[c]);
                Style(cell, row.Kinds[c]);
            }
            r++;
        }
        int lastRow = Math.Max(FirstDataRow, r - 1);

        for (int c = 0; c < nCols; c++)
        {
            var info = sheet.Columns[c];
            var col = ws.Range(FirstDataRow, FirstParamCol + c, lastRow, FirstParamCol + c);
            if (info.Key == ParamKey.ElementId)
            {
                col.Style.Fill.BackgroundColor = IdFill;
                col.Style.Font.FontColor = XLColor.Black;
                col.Style.NumberFormat.Format = "0";
            }
            else if (info.StorageType is "String" or "Custom Parameter" || info.DataType is "Text")
                col.Style.NumberFormat.Format = "@"; // keep leading zeros ("001") as typed
            else if (info.Decimals is int d)
                col.Style.NumberFormat.Format = d == 0 ? "0" : "0." + new string('0', d);
        }

        foreach (var kv in sheet.Lists)
        {
            var dv = ws.Range(FirstDataRow, FirstParamCol + kv.Key, lastRow, FirstParamCol + kv.Key).CreateDataValidation();
            dv.List(lists.Get(kv.Value), true);
            dv.ErrorTitle = "Invalid value";
            dv.ErrorMessage = "Please choose a value from the list.";
        }

        ws.Row(KeyRow).Hide();
        ws.Column(UidCol).Hide();
        ws.SheetView.Freeze(HeaderRow, UidCol + 1);
        ws.Range(HeaderRow, FirstParamCol, lastRow, lastCol).SetAutoFilter();
        ws.Columns(FirstParamCol, lastCol).AdjustToContents(FirstDataRow, Math.Min(lastRow, 500), 10, 60);
        for (int c = 0; c < nCols; c++) // the header wraps, so only its first line needs to fit
        {
            var column = ws.Column(FirstParamCol + c);
            column.Width = Math.Min(60, Math.Max(column.Width, titles[c].Length * 1.1 + 4));
        }

        if (!protect) return;
        // structural rows/cols stay locked; data cells decided per kind in Style()
        var prot = ws.Protect();
        prot.AllowElement(XLSheetProtectionElements.SelectEverything);
        prot.AllowElement(XLSheetProtectionElements.FormatColumns);
        prot.AllowElement(XLSheetProtectionElements.Sort);
        prot.AllowElement(XLSheetProtectionElements.AutoFilter);
    }

    /// <summary>
    /// Line 1 of each header: "Name [unit]". Columns that would still look identical (same title and kind)
    /// get their origin appended, e.g. "Insulation Thickness (Shared)" (04 §2).
    /// </summary>
    public static List<string> HeaderTitles(IReadOnlyList<ParamInfo> columns)
    {
        var titles = columns.Select(c => c.Header).ToList();
        var clashes = columns.Select((c, i) => (c, i))
            .GroupBy(x => (titles[x.i], x.c.Scope))
            .Where(g => g.Count() > 1)
            .SelectMany(g => g);
        foreach (var (c, i) in clashes)
            titles[i] = $"{c.Name} ({OriginWord(c)}){(string.IsNullOrEmpty(c.Unit) ? "" : $" [{c.Unit}]")}";
        return titles;
    }

    /// <summary>Four lines: title / storage type / Instance or Type / parameter group (04 §2).</summary>
    public static string HeaderText(ParamInfo info, string title) =>
        info.Origin == ParamOrigin.Pseudo
            ? $"{title}\nCustom Parameter\n\n"
            : $"{title}\n{info.StorageType}\n{(info.Scope == ParamScope.Type ? "Type" : "Instance")}\n{info.Group}";

    private static string HeaderNote(ParamInfo info)
    {
        var note = $"{KindLabel(info)}\n{info.DataType}";
        if (info.Origin != ParamOrigin.Pseudo) note += $"\n{OriginWord(info)}";
        if (!string.IsNullOrEmpty(info.Group)) note += $"\n{info.Group}";
        if (info.Scope == ParamScope.Type) note += "\nSame value required for all instances of a type.";
        return note;
    }

    private static string OriginWord(ParamInfo p) => p.Origin switch
    {
        ParamOrigin.BuiltIn => "Built-in",
        ParamOrigin.Shared => "Shared",
        ParamOrigin.ProjectOrFamily => p.IsProjectParameter ? "Project" : "Family",
        _ => "DocumentLink",
    };

    private static void SetValue(IXLCell cell, object? v)
    {
        switch (v)
        {
            case null: cell.Value = Blank.Value; break;
            case double d: cell.Value = d; break;
            case long l: cell.Value = (double)l; cell.Style.NumberFormat.Format = "0"; break;
            case int i: cell.Value = (double)i; cell.Style.NumberFormat.Format = "0"; break;
            // names are always text, even when they look like numbers (a level called "10.43")
            default: cell.Value = v.ToString(); cell.Style.NumberFormat.Format = "@"; break;
        }
    }

    private static void Style(IXLCell cell, CellKind kind)
    {
        switch (kind)
        {
            case CellKind.Editable:
                cell.Style.Protection.Locked = false;
                break;
            case CellKind.Type:
                cell.Style.Protection.Locked = false;
                cell.Style.Fill.BackgroundColor = TypeFill;
                break;
            case CellKind.ReadOnly:
            case CellKind.Linked:
                cell.Style.Fill.BackgroundColor = ReadOnlyFill;
                cell.Style.Font.FontColor = ReadOnlyFont;
                break;
            case CellKind.Missing:
                cell.Style.Fill.BackgroundColor = MissingFill;
                break;
        }
    }

    private static void WriteInstructions(XLWorkbook wb, WorkbookOptions o)
    {
        var ws = GetOrAdd(wb, InstructionsSheet);
        ws.Clear();
        ws.Position = 1;
        string[] lines =
        {
            "DocumentLink – Revit data workbook",
            $"Model: {o.DocumentTitle}    Revit {o.RevitVersion}    Exported: {DateTime.Now:yyyy-MM-dd HH:mm}",
            "",
            "Colour legend",
            "  No fill – editable instance value",
            "  Yellow – type value (applies to every element of that type; keep it identical for all of them)",
            "  Red – read-only value, will not be imported",
            "  Dark grey – the parameter does not exist for this element",
            "  Light grey – Element Id, the key of the row",
            "",
            "Rules",
            "  • Do not edit the hidden first row or hidden first column – they link rows to Revit elements.",
            "  • Do not insert columns before column B or rename sheets.",
            "  • When using Find & Replace, select the cells first so hidden cells are not touched.",
            "  • Cells with a dropdown only accept values from their list.",
            "  • You may delete, sort and filter rows, and add your own sheets.",
            "",
            "Import back: Revit → DocumentLink → Excel Sync → Import…",
        };
        for (int i = 0; i < lines.Length; i++) ws.Cell(i + 1, 1).Value = lines[i];
        ws.Cell(1, 1).Style.Font.Bold = true;
        ws.Cell(1, 1).Style.Font.FontSize = 14;
        ws.Cell(4, 1).Style.Font.Bold = true;
        ws.Cell(11, 1).Style.Font.Bold = true;
        ws.Cell(6, 1).Style.Fill.BackgroundColor = TypeFill;
        ws.Cell(7, 1).Style.Fill.BackgroundColor = ReadOnlyFill;
        ws.Cell(7, 1).Style.Font.FontColor = ReadOnlyFont;
        ws.Cell(8, 1).Style.Fill.BackgroundColor = MissingFill;
        ws.Cell(9, 1).Style.Fill.BackgroundColor = IdFill;
        ws.Column(1).Width = 100;
    }

    private static IXLWorksheet GetOrAdd(XLWorkbook wb, string name) =>
        wb.Worksheets.TryGetWorksheet(name, out var ws) ? ws : wb.Worksheets.Add(name);
}
