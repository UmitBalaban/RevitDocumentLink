using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Families;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Families F4: health check of the 21 fixture families with one seeded broken family (overlapping lines warning + bad name).</summary>
public class HealthTests
{
    private Application _app = null!;
    private const string Broken = "DL_Fam_07";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    /// <summary>Two identical model lines in the family: Revit keeps an "overlap" warning in the family document.</summary>
    private static void SeedWarning(Document doc)
    {
        var family = new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Single(f => f.Name == Broken);
        var famDoc = doc.EditFamily(family);
        try
        {
            using (var t = new Transaction(famDoc, "Seed"))
            {
                t.Start();
                // The overlap warning must stay in the document but must not open Revit's modal warning dialog (it hangs the test run).
                var options = t.GetFailureHandlingOptions();
                options.SetForcedModalHandling(false);
                options.SetFailuresPreprocessor(new KeepWarnings());
                t.SetFailureHandlingOptions(options);
                var plane = SketchPlane.Create(famDoc, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                var line = Line.CreateBound(XYZ.Zero, new XYZ(3, 0, 0));
                famDoc.FamilyCreate.NewModelCurve(line, plane);
                famDoc.FamilyCreate.NewModelCurve(line, plane);
                t.Commit();
            }
            famDoc.LoadFamily(doc, new Reload());
        }
        finally { famDoc.Close(false); }
    }

    private sealed class KeepWarnings : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a) => FailureProcessingResult.Continue;
    }

    private sealed class Reload : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues) { overwriteParameterValues = false; return true; }
        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        { source = FamilySource.Family; overwriteParameterValues = false; return true; }
    }

    [Test]
    public void Health_21Families_SeededBrokenFamilyReported()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        try
        {
            SeedWarning(doc);
            var types = HealthService.ListTypes(doc);
            Assert.That(types.Select(t => t.FamilyName).Distinct().Count(), Is.EqualTo(FamilyFixtures.Targets + 1));

            var rules = HealthRuleSet.Default();
            rules.Get(HealthRuleSet.Naming).Severity = Severity.Error;
            rules.Get(HealthRuleSet.Naming).Value = @"^DL_(Fam_\d\d|Source)$";
            var temp = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", "health_" + Guid.NewGuid().ToString("N"));
            var families = types.GroupBy(t => t.FamilyId).Select(g => g.First()).ToList();
            var facts = Timing.Measure(nameof(Health_21Families_SeededBrokenFamilyReported), "read21",
                () => families.ToDictionary(f => f.FamilyName, f => HealthService.Read(doc, f.FamilyId, temp)));

            TestContext.Out.WriteLine($"stored path of {Broken}: '{facts[Broken].StoredPath}', size {facts[Broken].FileSize}");
            Assert.That(facts.Values.Where(f => f.OpenError.Length > 0).Select(f => f.Name + ": " + f.OpenError), Is.Empty);
            Assert.That(facts.Values.Select(f => f.FileSize), Is.All.GreaterThan(0), "file size from file or temporary save");
            Assert.That(Directory.Exists(temp) ? Directory.GetFiles(temp) : Array.Empty<string>(), Is.Empty, "temporary saves deleted");

            var broken = HealthEvaluator.Evaluate(facts[Broken], "x", 0, rules);
            Assert.That(broken.Select(m => m.Text), Has.Some.StartsWith("Revit warning:"), string.Join("\n", broken.Select(m => m.Text)));
            Assert.That(HealthEvaluator.Status(broken), Is.EqualTo(HealthStatus.Warning)); // name matches, warning + no parameters

            var source = facts[FamilyFixtures.Source];
            Assert.That(source.OwnParameters, Is.EqualTo(5));
            Assert.That(source.SharedParameters, Has.Count.EqualTo(2));
            Assert.That(HealthEvaluator.Status(HealthEvaluator.Evaluate(source, "x", 1, rules)), Is.EqualTo(HealthStatus.Ok));

            var others = facts.Values.Where(f => f.Name != Broken && f.Name != FamilyFixtures.Source).ToList();
            Assert.That(others.SelectMany(f => f.Warnings), Is.Empty);
            rules.Get(HealthRuleSet.Naming).Value = "^DL_Source$";
            Assert.That(others.Select(f => HealthEvaluator.Status(HealthEvaluator.Evaluate(f, "x", 1, rules))), Is.All.EqualTo(HealthStatus.Error));
        }
        finally { doc.Close(false); }
    }
}
