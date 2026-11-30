using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>View Range (V3): +300 mm cut plane on 40 plans; template-controlled views reported, or changed via their template.</summary>
public class ViewRangeTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ViewRange_Plus300Cut_On40Plans_TemplateControlledReported()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            Assert.That(ViewRangeService.UnitLabel(doc), Does.Contain("mm").Or.Contain("Millimeter"));
            var all = ViewRangeService.Read(doc).Where(r => r.Name.StartsWith("DL View")).OrderBy(r => r.Name).Take(40).ToList();
            Assert.That(all.Count, Is.EqualTo(40));
            var rangeParam = new ElementId(BuiltInParameter.PLAN_VIEW_RANGE);
            var templateA = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Single(v => v.IsTemplate && v.Name == "DL Template A");
            using (var t = new Transaction(doc, "prepare"))
            {
                t.Start();
                templateA.SetNonControlledTemplateParameterIds(templateA.GetTemplateParameterIds().Where(i => i != rangeParam).ToList());
                foreach (var r in all.Take(5)) ((View)doc.GetElement(r.Id.ToElementId())).ViewTemplateId = templateA.Id;
                t.Commit();
            }

            var before = ViewRangeService.Read(doc).ToDictionary(r => r.Id);
            Assert.That(before[all[0].Id].ControlledBy, Is.EqualTo("DL Template A"));
            var changes = all.Select(r => new RangeChange
            {
                Id = r.Id,
                Cut = new RangePlane { LevelId = before[r.Id].Cut.LevelId, Offset = before[r.Id].Cut.Offset + 300 },
            }).ToList();

            var report = Timing.Measure(nameof(ViewRange_Plus300Cut_On40Plans_TemplateControlledReported), "apply",
                () => ViewRangeService.Apply(doc, changes, editTemplates: false));
            Assert.That(report.Count(r => r.Action == "not changed"), Is.EqualTo(5));
            Assert.That(report.Count(r => r.Action == "view range set"), Is.EqualTo(35));
            var after = ViewRangeService.Read(doc).ToDictionary(r => r.Id);
            foreach (var r in all.Skip(5)) Assert.That(after[r.Id].Cut.Offset, Is.EqualTo(before[r.Id].Cut.Offset + 300).Within(0.01), r.Name);
            foreach (var r in all.Take(5)) Assert.That(after[r.Id].Cut.Offset, Is.EqualTo(before[r.Id].Cut.Offset).Within(0.01), r.Name);

            // Same change through the template: changed once, all 5 views follow.
            var r2 = ViewRangeService.Apply(doc, changes.Take(5).ToList(), editTemplates: true);
            Assert.That(r2.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", r2.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            var tpl = ((ViewPlan)templateA).GetViewRange();
            Assert.That(UnitUtils.ConvertFromInternalUnits(tpl.GetOffset(PlanViewPlane.CutPlane), UnitTypeId.Millimeters),
                Is.EqualTo(before[all[0].Id].Cut.Offset + 300).Within(0.01));
        }
        finally { doc.Close(false); }
    }
}
