using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Transfer tab (P4): 5 parameters to 20 families within budget, renamed copy + formula, stop part-way.</summary>
public class TransferTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    /// <summary>Loading an edited family back gives it a new element id, so look it up by name again.</summary>
    private static long IdOf(Document doc, string name) => FamilyDocs.ListFamilies(doc).Single(f => f.Name == name).Id;

    [Test]
    public void Transfer_FiveParameters_ToTwentyFamilies()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        try
        {
            var families = FamilyDocs.ListFamilies(doc);
            var source = families.Single(f => f.Name == FamilyFixtures.Source);
            var targets = families.Where(f => f.Name.StartsWith("DL_Fam_")).ToList();
            Assert.That(targets.Count, Is.EqualTo(FamilyFixtures.Targets));

            var ps = Timing.Measure(nameof(Transfer_FiveParameters_ToTwentyFamilies), "read", () => FamilyDocs.ReadParameters(doc, source.Id));
            Assert.That(ps.Select(p => p.Name), Is.SupersetOf(new[] { "DL_Text", "DL_Len", "DL_Double", "DL_SharedA", "DL_SharedB" }));
            ps = ps.Where(p => p.Name.StartsWith("DL_")).ToList();
            ps.Single(p => p.Name == "DL_Len").TargetName = "DL_Length"; // renamed copy; the formula must follow
            Assert.That(ps.Single(p => p.Name == "DL_Double").Formula, Does.Contain("DL_Len"));

            var report = new List<ReportRow>();
            Timing.Measure(nameof(Transfer_FiveParameters_ToTwentyFamilies), "transfer20", () =>
            {
                foreach (var t in targets) report.AddRange(FamilyDocs.Transfer(_app, doc, t.Id, ps, copyFormulas: true));
                return 0;
            });
            Assert.That(report.Where(r => r.Result != ReportResult.Ok), Is.Empty, string.Join("\n", report.Where(r => r.Result != ReportResult.Ok).Select(r => $"{r.Item}: {r.Message}")));

            var after = FamilyDocs.ReadParameters(doc, IdOf(doc, targets[7].Name));
            Assert.That(after.Select(p => p.Name), Is.SupersetOf(new[] { "DL_Text", "DL_Length", "DL_Double", "DL_SharedA", "DL_SharedB" }));
            Assert.That(after.Single(p => p.Name == "DL_Double").Formula.Replace(" ", ""), Is.EqualTo("DL_Length*2"));
            Assert.That(after.Single(p => p.Name == "DL_SharedA").Guid, Is.EqualTo(FamilyFixtures.SharedA));
            Assert.That(after.Single(p => p.Name == "DL_SharedB").IsInstance, Is.False);

            // Second run: everything exists already → skipped, nothing reloaded.
            var again = FamilyDocs.Transfer(_app, doc, IdOf(doc, targets[0].Name), ps, true);
            Assert.That(again.All(r => r.Action == "skip"), string.Join("\n", again.Select(r => $"{r.Action}: {r.Message}")));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Transfer_StoppedPartWay_LeavesTheRestUntouched()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        try
        {
            var families = FamilyDocs.ListFamilies(doc);
            var ps = FamilyDocs.ReadParameters(doc, families.Single(f => f.Name == FamilyFixtures.Source).Id)
                .Where(p => p.Name == "DL_Text").ToList();
            var targets = families.Where(f => f.Name.StartsWith("DL_Fam_")).ToList();
            foreach (var t in targets.Take(3)) FamilyDocs.Transfer(_app, doc, t.Id, ps, false); // "cancel" after 3

            Assert.That(FamilyDocs.ReadParameters(doc, IdOf(doc, targets[2].Name)).Any(p => p.Name == "DL_Text"), "processed family has it");
            Assert.That(FamilyDocs.ReadParameters(doc, IdOf(doc, targets[3].Name)).Any(p => p.Name == "DL_Text"), Is.False, "next family untouched");
        }
        finally { doc.Close(false); }
    }
}
