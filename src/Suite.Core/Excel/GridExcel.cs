using ClosedXML.Excel;

namespace DocumentLink.Core.Excel;

/// <summary>A column of a <see cref="GridExcel"/> sheet: header, optional dropdown values, read-only (grey, ignored on import).</summary>
public sealed record GridColumn(string Header, IReadOnlyList<string>? Choices = null, bool ReadOnly = false, double Width = 18);

/// <summary>One sheet of a multi-sheet <see cref="GridExcel"/> workbook.</summary>
public sealed record GridSheet(string Name, IReadOnlyList<GridColumn> Columns, IEnumerable<IReadOnlyList<string>> Rows);

/// <summary>
/// Plain table workbook for module windows (Views, …): one header row, values as text, dropdowns from a hidden
/// Lists sheet, read-only columns grey. Read back by header, so users may reorder or add columns.
/// </summary>
public static class GridExcel
{
    public static void Write(string path, string sheetName, IReadOnlyList<GridColumn> columns, IEnumerable<IReadOnlyList<string>> rows) =>
        Write(path, new[] { new GridSheet(sheetName, columns, rows) });

    /// <summary>Several sheets in one workbook; their dropdown lists share one hidden Lists sheet.</summary>
    public static void Write(string path, IEnumerable<GridSheet> sheets)
    {
        using var wb = new XLWorkbook();
        IXLWorksheet? lists = null;
        var listCol = 0;
        foreach (var s in sheets) AddSheet(wb, s.Name, s.Columns, s.Rows, ref lists, ref listCol);
        lists?.Hide();
        wb.SaveAs(path);
    }

    /// <summary>True when the workbook has the sheet (optional sheets on import).</summary>
    public static bool HasSheet(string path, string sheetName)
    {
        using var wb = new XLWorkbook(path);
        return wb.Worksheets.Any(w => w.Name == sheetName);
    }

    private static void AddSheet(XLWorkbook wb, string sheetName, IReadOnlyList<GridColumn> columns, IEnumerable<IReadOnlyList<string>> rows,
        ref IXLWorksheet? lists, ref int listCol)
    {
        var ws = wb.AddWorksheet(sheetName);
        for (var c = 0; c < columns.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = columns[c].Header;
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml(columns[c].ReadOnly ? "#EDEDED" : "#E8EEF7");
            ws.Column(c + 1).Width = columns[c].Width;
        }
        var row = 2;
        foreach (var r in rows)
        {
            for (var c = 0; c < columns.Count && c < r.Count; c++) ws.Cell(row, c + 1).Value = r[c];
            row++;
        }
        for (var c = 0; c < columns.Count; c++)
        {
            if (columns[c].ReadOnly) { ws.Range(2, c + 1, Math.Max(row - 1, 2), c + 1).Style.Font.FontColor = XLColor.Gray; continue; }
            if (columns[c].Choices is not { Count: > 0 } choices) continue;
            lists ??= wb.AddWorksheet("Lists");
            listCol++;
            for (var i = 0; i < choices.Count; i++) lists.Cell(i + 1, listCol).Value = choices[i];
            ws.Range(2, c + 1, row + 500, c + 1).CreateDataValidation().List(lists.Range(1, listCol, choices.Count, listCol), true);
        }
        ws.SheetView.FreezeRows(1);
    }

    /// <summary>Rows of <paramref name="sheetName"/> as header → text; empty rows skipped.</summary>
    public static List<Dictionary<string, string>> Read(string path, string sheetName)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == sheetName) ?? throw new InvalidDataException($"The workbook has no '{sheetName}' sheet.");
        var headers = new Dictionary<int, string>();
        var lastCol = ws.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (var c = 1; c <= lastCol; c++) { var h = ws.Cell(1, c).GetString().Trim(); if (h.Length > 0 && !headers.ContainsValue(h)) headers[c] = h; }
        var result = new List<Dictionary<string, string>>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var row = 2; row <= last; row++)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var kv in headers) d[kv.Value] = ws.Cell(row, kv.Key).GetString().Trim();
            if (d.Values.Any(v => v.Length > 0)) result.Add(d);
        }
        return result;
    }
}
