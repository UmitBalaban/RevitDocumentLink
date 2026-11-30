using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Sheets tab (S1): 50 sheets from a template with 3 views (with detailing) + schedule; renumber swap, title block, parameters, delete; print sets.</summary>
public class SheetTests
{
    private const string TbParam = "DL Drawn";
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    /// <summary>Title block family from the A1 metric template with an instance text parameter and two types; loaded into <paramref name="doc"/>.</summary>
    private (FamilySymbol A, FamilySymbol B) LoadTitleBlock(Document doc)
    {
        var rft = Directory.GetFiles(_app.FamilyTemplatePath, "*.rft", SearchOption.AllDirectories)
            .FirstOrDefault(f => f.IndexOf("Titleblock", StringComparison.OrdinalIgnoreCase) >= 0 && Path.GetFileName(f).StartsWith("A1", StringComparison.OrdinalIgnoreCase));
        if (rft is null) Assert.Inconclusive("No A1 title block family template installed.");
        var path = Path.Combine(Fixtures.Folder, "DL Title Block.rfa");
        if (!File.Exists(path))
        {
            var fam = _app.NewFamilyDocument(rft);
            try
            {
                using (var t = new Transaction(fam, "tb"))
                {
                    t.Start();
                    fam.FamilyManager.AddParameter(TbParam, GroupTypeId.Text, SpecTypeId.String.Text, true);
                    if (fam.FamilyManager.CurrentType is null) fam.FamilyManager.NewType("A1");
                    t.Commit();
                }
                fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
            }
            finally { fam.Close(false); }
        }
        doc.LoadFamily(path, out var family);
        family ??= new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().First(f => f.Name == "DL Title Block");
        var a = (FamilySymbol)doc.GetElement(family.GetFamilySymbolIds().First());
        var b = (FamilySymbol)a.Duplicate(a.Name + " B");
        a.Activate();
        b.Activate();
        return (a, b);
    }

    private static int DetailLines(Document doc, ElementId viewId) =>
        new FilteredElementCollector(doc, viewId).OfClass(typeof(CurveElement)).GetElementCount();

