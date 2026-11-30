using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using Xunit;

namespace DocumentLink.Tests;

public sealed class WorkbookRoundTripTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DocumentLink.Tests", Guid.NewGuid().ToString("N"));

    public WorkbookRoundTripTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    private string File(string name = "export.xlsx") => Path.Combine(_dir, name);

    private static readonly WorkbookOptions Options = new() { DocumentTitle = "Test.rvt", RevitVersion = "2025" };

    private static List<ParamInfo> Columns() => new()
    {
        new() { Key = ParamKey.ElementId, Name = "Element Id", StorageType = "Custom Parameter", IsReadOnly = true },
        new() { Key = ParamKey.Category, Name = "Category", StorageType = "Custom Parameter", IsReadOnly = true },
        new() { Key = ParamKey.Family, Name = "Family", StorageType = "Custom Parameter", IsReadOnly = true },
        new() { Key = ParamKey.TypeName, Name = "Type", StorageType = "Custom Parameter" },
        new() { Key = new(ParamScope.Instance, ParamOrigin.BuiltIn, "ALL_MODEL_MARK"), Name = "Mark", StorageType = "String", DataType = "Text", Group = "Identity Data" },
        new() { Key = new(ParamScope.Type, ParamOrigin.BuiltIn, "RBS_DUCT_WIDTH"), Name = "Width", StorageType = "Double", DataType = "Length", Unit = "mm", Decimals = 0, Group = "Dimensions" },
        new() { Key = new(ParamScope.Instance, ParamOrigin.Shared, "6f1c0000-0000-0000-0000-000000000001"), Name = "Insulation Thickness", StorageType = "Double", Unit = "mm" },
        new() { Key = new(ParamScope.Instance, ParamOrigin.ProjectOrFamily, "Insulation Thickness"), Name = "Insulation Thickness", StorageType = "Double", Unit = "mm", IsProjectParameter = true },
        new() { Key = new(ParamScope.Instance, ParamOrigin.BuiltIn, "LEVEL_PARAM"), Name = "Level", StorageType = "ElementId", Group = "Constraints" },
    };

    private static SheetData Sheet(string name, int rows = 3)
    {
        var cols = Columns();
        var s = new SheetData { Name = name, Columns = cols };
        for (int i = 0; i < rows; i++)
        {
            s.Rows.Add(new RowData
            {
                UniqueId = $"uid-{name}-{i}",
                ElementId = 1000 + i,
                Values = new object?[] { 1000L + i, name, "Fam", "T1", i == 0 ? "001" : $"M-{i}", 1250.0, 25.0, null, "10.43" },
                Kinds = new[] { CellKind.ReadOnly, CellKind.ReadOnly, CellKind.ReadOnly, CellKind.Editable, CellKind.Editable,
                                CellKind.Type, CellKind.Editable, CellKind.Missing, CellKind.Editable },
            });
        }
        s.Lists[8] = new() { "GROUND FLOOR", "10.43", "ROOF" };
        return s;
    }

    [Fact]
    public void RoundTrip_keeps_keys_rows_and_values()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts"), Sheet("Air Terminals", 2) }, Options);

        var read = WorkbookReader.Read(File());

        Assert.Empty(read.Problems);
        Assert.Equal(new[] { "Ducts", "Air Terminals" }, read.Sheets.Select(s => s.Name));
        var ducts = read.Sheets[0];
        Assert.Equal(Columns().Select(c => c.Key), ducts.Columns.Select(c => c.Key));
        Assert.Equal(3, ducts.Rows.Count);
        Assert.Equal("uid-Ducts-0", ducts.Rows[0].UniqueId);
        Assert.Equal(1000, ducts.Rows[0].ElementId);
        Assert.Equal("001", ducts.Rows[0].Values[4]);   // text keeps leading zeros
        Assert.Equal(1250.0, ducts.Rows[0].Values[5]);  // numbers stay numbers
        Assert.Equal("10.43", ducts.Rows[0].Values[8]); // a name that looks like a number stays text
        Assert.Null(ducts.Rows[0].Values[7]);
    }

    [Fact]
    public void Header_has_four_lines_and_reader_uses_the_first()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options);

        using (var wb = new XLWorkbook(File()))
        {
            var ws = wb.Worksheet("Ducts");
            var width = ws.Cell(WorkbookFormat.HeaderRow, WorkbookFormat.FirstParamCol + 5).GetString().Split('\n');
            Assert.Equal(new[] { "Width [mm]", "Double", "Type", "Dimensions" }, width);
            // same title + kind → origin appended (04 §2)
            Assert.StartsWith("Insulation Thickness (Shared) [mm]\n", ws.Cell(WorkbookFormat.HeaderRow, WorkbookFormat.FirstParamCol + 6).GetString());
            Assert.StartsWith("Insulation Thickness (Project) [mm]\n", ws.Cell(WorkbookFormat.HeaderRow, WorkbookFormat.FirstParamCol + 7).GetString());
            Assert.Equal("Element Id\nCustom Parameter\n\n", ws.Cell(WorkbookFormat.HeaderRow, WorkbookFormat.FirstParamCol).GetString());
        }

        var read = WorkbookReader.Read(File());
        Assert.Equal("Width", read.Sheets[0].Columns[5].Name);
    }

    [Fact]
    public void Editing_the_hidden_key_row_is_refused()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts"), Sheet("Pipes") }, Options);
        using (var wb = new XLWorkbook(File()))
        {
            wb.Worksheet("Ducts").Cell(WorkbookFormat.KeyRow, WorkbookFormat.FirstParamCol + 4).Value = "I|BIP:ALL_MODEL_COMMENTS";
            wb.Save();
        }

        var read = WorkbookReader.Read(File());

        Assert.Equal(new[] { "Pipes" }, read.Sheets.Select(s => s.Name));
        Assert.Contains(read.Problems, p => p.Contains("'Ducts'") && p.Contains("mapping row"));
    }

    [Fact]
    public void Deleting_and_sorting_rows_is_allowed()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options);
        using (var wb = new XLWorkbook(File()))
        {
            wb.Worksheet("Ducts").Row(WorkbookFormat.FirstDataRow).Delete();
            wb.Save();
        }

        var read = WorkbookReader.Read(File());

        Assert.Empty(read.Problems);
        Assert.Equal(2, read.Sheets[0].Rows.Count);
    }

    [Fact]
    public void Second_export_into_the_same_file_keeps_earlier_sheets_importable()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options);
        WorkbookWriter.Write(File(), new[] { Sheet("Pipes") }, Options);

        var read = WorkbookReader.Read(File());

        Assert.Empty(read.Problems);
        Assert.Equal(new[] { "Ducts", "Pipes" }, read.Sheets.Select(s => s.Name).OrderBy(n => n));
        // the Ducts dropdown must still point at its own (unchanged) list
        using var wb = new XLWorkbook(File());
        var lists = wb.Worksheet(WorkbookFormat.ListsSheet);
        Assert.Equal("GROUND FLOOR", lists.Cell(1, 1).GetString());
    }

    [Fact]
    public void Conflicts_and_keep_both_rename_the_new_sheet()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options);

        Assert.Equal(new[] { "Ducts" }, WorkbookWriter.Conflicts(File(), new[] { "Ducts", "Pipes" }));

        WorkbookWriter.Write(File(), new[] { Sheet("Ducts", 1) },
            new WorkbookOptions { DocumentTitle = "Test.rvt", ReplaceExistingSheets = false });
        var read = WorkbookReader.Read(File());
        Assert.Empty(read.Problems);
        Assert.Equal(new[] { "Ducts", "Ducts (2)" }, read.Sheets.Select(s => s.Name).OrderBy(n => n));
        Assert.Single(read.Sheets.Single(s => s.Name == "Ducts (2)").Rows);
    }

    [Fact]
    public void Replace_overwrites_the_sheet_in_place()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options);
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts", 1) }, Options);

        var read = WorkbookReader.Read(File());
        Assert.Empty(read.Problems);
        Assert.Single(read.Sheets);
        Assert.Single(read.Sheets[0].Rows);
    }

    [Fact]
    public void Cancel_does_not_touch_the_file()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();

        Assert.Throws<OperationCanceledException>(() =>
            WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, Options, ct: cts.Token));
        Assert.False(System.IO.File.Exists(File()));
    }

    [Fact]
    public void Instructions_sheet_is_first_and_optional()
    {
        WorkbookWriter.Write(File("a.xlsx"), new[] { Sheet("Ducts") }, Options);
        WorkbookWriter.Write(File("b.xlsx"), new[] { Sheet("Ducts") },
            new WorkbookOptions { IncludeInstructions = false });

        using (var a = new XLWorkbook(File("a.xlsx")))
            Assert.Equal(WorkbookFormat.InstructionsSheet, a.Worksheets.First(w => w.Visibility == XLWorksheetVisibility.Visible).Name);
        using (var b = new XLWorkbook(File("b.xlsx")))
            Assert.False(b.Worksheets.Contains(WorkbookFormat.InstructionsSheet));
    }

    [Fact]
    public void Protection_locks_read_only_cells_only()
    {
        WorkbookWriter.Write(File(), new[] { Sheet("Ducts") }, new WorkbookOptions { ProtectReadOnly = true });

        using var wb = new XLWorkbook(File());
        var ws = wb.Worksheet("Ducts");
        Assert.True(ws.IsProtected);
        var r = WorkbookFormat.FirstDataRow;
        Assert.True(ws.Cell(r, WorkbookFormat.FirstParamCol).Style.Protection.Locked);       // Element Id
        Assert.False(ws.Cell(r, WorkbookFormat.FirstParamCol + 4).Style.Protection.Locked);  // Mark
        Assert.False(ws.Cell(r, WorkbookFormat.FirstParamCol + 5).Style.Protection.Locked);  // type value
        Assert.True(ws.Cell(r, WorkbookFormat.FirstParamCol + 7).Style.Protection.Locked);   // missing
    }
}
