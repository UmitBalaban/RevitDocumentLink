using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Views tab: any view parameter as an extra column – listed, read as Properties shows it, written back by Apply.</summary>
public class ViewParamColumnTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Views_ParamColumns_CropViewAndComments_ReadAndApply()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            var crop = LabelUtils.GetLabelFor(BuiltInParameter.VIEWER_CROP_REGION);
            var lookups = ViewService.Lookups(doc);
            Assert.That(lookups.Parameters, Has.Member(crop));
            Assert.That(lookups.Parameters, Has.No.Member(LabelUtils.GetLabelFor(BuiltInParameter.VIEW_NAME)), "fixed columns are not offered");

            var plans = ViewService.ReadViews(doc, new[] { crop })
                .Where(v => v.ViewType == nameof(ViewType.FloorPlan) && v.TemplateId < 0 && v.Params.ContainsKey(crop) && !v.ReadOnlyParams.Contains(crop))
                .Take(3).ToList();
            Assert.That(plans, Has.Count.EqualTo(3));
            Assert.That(plans.Select(p => p.Params[crop]), Is.All.AnyOf("Yes", "No"));

            var changes = plans.Select(p => new ViewChange { Id = p.Id, Values = { [ViewProps.ParamPrefix + crop] = p.Params[crop] == "Yes" ? "No" : "Yes" } }).ToList();
            var report = ViewService.Apply(doc, changes);
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            foreach (var p in plans)
            {
                var v = (View)doc.GetElement(p.Id.ToElementId());
                Assert.That(v.CropBoxActive, Is.EqualTo(p.Params[crop] == "No"), v.Name);
            }

            var bad = ViewService.Apply(doc, new[] { new ViewChange { Id = plans[0].Id, Values = { [ViewProps.ParamPrefix + "No Such Param"] = "x" } } });
            Assert.That(bad.Single(r => r.Result == ReportResult.Error).Message, Does.Contain("no such parameter"));
        }
        finally { doc.Close(false); }
    }
}
