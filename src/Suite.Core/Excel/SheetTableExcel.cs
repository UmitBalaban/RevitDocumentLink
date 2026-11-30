using ClosedXML.Excel;

namespace DocumentLink.Core.Excel;

/// <summary>One row of the Sheets / Placeholders workbook. <see cref="Id"/> null = a new row (creates a sheet on Apply).</summary>
public sealed class SheetTableRow
{
    public long? Id { get; init; }
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    /// <summary>Title block label ("Family : Type", "&lt;None&gt;"); null for placeholders or when the column is missing.</summary>
    public string? TitleBlock { get; init; }
    public Dictionary<string, string> Params { get; init; } = new();
}

/// <summary>
/// Sheets / Placeholders workbook (docs/suite/10 cl. 1 and 4): Element Id (empty = new sheet), number, name, title block
/// (dropdown, sheets only) and the chosen parameter columns. Columns are found by header, so they can be reordered.
/// </summary>
public static class SheetTableExcel
{
    public const string IdHeader = "Element Id", NumberHeader = "Sheet Number", NameHeader = "Sheet Name", TitleBlockHeader = "Title Block";

    public static void Write(string path, string sheetName, IEnumerable<SheetTableRow> rows, IReadOnlyList<string> parameters, IReadOnlyList<string>? titleBlocks)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(sheetName);
        var headers = new List<string> { IdHeader, NumberHeader, NameHeader };
        if (titleBlocks is not null) headers.Add(TitleBlockHeader);
        headers.AddRange(parameters);
        for (var c = 0; c < headers.Count; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }
        var row = 2;
        foreach (var r in rows)
        {
            ws.Cell(row, 1).Value = r.Id?.ToString() ?? "";
            ws.Cell(row, 2).Value = r.Number;
            ws.Cell(row, 3).Value = r.Name;
            var c = 4;
            if (titleBlocks is not null) ws.Cell(row, c++).Value = r.TitleBlock ?? "";
            foreach (var p in parameters) ws.Cell(row, c++).Value = r.Params.TryGetValue(p, out var v) ? v : "";
            row++;
        }
        ws.Column(1).Style.Font.FontColor = XLColor.Gray;
        ws.Column(1).Width = 12;
        ws.Column(2).Width = 16;
        ws.Column(3).Width = 40;
        if (titleBlocks is not null)
        {
            ws.Column(4).Width = 34;
            var lists = wb.AddWorksheet("Lists");
            for (var i = 0; i < titleBlocks.Count; i++) lists.Cell(i + 1, 1).Value = titleBlocks[i];
            if (titleBlocks.Count > 0) ws.Range(2, 4, row + 500, 4).CreateDataValidation().List(lists.Range(1, 1, titleBlocks.Count, 1), true);
            lists.Hide();
        }
        ws.SheetView.FreezeRows(1);
        wb.SaveAs(path);
    }

    /// <summary>Reads the first worksheet named <paramref name="sheetName"/>; rows without number and id are skipped.</summary>
    public static List<SheetTableRow> Read(string path, string sheetName)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == sheetName) ?? throw new InvalidDataException($"The workbook has no '{sheetName}' sheet.");
        var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lastCol = ws.Row(1).LastCellUsed()?.Address.ColumnNumber ?? 0;
        for (var c = 1; c <= lastCol; c++) { var h = ws.Cell(1, c).GetString().Trim(); if (h.Length > 0 && !cols.ContainsKey(h)) cols[h] = c; }
        if (!cols.ContainsKey(NumberHeader)) throw new InvalidDataException($"The sheet has no '{NumberHeader}' column.");
        var fixedHeaders = new[] { IdHeader, NumberHeader, NameHeader, TitleBlockHeader };
        var result = new List<SheetTableRow>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var row = 2; row <= last; row++)
        {
            string Get(string h) => cols.TryGetValue(h, out var c) ? ws.Cell(row, c).GetString().Trim() : "";
            var idText = Get(IdHeader);
            var number = Get(NumberHeader);
            if (idText.Length == 0 && number.Length == 0) continue;
            result.Add(new SheetTableRow
            {
                Id = long.TryParse(idText, out var id) ? id : null,
                Number = number,
                Name = Get(NameHeader),
                TitleBlock = cols.ContainsKey(TitleBlockHeader) ? Get(TitleBlockHeader) : null,
                Params = cols.Keys.Where(h => !fixedHeaders.Contains(h, StringComparer.OrdinalIgnoreCase)).ToDictionary(h => h, Get),
            });
        }
        return result;
    }
}
