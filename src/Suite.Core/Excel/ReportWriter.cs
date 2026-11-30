using ClosedXML.Excel;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Excel;

/// <summary>Import result as text (Copy report) or as a plain workbook (Export report). No Revit dependency.</summary>
public static class ReportWriter
{
    private static readonly string[] Headers = { "Sheet", "Element Id", "Category", "Type", "Parameter", "Old value", "New value", "Result", "Reason" };

    public static string ToText(IEnumerable<CellChange> changes, string summary)
    {
        var lines = new List<string> { summary, "", string.Join("\t", Headers) };
        lines.AddRange(changes.Select(c => string.Join("\t", Row(c))));
        return string.Join(Environment.NewLine, lines);
    }

    public static void Write(string path, IEnumerable<CellChange> changes, string summary)
    {
        using var wb = new XLWorkbook();
        var ws = wb.Worksheets.Add("Import report");
        ws.Cell(1, 1).Value = summary;
        ws.Cell(1, 1).Style.Font.Bold = true;
        for (int c = 0; c < Headers.Length; c++) ws.Cell(3, c + 1).Value = Headers[c];
        var header = ws.Range(3, 1, 3, Headers.Length);
        header.Style.Font.Bold = true;
        header.Style.Font.FontColor = XLColor.White;
        header.Style.Fill.BackgroundColor = WorkbookFormat.Header;

        int r = 4;
        foreach (var change in changes)
        {
            var values = Row(change);
            for (int c = 0; c < values.Length; c++)
            {
                ws.Cell(r, c + 1).Value = values[c];
                ws.Cell(r, c + 1).Style.NumberFormat.Format = "@";
            }
            if (change.Status == ChangeStatus.Error) ws.Range(r, 1, r, Headers.Length).Style.Font.FontColor = WorkbookFormat.ReadOnlyFont;
            r++;
        }
        ws.Range(3, 1, Math.Max(3, r - 1), Headers.Length).SetAutoFilter();
        ws.SheetView.Freeze(3, 0);
        ws.Columns(1, Headers.Length).AdjustToContents(3, Math.Min(r, 500), 8, 60);
        wb.SaveAs(path);
    }

    private static string[] Row(CellChange c) => new[]
    {
        c.Sheet, c.ElementId.ToString(), c.Category, c.TypeName, c.ParameterName, c.OldValue, c.NewValue,
        // ChangeApplier turns a selected change that Revit refused into Error; unselected errors were blocked in the preview
        c.Status == ChangeStatus.Error ? (c.IsSelected ? "Failed" : "Not applied") : c.IsSelected ? "Applied" : "Skipped",
        c.Reason,
    };
}
