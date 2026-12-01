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
    public void Templates_Transfer_ChosenCategoriesAndFilterModes()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var templates = TemplateService.ReadTemplates(doc);
            var src = (View)doc.GetElement(templates.Single(t => t.Name == "DL Template A").Id.ToElementId());
            var walls = new ElementId(BuiltInCategory.OST_Walls);
            var rooms = new ElementId(BuiltInCategory.OST_Rooms);
            var doors = new ElementId(BuiltInCategory.OST_Doors);
            var red = new Color(255, 0, 0);
            var blue = new Color(0, 0, 255);
            View dst;
            ElementId fA, fB, fOwn;
            using (var t = new Transaction(doc, "prepare"))
            {
                t.Start();
                fA = ParameterFilterElement.Create(doc, "DL F-A", new List<ElementId> { walls }).Id;
                fB = ParameterFilterElement.Create(doc, "DL F-B", new List<ElementId> { walls }).Id;
                fOwn = ParameterFilterElement.Create(doc, "DL F-Own", new List<ElementId> { walls }).Id;
                foreach (var f in src.GetFilters()) src.RemoveFilter(f);
                src.AddFilter(fA); src.SetFilterOverrides(fA, new OverrideGraphicSettings().SetProjectionLineColor(red));
                src.AddFilter(fB); src.SetFilterOverrides(fB, new OverrideGraphicSettings().SetProjectionLineColor(red));
                src.SetCategoryHidden(rooms, true);
                src.SetCategoryHidden(doors, true);
                dst = (View)doc.GetElement(TemplateService.DuplicateTemplate(doc, src));
                foreach (var f in dst.GetFilters()) dst.RemoveFilter(f);
                dst.SetCategoryHidden(rooms, false);
                dst.SetCategoryHidden(doors, false);
                dst.AddFilter(fA); dst.SetFilterOverrides(fA, new OverrideGraphicSettings().SetProjectionLineColor(blue));
                dst.AddFilter(fOwn);
                t.Commit();
            }

            var vg = TemplateService.VgCategories(doc, src.Id.Id());
            Assert.That(vg.Select(v => v.Label), Has.Member("Model · " + Category.GetCategory(doc, BuiltInCategory.OST_Doors).Name));
            Assert.That(TemplateService.TemplateFilters(doc, src.Id.Id()).Select(f => f.Name), Is.EqualTo(new[] { "DL F-A", "DL F-B" }));
            var keys = new[] { TemplateService.VgKey, TemplateService.FiltersKey };
            var targets = new List<long> { dst.Id.Id() };
            string Report(List<DocumentLink.Core.Staging.ReportRow> r) => string.Join("\n", r.Select(x => $"{x.Item} {x.Action}: {x.Message}"));

            // Only Doors from V/G; Add new only: F-A keeps its blue, F-B added, F-Own kept.
            var r1 = TemplateService.Transfer(doc, src.Id.Id(), targets, keys, new TemplateService.TransferOptions
                { Categories = new HashSet<long> { doors.Id() }, FilterMode = TemplateService.FilterMode.AddNew });
            Assert.That(r1.Where(r => r.Result == DocumentLink.Core.Staging.ReportResult.Error), Is.Empty, Report(r1));
            Assert.That(dst.GetCategoryHidden(doors), Is.True);
            Assert.That(dst.GetCategoryHidden(rooms), Is.False, "rooms not chosen");
            Assert.That(dst.GetFilterOverrides(fA).ProjectionLineColor.Blue, Is.EqualTo(255), "existing filter untouched");
            Assert.That(dst.GetFilters().Select(f => f.Id()), Is.EquivalentTo(new[] { fA.Id(), fB.Id(), fOwn.Id() }));

            // Add + overwrite, only F-A chosen: F-A turns red.
            TemplateService.Transfer(doc, src.Id.Id(), targets, keys, new TemplateService.TransferOptions
                { Categories = new HashSet<long>(), Filters = new HashSet<long> { fA.Id() }, FilterMode = TemplateService.FilterMode.AddOverwrite });
            Assert.That(dst.GetFilterOverrides(fA).ProjectionLineColor.Red, Is.EqualTo(255));
            Assert.That(dst.GetFilters(), Has.Count.EqualTo(3));

            // Replace all: exactly the source filters in source order.
            TemplateService.Transfer(doc, src.Id.Id(), targets, keys, new TemplateService.TransferOptions { FilterMode = TemplateService.FilterMode.ReplaceAll });
            Assert.That(dst.GetOrderedFilters().Select(f => f.Id()), Is.EqualTo(new[] { fA.Id(), fB.Id() }));
            Assert.That(dst.GetCategoryHidden(rooms), Is.True, "all categories when none chosen");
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
