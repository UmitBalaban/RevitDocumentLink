using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Views tab (V1): 200 renames + template on 100 in one Apply, swap, duplicate/delete, template lock, sets.</summary>
public class ViewTests
{
    public const int ViewsVersion = 1;
    public const int PlanCount = 200;
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    /// <summary>views_v1.rvt = basic_arch + 200 floor plans "DL View 001…" over the 3 levels + templates "DL Template A/B" (B controls detail level).</summary>
    private string ViewsFixture()
    {
        var path = Path.Combine(Fixtures.Folder, $"views_v{ViewsVersion}.rvt");
        if (File.Exists(path)) return path;
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            using (var t = new Transaction(doc, "views"))
            {
                t.Start();
                var vft = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>()
                    .FirstOrDefault(x => x.ViewFamily == ViewFamily.FloorPlan);
                if (vft is null) Assert.Inconclusive("No floor plan view type in the empty project.");
                var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
                ViewPlan? first = null;
                for (var i = 0; i < PlanCount; i++)
                {
                    var v = ViewPlan.Create(doc, vft!.Id, levels[i % levels.Count].Id);
                    v.Name = $"DL View {i + 1:000}";
                    first ??= v;
                }
                var a = first!.CreateViewTemplate(); a.Name = "DL Template A";
                var b = first.CreateViewTemplate(); b.Name = "DL Template B";
                // A controls nothing we edit; B controls detail level.
                var detail = new ElementId(BuiltInParameter.VIEW_DETAIL_LEVEL);
                a.SetNonControlledTemplateParameterIds(a.GetTemplateParameterIds());
                b.SetNonControlledTemplateParameterIds(b.GetTemplateParameterIds().Where(id => id != detail).ToList());
                t.Commit();
            }
            doc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { doc.Close(false); }
        return path;
    }

    private static long TemplateId(ViewLookups l, string name) => long.Parse(l.Templates.Single(t => t.Label == name).Id);

    [Test]
    public void Views_Apply_Rename200AndTemplate100_InOneApply()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var views = Timing.Measure(nameof(Views_Apply_Rename200AndTemplate100_InOneApply), "read", () => ViewService.ReadViews(doc))
                .Where(v => v.Name.StartsWith("DL View")).ToList();
            Assert.That(views.Count, Is.EqualTo(PlanCount));
            var l = ViewService.Lookups(doc);
            var a = TemplateId(l, "DL Template A");

            var recipe = new NameRecipe
            {
                Tokens =
                {
                    new NameToken { Kind = TokenKind.Field, Value = "Level" }, new NameToken { Kind = TokenKind.Text, Value = " - Plan " },
                    new NameToken { Kind = TokenKind.Counter, Start = 1, Step = 1, Digits = 3 },
                },
            };
            var changes = views.Select((v, i) =>
            {
                var c = new ViewChange { Id = v.Id };
                c.Values[ViewProps.Name] = recipe.Build(f => f == "Level" ? v.Level : null, i);
                if (i < 100) c.Values[ViewProps.Template] = a.ToString();
                return c;
            }).ToList();

            var report = Timing.Measure(nameof(Views_Apply_Rename200AndTemplate100_InOneApply), "apply", () => ViewService.Apply(doc, changes));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Where(r => r.Result == ReportResult.Error).Take(5).Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var after = ViewService.ReadViews(doc).Where(v => v.Name.Contains(" - Plan ")).ToList();
            Assert.That(after.Count, Is.EqualTo(PlanCount));
            Assert.That(after.Count(v => v.TemplateId == a), Is.EqualTo(100));
            Assert.That(after.Select(v => v.Name), Does.Contain($"{Fixtures.LevelNames[0]} - Plan 001"));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Views_Apply_SwapsNamesDuplicatesDeletesAndRespectsTemplateLock()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var views = ViewService.ReadViews(doc).Where(v => v.Name.StartsWith("DL View")).OrderBy(v => v.Name).ToList();
            var l = ViewService.Lookups(doc);
            var b = TemplateId(l, "DL Template B");
            var (v1, v2, v3, v4) = (views[0], views[1], views[2], views[3]);

            // Step 1: swap v1 <-> v2, duplicate v3 with detailing and name it, delete v4, put template B on v3.
            var report = ViewService.Apply(doc, new List<ViewChange>
            {
                new() { Id = v1.Id, Values = { [ViewProps.Name] = v2.Name } },
                new() { Id = v2.Id, Values = { [ViewProps.Name] = v1.Name } },
                new() { Id = v3.Id, Duplicate = "WithDetailing", Values = { [ViewProps.Name] = "DL Copy" } },
                new() { Id = v4.Id, Delete = true },
                new() { Id = v3.Id, Values = { [ViewProps.Template] = b.ToString() } },
            });
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            var after = ViewService.ReadViews(doc);
            Assert.That(after.Single(v => v.Id == v1.Id).Name, Is.EqualTo(v2.Name));
            Assert.That(after.Single(v => v.Id == v2.Id).Name, Is.EqualTo(v1.Name));
            Assert.That(after.Any(v => v.Name == "DL Copy"));
            Assert.That(after.Any(v => v.Id == v4.Id), Is.False);
            var locked = after.Single(v => v.Id == v3.Id);
            Assert.That(locked.Controlled, Does.Contain(ViewProps.DetailLevel), "template B controls detail level");

            // Step 2: detail level on a template-controlled view is refused and reported, scale (not controlled) is set.
            var r2 = ViewService.Apply(doc, new List<ViewChange> { new() { Id = v3.Id, Values = { [ViewProps.DetailLevel] = "Fine", [ViewProps.Scale] = "50" } } });
            Assert.That(r2.Single(r => r.Action.StartsWith(ViewProps.DetailLevel)).Result, Is.EqualTo(ReportResult.Error));
            Assert.That(r2.Single(r => r.Action.StartsWith(ViewProps.Scale)).Result, Is.EqualTo(ReportResult.Ok));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Views_Sets_AreStoredInTheDocument()
    {
        var doc = _app.OpenDocumentFile(ViewsFixture());
        try
        {
            var ids = ViewService.ReadViews(doc).Take(5).Select(v => v.UniqueId).ToList();
            SetStore.Write(doc, new[] { new NamedSet { Name = "Issue 1", UniqueIds = ids }, new NamedSet { Name = "Empty" } });
            var back = SetStore.Read(doc);
            Assert.That(back.Select(s => s.Name), Is.EqualTo(new[] { "Issue 1", "Empty" }));
            Assert.That(back[0].UniqueIds, Is.EqualTo(ids));
        }
        finally { doc.Close(false); }
    }
}
