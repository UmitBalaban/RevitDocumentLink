using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>"Keep schedule formatting" export: texts as Revit shows them, title merged, headings frozen, sheet protected.</summary>
public class ScheduleFormatTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ScheduleFormat_WallSchedule_TextsMergesProtection()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var id = ElementSource.ListSchedules(doc, null).Single(i => i.Name == Fixtures.WallScheduleName).Id;
            var table = Timing.Measure(nameof(ScheduleFormat_WallSchedule_TextsMergesProtection), "read", () => ScheduleTables.Read(doc, id));
            var dump = string.Join("\n", table.Rows.Take(4).Select(r => string.Join(" | ", r.Select(c => c.Text))));

            Assert.That(table.Columns, Is.EqualTo(Fixtures.WallScheduleFields.Length), dump);
            Assert.That(table.Rows[0][0].Text, Is.EqualTo(Fixtures.WallScheduleName), dump);
            Assert.That(table.Merges, Has.Some.Matches<(int Row, int Col, int LastRow, int LastCol)>(m => m.Row == 0 && m.LastCol == table.Columns - 1), "title merged across");
            Assert.That(table.HeaderRows, Is.GreaterThanOrEqualTo(2), $"title + headings, got {table.HeaderRows}\n{dump}");
            var dataRows = table.Rows.Count - table.HeaderRows;
            Assert.That(dataRows, Is.GreaterThanOrEqualTo(Fixtures.Levels * Fixtures.WallsPerLevel), dump);

            var path = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", $"fmt_{Guid.NewGuid():N}.xlsx");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            ScheduleExcel.Write(path, new[] { table });
            using var wb = new XLWorkbook(path);
            var ws = wb.Worksheet(1);
            Assert.That(ws.Name, Is.EqualTo(Fixtures.WallScheduleName));
            Assert.That(ws.IsProtected);
            Assert.That(ws.Cell(1, 1).GetString(), Is.EqualTo(Fixtures.WallScheduleName));
            Assert.That(ws.Cell(table.HeaderRows + 1, 1).GetString(), Is.EqualTo(table.Rows[table.HeaderRows][0].Text));
            File.Delete(path);
        }
        finally { doc.Close(false); }
    }
}
