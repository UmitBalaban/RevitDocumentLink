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

    [Test]
    public void ProjectStandards_LineStylesCreateAndEdit_FamiliesSheet()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        var path = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", $"ps_{Guid.NewGuid():N}.xlsx");
        try
        {
            var rows = ObjectStyleService.Read(doc);
            var patterns = ObjectStyleService.Patterns(doc);
            var (lc, ld) = LineStyleTable.ToGrid(rows, patterns);
            Assert.That(ld, Is.Not.Empty, "the empty project has line styles");
            var (fc, fd) = FamilyListTable.ToGrid(HealthService.ListTypes(doc).Select(t => (t.Category, t.FamilyName, t.TypeName, t.Instances, t.IsInPlace)));
            var (oc, od) = ObjectStyleTable.ToGrid(rows, patterns, ObjectStyleService.Materials(doc));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            GridExcel.Write(path, new[] { new GridSheet(ObjectStyleTable.Sheet, oc, od), new GridSheet(LineStyleTable.Sheet, lc, ld), new GridSheet(FamilyListTable.Sheet, fc, fd) });
            Assert.That(GridExcel.HasSheet(path, FamilyListTable.Sheet));

            var grid = GridExcel.Read(path, LineStyleTable.Sheet);
            var first = grid[0];
            var firstName = first[LineStyleTable.HName];
            first[LineStyleTable.HWeight] = "9";
            grid.Add(new Dictionary<string, string> { [LineStyleTable.HName] = "DL New Line", [LineStyleTable.HWeight] = "4", [LineStyleTable.HColor] = "0,0,255" });
            var (lines, problems) = LineStyleTable.FromGrid(grid);
            Assert.That(problems, Is.Empty);
            var (objects, _) = ObjectStyleTable.FromGrid(GridExcel.Read(path, ObjectStyleTable.Sheet)); // unchanged sheet: must not undo the line edit

            var report = ObjectStyleService.Apply(doc, objects, lines);
            var lineCat = Category.GetCategory(doc, BuiltInCategory.OST_Lines);
            var made = lineCat.SubCategories.Cast<Category>().Single(c => c.Name == "DL New Line");
            Assert.That(made.GetLineWeight(GraphicsStyleType.Projection), Is.EqualTo(4));
            Assert.That(made.LineColor.Blue, Is.EqualTo(255));
            Assert.That(lineCat.SubCategories.Cast<Category>().Single(c => c.Name == firstName).GetLineWeight(GraphicsStyleType.Projection), Is.EqualTo(9));
            Assert.That(report.Count(r => r.Action == "line style created"), Is.EqualTo(1), string.Join("\n", report.Select(r => $"{r.Item} {r.Action} {r.Message}")));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action} {r.Message}")));
        }
        finally { doc.Close(false); try { File.Delete(path); } catch (IOException) { } }
    }
}
