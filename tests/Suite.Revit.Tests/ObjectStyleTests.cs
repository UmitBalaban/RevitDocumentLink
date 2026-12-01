using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace DocumentLink.Tests.Revit;

/// <summary>Project Standards: Object Styles to a workbook and back (weights, colour, pattern, bad values reported).</summary>
public class ObjectStyleTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ObjectStyles_WorkbookRoundTrip_WallsChanged()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        var path = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", $"os_{Guid.NewGuid():N}.xlsx");
        try
        {
            var rows = Timing.Measure(nameof(ObjectStyles_WorkbookRoundTrip_WallsChanged), "read", () => ObjectStyleService.Read(doc));
            var patterns = ObjectStyleService.Patterns(doc);
            Assert.That(rows.Count, Is.GreaterThan(100));
            var walls = rows.Single(r => r.Id == (long)(int)BuiltInCategory.OST_Walls);
            Assert.That(walls.HasCut && walls.HasMaterial);
            var dash = patterns.First(p => p != ObjectStyleText.Solid);

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var (cols, data) = ObjectStyleTable.ToGrid(rows, patterns, ObjectStyleService.Materials(doc));
            GridExcel.Write(path, ObjectStyleTable.Sheet, cols, data);
            var grid = GridExcel.Read(path, ObjectStyleTable.Sheet);
            var w = grid.Single(g => g[ObjectStyleTable.HId] == walls.Id.ToString());
            w[ObjectStyleTable.HProj] = "5";
            w[ObjectStyleTable.HCut] = "7";
            w[ObjectStyleTable.HColor] = "255,0,0";
            w[ObjectStyleTable.HPattern] = dash;
            var doors = grid.Single(g => g[ObjectStyleTable.HId] == ((long)(int)BuiltInCategory.OST_Doors).ToString());
            doors[ObjectStyleTable.HColor] = "not a colour";
            var (back, problems) = ObjectStyleTable.FromGrid(grid);
            Assert.That(problems, Is.Empty);

            var report = Timing.Measure(nameof(ObjectStyles_WorkbookRoundTrip_WallsChanged), "apply", () => ObjectStyleService.Apply(doc, back));
            var cat = Category.GetCategory(doc, BuiltInCategory.OST_Walls);
            Assert.That(cat.GetLineWeight(GraphicsStyleType.Projection), Is.EqualTo(5));
            Assert.That(cat.GetLineWeight(GraphicsStyleType.Cut), Is.EqualTo(7));
            Assert.That(cat.LineColor.Red, Is.EqualTo(255));
            Assert.That(doc.GetElement(cat.GetLinePatternId(GraphicsStyleType.Projection))?.Name, Is.EqualTo(dash));
            Assert.That(report.Count(r => r.Result == ReportResult.Ok), Is.EqualTo(4), string.Join("\n", report.Select(r => $"{r.Item} {r.Action} {r.Message}")));
            Assert.That(report.Single(r => r.Result == ReportResult.Error).Item, Does.StartWith("Doors"));
        }
        finally { doc.Close(false); try { File.Delete(path); } catch (IOException) { } }
    }
}
