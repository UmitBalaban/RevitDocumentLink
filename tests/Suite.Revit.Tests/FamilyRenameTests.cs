using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Families F1 (Rename): 300 types renamed with find/replace + prefix, a type swap A↔B and a family rename in one Apply.</summary>
public class FamilyRenameTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Families_Rename_300Types_SwapAndFamily_InOneApply()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        try
        {
            using (var t = new Transaction(doc, "types"))
            {
                t.Start();
                var symbol = new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().First(s => s.FamilyName == "DL_Fam_01");
                for (var i = 1; i <= 300; i++) symbol.Duplicate($"DL WT {i:000}");
                symbol.Duplicate("DL Swap A");
                symbol.Duplicate("DL Swap B");
                t.Commit();
            }

            var types = FamilyService.ReadTypes(new UIDocument(doc), ElementScope.WholeModel);
            Assert.That(types.Count(t => t.TypeName.StartsWith("DL WT")), Is.EqualTo(300));
            Assert.That(types.Where(t => t.FamilyName == "DL_Fam_01").All(t => t.Kind == TypeKind.Loadable && t.CanRenameFamily), Is.True);
            Assert.That(types.Any(t => t.Kind == TypeKind.System), Is.True, "system family types (walls, floors …) are listed");

            var rule = new RenameRule { Find = "DL WT", Replace = "Type", Prefix = "P-" };
            var renames = types.Where(t => t.TypeName.StartsWith("DL WT")).Select(t => new FamilyRename { TypeId = t.TypeId, NewTypeName = rule.Apply(t.TypeName) }).ToList();
            long A(string n) => types.Single(t => t.TypeName == n).TypeId;
            renames.Add(new FamilyRename { TypeId = A("DL Swap A"), NewTypeName = "DL Swap B" });
            renames.Add(new FamilyRename { TypeId = A("DL Swap B"), NewTypeName = "DL Swap A" });
            var fam02 = types.First(t => t.FamilyName == "DL_Fam_02");
            renames.Add(new FamilyRename { TypeId = fam02.TypeId, FamilyId = fam02.FamilyId, NewFamilyName = "DL Renamed Family" });

            var report = Timing.Measure(nameof(Families_Rename_300Types_SwapAndFamily_InOneApply), "rename", () => FamilyService.Rename(doc, renames));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Where(r => r.Result == ReportResult.Error).Select(r => $"{r.Item}: {r.Message}")));

            var after = FamilyService.ReadTypes(new UIDocument(doc), ElementScope.WholeModel);
            Assert.That(after.Count(t => t.TypeName.StartsWith("P-Type ")), Is.EqualTo(300));
            Assert.That(after.Single(t => t.TypeId == A("DL Swap A")).TypeName, Is.EqualTo("DL Swap B"), "swap");
            Assert.That(after.Single(t => t.TypeId == A("DL Swap B")).TypeName, Is.EqualTo("DL Swap A"), "swap");
            Assert.That(after.Any(t => t.FamilyName == "DL Renamed Family"), Is.True);
            Assert.That(after.Any(t => t.FamilyName == "DL_Fam_02"), Is.False);
        }
        finally { doc.Close(false); }
    }
}
