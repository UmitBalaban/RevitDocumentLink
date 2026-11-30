using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Align Views (V4): 30 plan viewports aligned by model coordinates within 1 mm; non-plan falls back to position.</summary>
public class AlignTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Align_ThirtyPlans_ByModelCoordinates_Within1mm()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>()
                .Where(v => !v.IsTemplate && v.Name.StartsWith("DL View")).OrderBy(v => v.Name).Take(31).ToList();
            var viewports = new List<Viewport>();
            ElementId? draftingVp = null;
            var rnd = new Random(7);
            double Mm(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
            using (var t = new Transaction(doc, "sheets"))
            {
                t.Start();
                for (var i = 0; i < plans.Count; i++)
                {
                    var v = plans[i];
                    v.CropBoxActive = true;
                    var shift = Mm(1000 * i);
                    v.CropBox = new BoundingBoxXYZ { Min = new XYZ(-Mm(2000) + shift, -Mm(2000), -10), Max = new XYZ(Mm(12000) + shift, Mm(10000), 10) };
                    var sheet = ViewSheet.Create(doc, ElementId.InvalidElementId);
                    sheet.SheetNumber = $"DL-{i:000}";
                    viewports.Add(Viewport.Create(doc, sheet.Id, v.Id, new XYZ(Mm(200 + rnd.Next(300)), Mm(150 + rnd.Next(200)), 0)));
                }
                var draftType = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().FirstOrDefault(x => x.ViewFamily == ViewFamily.Drafting);
                if (draftType is not null)
                {
                    var d = ViewDrafting.Create(doc, draftType.Id);
                    doc.Create.NewDetailCurve(d, Line.CreateBound(XYZ.Zero, new XYZ(Mm(1000), 0, 0))); // empty views can't be placed
                    var s = ViewSheet.Create(doc, ElementId.InvalidElementId);
                    s.SheetNumber = "DL-D";
                    draftingVp = Viewport.Create(doc, s.Id, d.Id, new XYZ(Mm(400), Mm(300), 0)).Id;
                }
                t.Commit();
            }

            var listed = AlignService.ListViewports(doc);
            Assert.That(listed.Count(l => l.Sheet.StartsWith("DL-")), Is.EqualTo(plans.Count + (draftingVp is null ? 0 : 1)));
            var reference = viewports[0];
            var targets = viewports.Skip(1).Select(v => v.Id.Id()).ToList();
            if (draftingVp is not null) targets.Add(draftingVp.Id());

            var report = Timing.Measure(nameof(Align_ThirtyPlans_ByModelCoordinates_Within1mm), "align",
                () => AlignService.Align(doc, reference.Id.Id(), targets, byModel: true, applyScopeBox: false));
            Assert.That(report.Count(r => r.Action == "aligned by model coordinates"), Is.EqualTo(30), string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            if (draftingVp is not null) Assert.That(report.Single(r => r.ElementId == draftingVp.Id()).Action, Is.EqualTo("aligned by position (fallback)"));

            var refPoint = AlignService.SheetPointOfOrigin(reference, plans[0])!;
            for (var i = 1; i < viewports.Count; i++)
            {
                var p = AlignService.SheetPointOfOrigin(viewports[i], plans[i])!;
                Assert.That(UnitUtils.ConvertFromInternalUnits(new XYZ(p.X - refPoint.X, p.Y - refPoint.Y, 0).GetLength(), UnitTypeId.Millimeters), Is.LessThan(1.0), plans[i].Name + " " + report.First(r => r.ElementId == viewports[i].Id.Id()).Message + $" now {p.X * 304.8:0.0},{p.Y * 304.8:0.0} refnow {refPoint.X * 304.8:0.0},{refPoint.Y * 304.8:0.0}");
            }
        }
        finally { doc.Close(false); }
    }
}
