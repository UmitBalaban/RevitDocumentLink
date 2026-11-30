using ClosedXML.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Sheets;

namespace DocumentLink.Core.Excel;

/// <summary>
/// Views on Sheets workbook: one row per sheet (Number, Name, Views = "; "-separated view labels) and a "Views" sheet
/// listing every placeable view with its kind and current sheet, to copy names from. Only the Views column is read back.
/// </summary>
public static class SheetViewsExcel
{
    public const string SheetName = "Views on Sheets", ListName = "Views";
    public static readonly string[] Headers = { "Sheet Number", "Sheet Name", "Views" };

    public static void Write(string path, IEnumerable<SheetAssignment> sheets, IReadOnlyCollection<PlaceableView> views)
    {
        var byId = views.ToDictionary(v => v.Id);
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName);
        Header(ws, Headers);
        var row = 2;
        var placedOn = new Dictionary<long, List<string>>();
        foreach (var s in sheets)
        {
            ws.Cell(row, 1).Value = s.Number;
            ws.Cell(row, 2).Value = s.Name;
            ws.Cell(row, 3).Value = Assignments.Cell(s.Views, byId);
            foreach (var v in s.Views) { if (!placedOn.TryGetValue(v, out var l)) placedOn[v] = l = new List<string>(); l.Add(s.Number); }
            row++;
        }
        ws.Column(1).Width = 16;
        ws.Column(2).Width = 40;
        ws.Column(3).Width = 90;
        ws.Range(2, 1, Math.Max(row - 1, 2), 2).Style.Font.FontColor = XLColor.Gray;
        ws.SheetView.FreezeRows(1);

        var list = wb.AddWorksheet(ListName);
        Header(list, new[] { "View (use this text)", "View Type", "Kind", "On Sheet" });
        var r = 2;
        foreach (var v in views.OrderBy(v => v.ViewType).ThenBy(v => v.Label, StringComparer.CurrentCultureIgnoreCase))
        {
            list.Cell(r, 1).Value = v.Label;
            list.Cell(r, 2).Value = v.ViewType;
            list.Cell(r, 3).Value = v.Kind;
            list.Cell(r, 4).Value = placedOn.TryGetValue(v.Id, out var on) ? string.Join(", ", on) : "";
            r++;
        }
        list.Columns(1, 4).AdjustToContents();
        list.SheetView.FreezeRows(1);
        wb.SaveAs(path);
    }

    /// <summary>Rows (sheet number, views cell) of the first sheet named <see cref="SheetName"/>; header row skipped.</summary>
    public static List<(string Number, string Views)> Read(string path)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == SheetName) ?? throw new InvalidDataException($"The workbook has no '{SheetName}' sheet.");
        var result = new List<(string, string)>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var row = 2; row <= last; row++)
            result.Add((ws.Cell(row, 1).GetString().Trim(), ws.Cell(row, 3).GetString()));
        return result;
    }

    private static void Header(IXLWorksheet ws, IReadOnlyList<string> headers)
    {
        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
    }
}