    [Test]
    public void Sheets_FromTemplate_50Sheets_3ViewsWithDetailingAndSchedule()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            ViewSheet template;
            using (var t = new Transaction(doc, "template sheet"))
            {
                t.Start();
                var (tb, _) = LoadTitleBlock(doc);
                template = ViewSheet.Create(doc, tb.Id);
                template.SheetNumber = "T-001";
                template.Name = "Template";
                doc.Regenerate();
                var tbi = new FilteredElementCollector(doc, template.Id).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().First();
                tbi.LookupParameter(TbParam).Set("UB");
                var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                    .Where(v => !v.IsTemplate && v.Name.StartsWith("DL View")).OrderBy(v => v.Name).Take(3).ToList();
                for (var i = 0; i < 3; i++)
                {
                    doc.Create.NewDetailCurve(plans[i], Line.CreateBound(XYZ.Zero, new XYZ(10, 0, 0)));
                    Viewport.Create(doc, template.Id, plans[i].Id, new XYZ(0.3 + i * 0.6, 0.8, 0));
                }
                var schedule = ViewSchedule.CreateSchedule(doc, new ElementId(BuiltInCategory.OST_Walls));
                schedule.Name = "DL Sheet Schedule";
                ScheduleSheetInstance.Create(doc, template.Id, schedule.Id, new XYZ(1.5, 1.5, 0));
                t.Commit();
            }
            var changes = Enumerable.Range(1, 50).Select(i => new SheetChange
            {
                Id = template.Id.Id(), Create = true, Options = new SheetCopyOptions { Views = ViewCopy.WithDetailing },
                Values = { [SheetProps.Number] = $"N-{i:000}", [SheetProps.Name] = $"New {i}" },
            }).ToList();
            var report = Timing.Measure(nameof(Sheets_FromTemplate_50Sheets_3ViewsWithDetailingAndSchedule), "apply",
                () => SheetService.Apply(doc, changes));
            Assert.That(report.Where(r => r.Result != ReportResult.Ok), Is.Empty, string.Join("\n", report.Where(r => r.Result != ReportResult.Ok).Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var tplCenters = template.GetAllViewports().Select(id => ((Viewport)doc.GetElement(id)).GetBoxCenter()).OrderBy(p => p.X).ToList();
            var sheets = SheetService.ReadSheets(doc, new[] { TbParam });
            var created = sheets.Where(s => s.Number.StartsWith("N-")).ToList();
            Assert.That(created, Has.Count.EqualTo(50));
            Assert.That(created[0].Name, Is.EqualTo("New 1"));
            foreach (var info in created)
            {
                var s = (ViewSheet)doc.GetElement(info.Id.ToElementId());
                var vps = s.GetAllViewports().Select(id => (Viewport)doc.GetElement(id)).OrderBy(v => v.GetBoxCenter().X).ToList();
                Assert.That(vps, Has.Count.EqualTo(3), info.Number);
                for (var i = 0; i < 3; i++)
                {
                    Assert.That(vps[i].GetBoxCenter().DistanceTo(tplCenters[i]), Is.LessThan(1e-6), $"{info.Number} position");
                    Assert.That(DetailLines(doc, vps[i].ViewId), Is.GreaterThan(0), $"{info.Number} detailing copied");
                }
                Assert.That(info.Views, Does.Contain("DL Sheet Schedule"), info.Number);
                Assert.That(info.TitleBlock, Does.StartWith("DL Title Block"), info.Number);
            }
            var tbValues = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType()
                .Where(e => created.Any(c => c.Id == e.OwnerViewId.Id())).Select(e => e.LookupParameter(TbParam).AsString()).ToList();
            Assert.That(tbValues, Has.Count.EqualTo(50).And.All.EqualTo("UB"), "title block values copied");
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Sheets_Apply_SwapNumbersRenameTitleBlockParamsDelete()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            FamilySymbol b;
            var ids = new List<long>();
            using (var t = new Transaction(doc, "sheets"))
            {
                t.Start();
                (var a, b) = LoadTitleBlock(doc);
                foreach (var n in new[] { "A-1", "A-2", "A-3", "A-9" })
                {
                    var s = ViewSheet.Create(doc, a.Id);
                    s.SheetNumber = n;
                    s.Name = "Sheet " + n;
                    ids.Add(s.Id.Id());
                }
                var plan = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v => !v.IsTemplate && v.Name == "DL View 010");
                Viewport.Create(doc, ids[3].ToElementId(), plan.Id, new XYZ(1, 1, 0));
                t.Commit();
            }
            var before = SheetService.ReadSheets(doc, new[] { "Drawn By" });
            Assert.That(before.Single(s => s.Number == "A-9").PlacedViews, Is.EqualTo(new[] { "DL View 010" }), "views that become unplaced on delete");
            Assert.That(before.Select(s => s.Number).Where(n => n.StartsWith("A-")), Is.EqualTo(new[] { "A-1", "A-2", "A-3", "A-9" }), "natural order");

            var changes = new List<SheetChange>
            {
                new() { Id = ids[0], Values = { [SheetProps.Number] = "A-2" } },
                new() { Id = ids[1], Values = { [SheetProps.Number] = "A-1" } },
                new() { Id = ids[2], Values = { [SheetProps.Name] = "Renamed", [SheetProps.TitleBlock] = b.Id.Id().ToString(), ["Drawn By"] = "UB" } },
                new() { Id = ids[3], Delete = true },
            };
            var report = SheetService.Apply(doc, changes);
            Assert.That(report.Where(r => r.Result != ReportResult.Ok), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var after = SheetService.ReadSheets(doc, new[] { "Drawn By" });
            Assert.That(after.Single(s => s.Id == ids[0]).Number, Is.EqualTo("A-2"));
            Assert.That(after.Single(s => s.Id == ids[1]).Number, Is.EqualTo("A-1"));
            var third = after.Single(s => s.Id == ids[2]);
            Assert.That(third.Name, Is.EqualTo("Renamed"));
            Assert.That(third.TitleBlockTypeId, Is.EqualTo(b.Id.Id()));
            Assert.That(third.Params["Drawn By"], Is.EqualTo("UB"));
            Assert.That(after.Any(s => s.Id == ids[3]), Is.False, "deleted");
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Sheets_PrintSet_CreateAndUpdate()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            var ids = new List<long>();
            using (var t = new Transaction(doc, "sheets"))
            {
                t.Start();
                for (var i = 1; i <= 3; i++) ids.Add(ViewSheet.Create(doc, ElementId.InvalidElementId).Id.Id());
                t.Commit();
            }
            SheetService.SavePrintSet(doc, "DL Print", ids.Take(2));
            Assert.That(SheetService.Lookups(doc).PrintSets.Single(s => s.Name == "DL Print").UniqueIds, Has.Count.EqualTo(2));
            SheetService.SavePrintSet(doc, "DL Print", ids);
            var set = SheetService.Lookups(doc).PrintSets.Single(s => s.Name == "DL Print");
            Assert.That(set.UniqueIds, Has.Count.EqualTo(3), "updated in place, not a second set");
        }
        finally { doc.Close(false); }
    }
}

