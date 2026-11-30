using ClosedXML.Excel;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Excel;

/// <summary>
/// Revisions workbook: one row per sheet, one column per revision ("Seq n · description"). "x" = on the sheet,
/// "cloud" = there because of a revision cloud (can't be removed, ignored on import). Only the x cells are read back.
/// </summary>
public static class SheetRevisionsExcel
{
    public const string SheetName = "Revisions on Sheets", Mark = "x", Cloud = "cloud";

    public static void Write(string path, IEnumerable<SheetRevisions> sheets, IReadOnlyList<RevisionInfo> revisions)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName);
        var headers = new[] { "Sheet Number", "Sheet Name" }.Concat(revisions.Select(r => r.Label)).ToList();
        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
            cell.Style.Alignment.WrapText = c >= 2;
        }
        var row = 2;
        foreach (var s in sheets)
        {
            ws.Cell(row, 1).Value = s.Number;
            ws.Cell(row, 2).Value = s.Name;
            for (var i = 0; i < revisions.Count; i++)
            {
                var id = revisions[i].Id;
                var cell = ws.Cell(row, i + 3);
                if (s.Clouded.Contains(id)) { cell.Value = Cloud; cell.Style.Font.FontColor = XLColor.Gray; }
                else if (s.Additional.Contains(id)) cell.Value = Mark;
                cell.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            }
            row++;
        }
        ws.Column(1).Width = 16;
        ws.Column(2).Width = 40;
        for (var i = 0; i < revisions.Count; i++) ws.Column(i + 3).Width = 18;
        ws.Range(2, 1, Math.Max(row - 1, 2), 2).Style.Font.FontColor = XLColor.Gray;
        ws.SheetView.FreezeRows(1);
        ws.SheetView.FreezeColumns(2);
        wb.SaveAs(path);
    }

    /// <summary>
    /// Applies the workbook to <paramref name="sheets"/>: for each known sheet row the set revisions become the x cells.
    /// Revision columns are matched by their "Seq n" prefix. Returns error rows (unknown sheets / columns).
    /// </summary>
    public static List<string> Import(string path, IList<SheetRevisions> sheets, IReadOnlyList<RevisionInfo> revisions)
    {
        var errors = new List<string>();
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == SheetName) ?? throw new InvalidDataException($"The workbook has no '{SheetName}' sheet.");
        var lastCol = ws.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 2;
        var columns = new Dictionary<int, long>();
        for (var c = 3; c <= lastCol; c++)
        {
            var header = ws.Cell(1, c).GetString().Trim();
            var seqText = header.StartsWith("Seq ", StringComparison.OrdinalIgnoreCase) ? new string(header.Substring(4).TakeWhile(char.IsDigit).ToArray()) : "";
            var rev = int.TryParse(seqText, out var seq) ? revisions.FirstOrDefault(r => r.Sequence == seq) : null;
            if (rev is null) { if (header.Length > 0) errors.Add($"column '{header}': no revision with this sequence – column skipped"); continue; }
            columns[c] = rev.Id;
        }
        var byNumber = sheets.GroupBy(s => s.Number, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var row = 2; row <= last; row++)
        {
            var number = ws.Cell(row, 1).GetString().Trim();
            if (number.Length == 0) continue;
            if (!byNumber.TryGetValue(number, out var s)) { errors.Add($"{number}: no sheet with this number"); continue; }
            var set = new List<long>();
            foreach (var kv in columns)
            {
                var (c, id) = (kv.Key, kv.Value);
                var v = ws.Cell(row, c).GetString().Trim();
                if (v.Length > 0 && !v.Equals(Cloud, StringComparison.OrdinalIgnoreCase) && !s.Clouded.Contains(id)) set.Add(id);
            }
            // Revisions without a column in the file stay as they are.
            set.AddRange(s.Additional.Where(id => !columns.ContainsValue(id) && !set.Contains(id)));
            s.Additional = set;
        }
        return errors;
    }
}
