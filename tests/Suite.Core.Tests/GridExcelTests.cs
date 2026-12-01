using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using Xunit;

namespace DocumentLink.Tests;

public class GridExcelTests
{
    [Fact]
    public void Round_trip_by_header_with_dropdowns_and_read_only_columns()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_grid_{Guid.NewGuid():N}.xlsx");
        try
        {
            var cols = new[]
            {
                new GridColumn("Element Id", ReadOnly: true), new GridColumn("Name"),
                new GridColumn("Detail Level", new[] { "Coarse", "Medium", "Fine" }), new GridColumn("Scale"),
            };
            GridExcel.Write(path, "Views", cols, new[] { new[] { "11", "Level 1", "Medium", "100" }, new[] { "12", "Level 2", "Fine", "50" } });
            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet("Views");
                Assert.True(wb.Worksheet("Lists").Visibility != XLWorksheetVisibility.Visible);
                Assert.True(ws.Cell(2, 3).HasDataValidation);
                ws.Column(2).InsertColumnsBefore(1);   // user inserts a column
                ws.Cell(1, 2).Value = "Notes";
                ws.Cell(3, 3).Value = "Level 2 renamed";
                ws.Row(5).Cell(1).Value = "";          // nothing: blank rows are skipped
                wb.Save();
            }
            var rows = GridExcel.Read(path, "Views");
            Assert.Equal(2, rows.Count);
            Assert.Equal("Level 2 renamed", rows[1]["Name"]);
            Assert.Equal("50", rows[1]["scale"]);       // headers are case-insensitive
            Assert.Equal("", rows[0]["Notes"]);
        }
        finally { File.Delete(path); }
    }
}
