using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using Xunit;

namespace DocumentLink.Tests;

public class SheetRevisionsExcelTests
{
    private static readonly List<RevisionInfo> Revs = new()
    {
        new() { Id = 101, Sequence = 1, Description = "Issued for review" },
        new() { Id = 102, Sequence = 2, Description = "Tender" },
        new() { Id = 103, Sequence = 3, Description = "Construction" },
    };

    private static List<SheetRevisions> Sheets() => new()
    {
        new() { SheetId = 1, Number = "A-101", Original = new() { 101 }, Additional = new() { 101 } },
        new() { SheetId = 2, Number = "A-102", Clouded = new() { 102 } },
    };

    [Fact]
    public void Round_trip_with_edits_sets_the_x_cells_and_ignores_clouds()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_rev_{Guid.NewGuid():N}.xlsx");
        try
        {
            SheetRevisionsExcel.Write(path, Sheets(), Revs);
            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet(SheetRevisionsExcel.SheetName);
                Assert.Equal("Seq 2 · Tender", ws.Cell(1, 4).GetString());
                Assert.Equal("x", ws.Cell(2, 3).GetString());
                Assert.Equal("cloud", ws.Cell(3, 4).GetString());
                ws.Cell(2, 3).Value = "";        // remove Seq 1 from A-101
                ws.Cell(2, 5).Value = "X";       // add Seq 3
                ws.Cell(3, 3).Value = "x";       // add Seq 1 to A-102
                ws.Cell(4, 1).Value = "Z-999";
                ws.Cell(4, 3).Value = "x";
                wb.Save();
            }
            var sheets = Sheets();
            var errors = SheetRevisionsExcel.Import(path, sheets, Revs);
            Assert.Equal(new long[] { 103 }, sheets[0].Additional);
            Assert.True(sheets[0].IsChanged);
            Assert.Equal(new long[] { 101 }, sheets[1].Additional);
            Assert.Single(errors);
            Assert.StartsWith("Z-999", errors[0]);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Unknown_revision_columns_are_reported_and_other_revisions_are_kept()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_rev_{Guid.NewGuid():N}.xlsx");
        try
        {
            SheetRevisionsExcel.Write(path, Sheets(), Revs.Take(1).ToList());   // only Seq 1 in the file
            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet(SheetRevisionsExcel.SheetName);
                ws.Cell(1, 4).Value = "Seq 9 · Ghost";
                wb.Save();
            }
            var sheets = Sheets();
            sheets[0].Additional.Add(102);   // not in the file: stays
            var errors = SheetRevisionsExcel.Import(path, sheets, Revs);
            Assert.Equal(new long[] { 101, 102 }, sheets[0].Additional);
            Assert.Contains(errors, e => e.Contains("Seq 9"));
        }
        finally { File.Delete(path); }
    }
}
