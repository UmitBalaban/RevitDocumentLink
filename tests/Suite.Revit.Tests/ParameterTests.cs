using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Parameters module (P2): lookups, create + bind in one Apply, rebind, validation, shared file backup.</summary>
public class ParameterTests
{
    private static readonly string[] TwelveCategories =
    {
        "OST_Walls", "OST_Doors", "OST_Windows", "OST_Floors", "OST_Roofs", "OST_Ceilings", "OST_Rooms",
        "OST_DuctCurves", "OST_PipeCurves", "OST_MechanicalEquipment", "OST_LightingFixtures", "OST_ElectricalEquipment",
    };

    private Application _app = null!;
    private string _sharedFile = "";
    private string _previousShared = "";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        _previousShared = _app.SharedParametersFilename ?? "";
        var dir = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _sharedFile = Path.Combine(dir, "dl_shared.txt");
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        try { Directory.Delete(Path.GetDirectoryName(_sharedFile)!, true); } catch { /* temp */ }
    }

    private static List<ParamChange> ThirtyNew(ParamLookups l)
    {
        string Spec(string label) => l.DataTypes.First(d => d.Label == label || d.Label.StartsWith(label + " (")).Id;
        var specs = new[] { Spec("Text"), Spec("Length"), Spec("Integer") };
        var groups = l.Groups.Where(g => g.Id.Length > 0).Take(2).Select(g => g.Id).ToArray();
        return Enumerable.Range(1, 30).Select(i => new ParamChange
        {
            Def = new ParamDef
            {
                Name = $"DL_P{i:00}", SharedGroup = i <= 15 ? "DL A" : "DL B", DataType = specs[i % 3], Group = groups[i % 2],
                IsInstance = i % 2 == 1, Description = $"test {i}", Categories = TwelveCategories.ToList(),
            },
        }).ToList();
    }

    [Test]
    public void Params_Apply_Creates30SharedParametersBoundTo12Categories()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var lookups = Timing.Measure(nameof(Params_Apply_Creates30SharedParametersBoundTo12Categories), "lookups", () => ParameterService.Lookups(doc));
            Assert.That(lookups.DataTypes.Select(d => d.Label).Distinct().Count(), Is.EqualTo(lookups.DataTypes.Count), "data type labels unique");
            Assert.That(lookups.Categories.Select(c => c.Id), Is.SupersetOf(TwelveCategories));

            var changes = ThirtyNew(lookups);
            var report = Timing.Measure(nameof(Params_Apply_Creates30SharedParametersBoundTo12Categories), "apply",
                () => ParameterService.Apply(_app, doc, changes, _sharedFile));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item}: {r.Message}")));
            Assert.That(_app.SharedParametersFilename ?? "", Is.EqualTo(_previousShared), "Revit's shared file setting restored");

            var existing = ParameterService.ReadExisting(doc).Where(e => e.Def.Name.StartsWith("DL_P")).ToList();
            Assert.That(existing.Count, Is.EqualTo(30));
            foreach (var c in changes)
            {
                var e = existing.Single(x => x.Def.Name == c.Def.Name).Def;
                Assert.That(e.IsShared, c.Def.Name);
                Assert.That(e.IsInstance, Is.EqualTo(c.Def.IsInstance), c.Def.Name);
                Assert.That(e.Group, Is.EqualTo(c.Def.Group), c.Def.Name);
                Assert.That(e.DataType, Is.EqualTo(c.Def.DataType), c.Def.Name);
                Assert.That(e.Categories, Is.EquivalentTo(TwelveCategories), c.Def.Name);
            }
            var wall = new FilteredElementCollector(doc).OfClass(typeof(Wall)).First();
            Assert.That(wall.LookupParameter("DL_P01"), Is.Not.Null, "instance parameter on a wall");

            // The file now holds the definitions in two groups.
            Assert.That(File.ReadAllText(_sharedFile), Does.Contain("DL_P30").And.Contain("DL A").And.Contain("DL B"));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Params_Apply_RebindsExistingAndBacksUpTheFile()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var l = ParameterService.Lookups(doc);
            var one = ThirtyNew(l).Take(1).ToList();
            one[0].Def.Name = "DL_Rebind";
            ParameterService.Apply(_app, doc, one, _sharedFile);

            var (id, def) = ParameterService.ReadExisting(doc).Single(e => e.Def.Name == "DL_Rebind");
            var edited = def.Clone();
            edited.Categories = new List<string> { "OST_Walls", "OST_Doors" };
            edited.IsInstance = false;
            var report = ParameterService.Apply(_app, doc, new[] { new ParamChange { Def = edited, ExistingId = id, Original = def } }, _sharedFile);
            Assert.That(report.Single().Action, Is.EqualTo("rebound"), string.Join("\n", report.Select(r => r.Message)));

            var after = ParameterService.ReadExisting(doc).Single(e => e.Def.Name == "DL_Rebind").Def;
            Assert.That(after.IsInstance, Is.False);
            Assert.That(after.Categories, Is.EquivalentTo(new[] { "OST_Walls", "OST_Doors" }));

            // A second Apply with new definitions backs up the (now existing) file.
            var more = ThirtyNew(l).Take(1).ToList();
            more[0].Def.Name = "DL_Backup";
            var r2 = ParameterService.Apply(_app, doc, more, _sharedFile);
            Assert.That(r2.Any(r => r.Action == "backup" && File.Exists(r.Message)), "timestamped backup written");
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Params_Validate_FlagsDuplicatesClashesAndMissingFields()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var l = ParameterService.Lookups(doc);
            var text = l.DataTypes.First(d => d.Label == "Text").Id;
            var length = l.DataTypes.First(d => d.Label.StartsWith("Length")).Id;
            ParameterService.Apply(_app, doc, new[] { new ParamChange { Def = new ParamDef { Name = "DL_Taken", DataType = text, Categories = { "OST_Walls" } } } }, _sharedFile);

            ParamChange New(string name, string spec, params string[] cats) => new() { Def = new ParamDef { Name = name, DataType = spec, Categories = cats.ToList() } };
            var errors = ParameterService.Validate(doc, new[]
            {
                New("DL_Same", text, "OST_Walls"), New("dl_same", text, "OST_Walls"),  // duplicate in table
                New("DL_Taken", length, "OST_Walls"),                                  // exists with other data type
                New("DL_NoCats", text),                                                 // no categories
                New("Bad:Name", text, "OST_Walls"),                                     // forbidden character
                New("DL_Ok", text, "OST_Walls"),
            });
            Assert.That(errors[0], Does.Contain("twice"));
            Assert.That(errors[1], Does.Contain("twice"));
            Assert.That(errors[2], Does.Contain("different data type"));
            Assert.That(errors[3], Is.EqualTo("no categories"));
            Assert.That(errors[4], Does.Contain(":"));
            Assert.That(errors[5], Is.Empty);
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Params_Excel_RoundTripsWithRevitLabels()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        var path = Path.Combine(Path.GetDirectoryName(_sharedFile)!, "params.xlsx");
        try
        {
            var l = ParameterService.Lookups(doc);
            var defs = ThirtyNew(l).Select(c => c.Def).ToList();
            ParamTableExcel.Write(path, defs, l);
            var problems = new List<string>();
            var back = ParamTableExcel.Read(path, l, problems);
            Assert.That(problems, Is.Empty);
            Assert.That(back.Select(d => (d.Name, d.DataType, d.Group, d.IsInstance)), Is.EqualTo(defs.Select(d => (d.Name, d.DataType, d.Group, d.IsInstance))));
            Assert.That(back[0].Categories, Is.EquivalentTo(TwelveCategories));
        }
        finally { doc.Close(false); }
    }
}