/// <summary>Placeholders (S4): create, duplicate, convert with a template and empty; values carried over, placeholders removed.</summary>
public class PlaceholderTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Placeholders_CreateDuplicateConvert()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            ViewSheet template;
            using (var t = new Transaction(doc, "template"))
            {
                t.Start();
                template = ViewSheet.Create(doc, ElementId.InvalidElementId);
                template.SheetNumber = "T-1";
                var plan = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v => !v.IsTemplate && v.Name == "DL View 050");
                Viewport.Create(doc, template.Id, plan.Id, new XYZ(1, 1, 0));
                t.Commit();
            }
            string Errors(List<ReportRow> r) => string.Join("\n", r.Where(x => x.Result != ReportResult.Ok).Select(x => $"{x.Item} {x.Action}: {x.Message}"));

            var create = new[] { "P-1", "P-2", "P-3" }.Select(n => new SheetChange
            {
                Create = true, Placeholder = true, Values = { [SheetProps.Number] = n, [SheetProps.Name] = "Name " + n },
            }).ToList();
            create[0].Values["Drawn By"] = "UB";
            Assert.That(Errors(SheetService.Apply(doc, create)), Is.Empty);
            var all = SheetService.ReadSheets(doc, new[] { "Drawn By" });
            var p1 = all.Single(s => s.Number == "P-1");
            Assert.That(p1.IsPlaceholder, Is.True);
            Assert.That(p1.Params["Drawn By"], Is.EqualTo("UB"));

            var dup = new SheetChange { Id = p1.Id, Create = true, Placeholder = true, Values = { [SheetProps.Number] = "P-4", [SheetProps.Name] = "Name P-1" } };
            var p2 = all.Single(s => s.Number == "P-2");
            var convert = new List<SheetChange>
            {
                dup,
                new() { Id = template.Id.Id(), Create = true, ReplacesPlaceholder = p1.Id, Values = { [SheetProps.Number] = "P-1", [SheetProps.Name] = "Name P-1" } },
                new() { Id = -1, Create = true, ReplacesPlaceholder = p2.Id, Values = { [SheetProps.Number] = "P-2", [SheetProps.Name] = "Name P-2", [SheetProps.TitleBlock] = "-1" } },
            };
            Assert.That(Errors(SheetService.Apply(doc, convert)), Is.Empty);

            var after = SheetService.ReadSheets(doc, new[] { "Drawn By" });
            var s1 = after.Single(s => s.Number == "P-1");
            Assert.That(s1.IsPlaceholder, Is.False, "P-1 is a real sheet now");
            Assert.That(s1.Name, Is.EqualTo("Name P-1"));
            Assert.That(s1.Views, Has.Count.EqualTo(1), "template view copied");
            Assert.That(s1.Params["Drawn By"], Is.EqualTo("UB"), "placeholder value carried over");
            Assert.That(after.Single(s => s.Number == "P-2").IsPlaceholder, Is.False);
            Assert.That(after.Where(s => s.IsPlaceholder).Select(s => s.Number).OrderBy(n => n), Is.EqualTo(new[] { "P-3", "P-4" }));
            Assert.That(after.Any(s => s.Id == p1.Id || s.Id == p2.Id), Is.False, "converted placeholders deleted");
        }
        finally { doc.Close(false); }
    }
}
