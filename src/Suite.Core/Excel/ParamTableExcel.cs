using ClosedXML.Excel;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Excel;

/// <summary>
/// Parameters module workbook: one row per parameter, all columns + one Categories column ("; "-separated names).
/// Data type, group and categories are written as labels and read back by label (or id). Dropdowns come from a hidden Lists sheet.
/// </summary>
public static class ParamTableExcel
{
    public const string SheetName = "Parameters";
    public const string Separator = "; ";
    private const string Yes = "Yes", No = "No", Instance = "Instance", Type = "Type";

    public static readonly string[] Headers =
    {
        "Name", "Shared Group", "GUID", "Data Type", "Group", "Instance/Type", "Varies Across Groups",
        "Description", "User Modifiable", "Visible", "Hide When No Value", "Categories",
    };

    public static void Write(string path, IEnumerable<ParamDef> defs, ParamLookups lookups)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet(SheetName);
        for (var c = 0; c < Headers.Length; c++)
        {
            var cell = ws.Cell(1, c + 1);
            cell.Value = Headers[c];
            cell.Style.Font.Bold = true;
            cell.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8EEF7");
        }

        var row = 2;
        foreach (var d in defs)
        {
            object[] values =
            {
                d.Name, d.SharedGroup, d.Guid,
                ParamLookups.LabelOf(lookups.DataTypes, d.DataType),
                ParamLookups.LabelOf(lookups.Groups, d.Group),
                d.IsInstance ? Instance : Type, YesNo(d.VariesAcrossGroups), d.Description,
                YesNo(d.UserModifiable), YesNo(d.Visible), YesNo(d.HideWhenNoValue),
                string.Join(Separator, d.Categories.Select(c => ParamLookups.LabelOf(lookups.Categories, c))),
            };
            for (var c = 0; c < values.Length; c++) ws.Cell(row, c + 1).Value = values[c]?.ToString() ?? "";
            row++;
        }

        // Dropdowns (plain .xlsx list validation from a hidden sheet, docs/suite/50 cl. 5)
        var lists = wb.AddWorksheet("Lists");
        void List(int col, IEnumerable<string> items, int targetCol)
        {
            var n = 0;
            foreach (var s in items) lists.Cell(++n, col).Value = s;
            if (n == 0) return;
            var range = lists.Range(1, col, n, col);
            ws.Range(2, targetCol, Math.Max(row, 2) + 500, targetCol).CreateDataValidation().List(range, true);
        }
        List(1, lookups.DataTypes.Select(x => x.Label), 4);
        List(2, lookups.Groups.Select(x => x.Label), 5);
        List(3, new[] { Instance, Type }, 6);
        List(4, new[] { Yes, No }, 7);
        List(4, new[] { Yes, No }, 9);
        List(4, new[] { Yes, No }, 10);
        List(4, new[] { Yes, No }, 11);
        lists.Visibility = XLWorksheetVisibility.Hidden;

        ws.SheetView.FreezeRows(1);
        ws.Columns().AdjustToContents(1, Math.Min(row, 200));
        wb.SaveAs(path);
    }

    /// <summary>Reads the Parameters sheet. Unknown labels are reported in <c>problems</c>; the row is kept with the raw text.</summary>
    public static List<ParamDef> Read(string path, ParamLookups lookups, List<string> problems)
    {
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheets.FirstOrDefault(w => w.Name == SheetName) ?? wb.Worksheet(1);
        var cols = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var cell in ws.Row(1).CellsUsed()) cols[cell.GetString().Trim()] = cell.Address.ColumnNumber;
        if (!cols.ContainsKey("Name") || !cols.ContainsKey("Data Type"))
        {
            problems.Add($"Sheet '{ws.Name}' has no 'Name' and 'Data Type' columns – is this a DocumentLink parameters workbook?");
            return new List<ParamDef>();
        }

        string Get(IXLRow r, string header) => cols.TryGetValue(header, out var c) ? r.Cell(c).GetString().Trim() : "";

        var result = new List<ParamDef>();
        var last = ws.LastRowUsed()?.RowNumber() ?? 1;
        for (var i = 2; i <= last; i++)
        {
            var r = ws.Row(i);
            var name = Get(r, "Name");
            if (name.Length == 0) continue;

            var d = new ParamDef
            {
                Name = name,
                SharedGroup = Or(Get(r, "Shared Group"), "DocumentLink"),
                Guid = Get(r, "GUID"),
                Description = Get(r, "Description"),
                IsInstance = !string.Equals(Get(r, "Instance/Type"), Type, StringComparison.OrdinalIgnoreCase),
                VariesAcrossGroups = IsYes(Get(r, "Varies Across Groups"), false),
                UserModifiable = IsYes(Get(r, "User Modifiable"), true),
                Visible = IsYes(Get(r, "Visible"), true),
                HideWhenNoValue = IsYes(Get(r, "Hide When No Value"), false),
            };

            var dt = Get(r, "Data Type");
            d.DataType = ParamLookups.IdOf(lookups.DataTypes, dt) ?? dt;
            if (lookups.DataTypes.Count > 0 && ParamLookups.IdOf(lookups.DataTypes, dt) is null)
                problems.Add($"Row {i} '{name}': unknown data type '{dt}'.");

            var grp = Get(r, "Group");
            d.Group = grp.Length == 0 ? "" : ParamLookups.IdOf(lookups.Groups, grp) ?? grp;
            if (grp.Length > 0 && lookups.Groups.Count > 0 && ParamLookups.IdOf(lookups.Groups, grp) is null)
                problems.Add($"Row {i} '{name}': unknown group '{grp}'.");

            foreach (var c in Get(r, "Categories").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()))
            {
                var id = ParamLookups.IdOf(lookups.Categories, c);
                if (id is null) problems.Add($"Row {i} '{name}': unknown or not bindable category '{c}'.");
                else if (!d.Categories.Contains(id)) d.Categories.Add(id);
            }
            result.Add(d);
        }
        return result;
    }

    private static string YesNo(bool b) => b ? Yes : No;
    private static bool IsYes(string s, bool empty) => s.Length == 0 ? empty : s.StartsWith("Y", StringComparison.OrdinalIgnoreCase) || s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
    private static string Or(string s, string fallback) => s.Length == 0 ? fallback : s;
}
