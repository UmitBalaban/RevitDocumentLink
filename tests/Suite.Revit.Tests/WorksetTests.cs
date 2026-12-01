using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Families;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Families F2 (Worksets): 3 rules on a workshared model; the preview (first matching rule) is what Apply does.</summary>
public class WorksetTests
{
    public const int Version = 1;
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    /// <summary>workshared_v1.rvt (central): basic_arch + wall types "DL Ext 300", "DL Int 100", "DL Fire 200" (2 walls each).</summary>
    private string Fixture()
    {
        var path = Path.Combine(Fixtures.Folder, $"workshared_v{Version}.rvt");
        if (File.Exists(path)) return path;
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            using (var t = new Transaction(doc, "types"))
            {
                t.Start();
                var basic = new FilteredElementCollector(doc).OfClass(typeof(WallType)).Cast<WallType>().First(w => w.Kind == WallKind.Basic);
                var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).First();
                var y = 20.0;
                foreach (var name in new[] { "DL Ext 300", "DL Int 100", "DL Fire 200" })
                {
                    var type = basic.Duplicate(name);
                    for (var i = 0; i < 2; i++, y += 5)
                        Wall.Create(doc, Line.CreateBound(new XYZ(0, y, 0), new XYZ(10, y, 0)), type.Id, level.Id, 10, 0, false, false);
                }
                t.Commit();
            }
            doc.EnableWorksharing("Shared Levels and Grids", "Workset1");
            var options = new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 };
            options.SetWorksharingOptions(new WorksharingSaveAsOptions { SaveAsCentral = true });
            doc.SaveAs(path, options);
        }
        finally { doc.Close(false); }
        return path;
    }

    private Document OpenDetached() =>
        _app.OpenDocumentFile(ModelPathUtils.ConvertUserVisiblePathToModelPath(Fixture()),
            new OpenOptions { DetachFromCentralOption = DetachFromCentralOption.DetachAndPreserveWorksets });

    [Test]
    public void Worksets_ThreeRules_PreviewMatchesResult()
    {
        var doc = OpenDetached();
        try
        {
            Assert.That(doc.IsWorkshared, Is.True);
            var ids = new Dictionary<string, long>();
            foreach (var name in new[] { "Exterior", "Fire", "Architecture" }) ids[name] = WorksetService.Create(doc, name);
            Assert.That(WorksetService.Worksets(doc).Select(w => w.Label), Is.SupersetOf(new[] { "Exterior", "Fire", "Architecture", "Workset1" }));

            var rules = new WorksetRuleSet
            {
                Rules =
                {
                    new() { Categories = { "Walls" }, Field = WorksetRule.TypeField, Op = RuleOp.Contains, Value = "Ext", Workset = "Exterior" },
                    new() { Categories = { "Walls" }, Field = WorksetRule.TypeField, Op = RuleOp.BeginsWith, Value = "DL Fire", Workset = "Fire" },
                    new() { Field = WorksetRule.FamilyField, Op = RuleOp.Equals_, Value = "Basic Wall", Workset = "Architecture" },
                },
            };
            var rows = WorksetService.ReadRows(new UIDocument(doc), ElementScope.WholeModel);
            Assert.That(rows.Where(r => r.TypeName.StartsWith("DL ")).Sum(r => r.Count), Is.EqualTo(6));
            var preview = rows.Select(r => (Row: r, Rule: rules.FirstMatch(r.Category, f => f == WorksetRule.TypeField ? r.TypeName : f == WorksetRule.FamilyField ? r.FamilyName : null)))
                .Where(x => x.Rule >= 0).ToList();
            var expected = preview.ToDictionary(x => x.Row.TypeId, x => ids[rules.Rules[x.Rule].Workset]);
            Assert.That(preview.Single(x => x.Row.TypeName == "DL Ext 300").Rule, Is.EqualTo(0));
            Assert.That(preview.Single(x => x.Row.TypeName == "DL Fire 200").Rule, Is.EqualTo(1));
            Assert.That(preview.Single(x => x.Row.TypeName == "DL Int 100").Rule, Is.EqualTo(2));

            var report = Timing.Measure(nameof(Worksets_ThreeRules_PreviewMatchesResult), "apply",
                () => WorksetService.Apply(doc, preview.Select(x => (x.Row, expected[x.Row.TypeId])).ToList()));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item}: {r.Message}")));

            var after = WorksetService.ReadRows(new UIDocument(doc), ElementScope.WholeModel).ToDictionary(r => r.TypeId);
            foreach (var kv in expected) Assert.That(after[kv.Key].WorksetId, Is.EqualTo(kv.Value), after[kv.Key].TypeName);

            WorksetService.Rename(doc, ids["Fire"], "Fire rated");
            Assert.That(WorksetService.Worksets(doc).Any(w => w.Label == "Fire rated"), Is.True);
        }
        finally { doc.Close(false); }
    }
}
