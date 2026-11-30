using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using Xunit;

namespace DocumentLink.Tests;

public class SheetTableExcelTests
{
    [Fact]
    public void Round_trip_finds_columns_by_header_and_new_rows_have_no_id()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_st_{Guid.NewGuid():N}.xlsx");
        try
        {
            var rows = new[]
            {
                new SheetTableRow { Id = 11, Number = "A-101", Name = "Plan", TitleBlock = "A1 : A1", Params = { ["Drawn By"] = "UB" } },
                new SheetTableRow { Id = 12, Number = "A-102", Name = "Sections", TitleBlock = "<None>", Params = { ["Drawn By"] = "" } },
            };
            SheetTableExcel.Write(path, "Sheets", rows, new[] { "Drawn By" }, new[] { "<None>", "A1 : A1" });
            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet("Sheets");
                ws.Column(3).InsertColumnsBefore(1);         // user inserts a column: headers still match
                ws.Cell(1, 3).Value = "Notes";
                ws.Cell(3, 4).Value = "Sections renamed";
                ws.Cell(4, 2).Value = "A-103";               // new row: no id
                ws.Cell(4, 4).Value = "Details";
                wb.Save();
            }
            var back = SheetTableExcel.Read(path, "Sheets");
            Assert.Equal(3, back.Count);
            Assert.Equal(11, back[0].Id);
            Assert.Equal("UB", back[0].Params["Drawn By"]);
            Assert.Equal("A1 : A1", back[0].TitleBlock);
            Assert.Equal("Sections renamed", back[1].Name);
            Assert.Null(back[2].Id);
            Assert.Equal(("A-103", "Details"), (back[2].Number, back[2].Name));
            Assert.True(back[0].Params.ContainsKey("Notes"));
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Placeholder_workbook_has_no_title_block_column()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_st_{Guid.NewGuid():N}.xlsx");
        try
        {
            SheetTableExcel.Write(path, "Placeholders", new[] { new SheetTableRow { Id = 5, Number = "P-1", Name = "Later" } }, Array.Empty<string>(), null);
            var back = SheetTableExcel.Read(path, "Placeholders");
            Assert.Null(back[0].TitleBlock);
            Assert.Empty(back[0].Params);
        }
        finally { File.Delete(path); }
    }
}
