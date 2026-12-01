using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace DocumentLink.Tests.Revit;

/// <summary>Template Transfer: Revit Links display settings (Revit 2024+).</summary>
public class LinkTemplateTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Templates_Transfer_RevitLinkOverrides()
    {
        var doc = _app.NewProjectDocument(UnitSystem.Metric);
        try
        {
            View src, dst;
            ElementId linkType;
            using (var t = new Transaction(doc, "prepare"))
            {
                t.Start();
                var path = ModelPathUtils.ConvertUserVisiblePathToModelPath(Fixtures.BasicArch(_app));
                linkType = RevitLinkType.Create(doc, path, new RevitLinkOptions(false)).ElementId;
                RevitLinkInstance.Create(doc, linkType);
                var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().First();
                var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(v => v.ViewFamily == ViewFamily.FloorPlan);
                var plan = ViewPlan.Create(doc, vft.Id, level.Id);
                src = plan.CreateViewTemplate();
                dst = plan.CreateViewTemplate();
                src.SetLinkOverrides(linkType, new RevitLinkGraphicsSettings { LinkVisibilityType = LinkVisibility.Custom });
                t.Commit();
            }
            Assert.That(dst.GetLinkOverrides(linkType)?.LinkVisibilityType, Is.Not.EqualTo(LinkVisibility.Custom));
            var settings = TemplateService.ReadSettings(doc, src.Id.Id());
            Assert.That(settings.Single(s => s.Key == TemplateService.LinksKey).Copyable);

            var report = TemplateService.Transfer(doc, src.Id.Id(), new List<long> { dst.Id.Id() }, new[] { TemplateService.LinksKey });
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            Assert.That(dst.GetLinkOverrides(linkType)?.LinkVisibilityType, Is.EqualTo(LinkVisibility.Custom));
        }
        finally { doc.Close(false); }
    }
}
