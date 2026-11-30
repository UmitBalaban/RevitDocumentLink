using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>View Templates + Template Transfer (V2): V/G + filters + a parameter to 5 templates; rename/duplicate/delete.</summary>
public class TemplateTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    private string ViewsFixture() => new ViewTestsFixture(_app).Path;

    [Test]
    public void Templates_Transfer_VgFiltersAndDetailLevel_ToFiveTemplates()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var templates = TemplateService.ReadTemplates(doc);
            var src = (View)doc.GetElement(templates.Single(t => t.Name == "DL Template A").Id.ToElementId());
            var walls = new ElementId(BuiltInCategory.OST_Walls);
            var red = new Color(255, 0, 0);
            var targets = new List<long>();
            using (var t = new Transaction(doc, "prepare"))
            {
                t.Start();
                var filter = ParameterFilterElement.Create(doc, "DL Filter", new List<ElementId> { walls });
                src.AddFilter(filter.Id);
                src.SetFilterOverrides(filter.Id, new OverrideGraphicSettings().SetProjectionLineColor(red));
                src.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Rooms), true);
                src.get_Parameter(BuiltInParameter.VIEW_DETAIL_LEVEL).Set((int)ViewDetailLevel.Fine);
                var model = src.GetViewDisplayModel(); model.Transparency = 40; src.SetViewDisplayModel(model);
                for (var i = 1; i <= 5; i++)
                {
                    var d = TemplateService.DuplicateTemplate(doc, src);
                    var dv = (View)doc.GetElement(d);
                    dv.Name = $"DL Target {i}";
                    foreach (var f in dv.GetFilters()) dv.RemoveFilter(f);
                    dv.SetCategoryHidden(new ElementId(BuiltInCategory.OST_Rooms), false);
                    dv.get_Parameter(BuiltInParameter.VIEW_DETAIL_LEVEL).Set((int)ViewDetailLevel.Coarse);
                    targets.Add(d.Id());
                }
                t.Commit();
            }

            var settings = TemplateService.ReadSettings(doc, src.Id.Id());
            Assert.That(settings.Where(s => long.TryParse(s.Label, out _)), Is.Empty, "every setting has a name, none is a bare id");
            var display = settings.Single(s => s.Key == ((long)(int)BuiltInParameter.GRAPHIC_DISPLAY_OPTIONS_MODEL).ToString());
            var range = settings.Single(s => s.Key == ((long)(int)BuiltInParameter.PLAN_VIEW_RANGE).ToString());
            Assert.That(display.Copyable && range.Copyable, "Model Display and View Range can be copied");
            var detailKey = settings.Single(s => s.Kind == "Parameter" && s.Key == ((long)(int)BuiltInParameter.VIEW_DETAIL_LEVEL).ToString()).Key;
            var report = Timing.Measure(nameof(Templates_Transfer_VgFiltersAndDetailLevel_ToFiveTemplates), "transfer",
                () => TemplateService.Transfer(doc, src.Id.Id(), targets, new[] { TemplateService.VgKey, TemplateService.FiltersKey, detailKey, display.Key, range.Key }));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            foreach (var id in targets)
            {
                var v = (View)doc.GetElement(id.ToElementId());
                Assert.That(v.GetViewDisplayModel().Transparency, Is.EqualTo(40), v.Name + " model display");
                var f = v.GetFilters().Single();
                Assert.That(v.GetFilterOverrides(f).ProjectionLineColor.Red, Is.EqualTo(255), v.Name);
                Assert.That(v.GetCategoryHidden(new ElementId(BuiltInCategory.OST_Rooms)), Is.True, v.Name);
                Assert.That(v.get_Parameter(BuiltInParameter.VIEW_DETAIL_LEVEL).AsInteger(), Is.EqualTo((int)ViewDetailLevel.Fine), v.Name);
            }

            // Schedule templates have no V/G: reading must not throw, transfer warns instead of failing.
            long sched;
            using (var t = new Transaction(doc, "schedule template"))
            {
                t.Start();
                sched = ViewSchedule.CreateSchedule(doc, walls).CreateViewTemplate().Id.Id();
                t.Commit();
            }
            Assert.That(TemplateService.ReadSettings(doc, sched).Where(s => s.Kind == "V/G"), Is.Empty, "schedule template lists no V/G rows");
            var sr = TemplateService.Transfer(doc, src.Id.Id(), new List<long> { sched }, new[] { TemplateService.VgKey, TemplateService.FiltersKey });
            Assert.That(sr.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", sr.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Templates_Apply_RenameSwapDuplicateDelete()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var ts = TemplateService.ReadTemplates(doc);
            var a = ts.Single(t => t.Name == "DL Template A");
            var b = ts.Single(t => t.Name == "DL Template B");
            var report = TemplateService.Apply(doc, new List<(long, string?, bool, bool)>
            {
                (a.Id, "DL Template B", false, false), (b.Id, "DL Template A", false, false), // swap
                (a.Id, "DL Template C", false, true),                                         // duplicate of (old) A
            });
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            var after = TemplateService.ReadTemplates(doc);
            Assert.That(after.Single(t => t.Id == a.Id).Name, Is.EqualTo("DL Template B"));
            Assert.That(after.Single(t => t.Id == b.Id).Name, Is.EqualTo("DL Template A"));
            var c = after.Single(t => t.Name == "DL Template C");

            TemplateService.Apply(doc, new List<(long, string?, bool, bool)> { (c.Id, null, true, false) });
            Assert.That(TemplateService.ReadTemplates(doc).Any(t => t.Name == "DL Template C"), Is.False);
        }
        finally { doc.Close(false); }
    }
}

/// <summary>Shares the views fixture of <see cref="ViewTests"/>.</summary>
internal sealed class ViewTestsFixture
{
    public string Path { get; }
    public ViewTestsFixture(Application app)
    {
        var path = System.IO.Path.Combine(Fixtures.Folder, $"views_v{ViewTests.ViewsVersion}.rvt");
        if (!File.Exists(path)) Assert.Inconclusive("Run ViewTests first (they build views_v1.rvt).");
        Path = path;
    }
}
