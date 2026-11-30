using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Family document tabs (P5): family parameters in one Apply, nested associate / create &amp; associate.</summary>
public class FamilyDocTests
{
    private Application _app = null!;
    private string _shared = "";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        var dir = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        _shared = Path.Combine(dir, "fam_shared.txt");
    }

    private static FamilyParamDef Def(FamilyParamDef d) => new()
    {
        Name = d.Name, IsShared = d.IsShared, Guid = d.Guid, DataType = d.DataType, Group = d.Group, IsInstance = d.IsInstance, Formula = d.Formula,
    };

    [Test]
    public void FamilyParams_Apply_AddRenameKindFormulaConvertDelete()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.HostFamily(_app));
        try
        {
            var before = FamilyParams.Read(doc).Select(r => r.Def).ToList();
            var text = before.Single(p => p.Name == "DL_HostText");
            var len = before.Single(p => p.Name == "DL_HostLen");

            var renamed = Def(text); renamed.Name = "DL_HostLabel"; renamed.IsInstance = false;      // rename + make type
            var formula = Def(len); formula.Formula = "DL_Width * 2";                                    // formula on a param added below
            var changes = new List<FamilyParamChange>
            {
                new() { OriginalName = "DL_HostText", Def = renamed },
                new() { OriginalName = "DL_HostLen", Def = formula },
                new() { Def = new FamilyParamDef { Name = "DL_Width", DataType = SpecTypeId.Length.TypeId, Group = GroupTypeId.Geometry.TypeId } },
                new() { Def = new FamilyParamDef { Name = "DL_SharedNew", IsShared = true, DataType = SpecTypeId.String.Text.TypeId, Group = GroupTypeId.Data.TypeId, IsInstance = true } },
                new() { Def = new FamilyParamDef { Name = "DL_ToDelete", DataType = SpecTypeId.String.Text.TypeId } },
            };
            var r1 = Timing.Measure(nameof(FamilyParams_Apply_AddRenameKindFormulaConvertDelete), "apply", () => FamilyParams.Apply(_app, doc, changes, _shared));
            Assert.That(r1.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", r1.Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var mid = FamilyParams.Read(doc).Select(r => r.Def).ToList();
            Assert.That(mid.Single(p => p.Name == "DL_HostLabel").IsInstance, Is.False);
            Assert.That(mid.Single(p => p.Name == "DL_HostLen").Formula.Replace(" ", ""), Is.EqualTo("DL_Width*2"));
            Assert.That(mid.Single(p => p.Name == "DL_SharedNew").IsShared);

            // Convert both ways, delete one.
            var toShared = Def(mid.Single(p => p.Name == "DL_Width"));
            var toFamily = Def(mid.Single(p => p.Name == "DL_SharedNew"));
            var r2 = FamilyParams.Apply(_app, doc, new List<FamilyParamChange>
            {
                new() { OriginalName = "DL_Width", Def = toShared, ConvertToShared = true },
                new() { OriginalName = "DL_SharedNew", Def = toFamily, ConvertToFamily = true },
                new() { OriginalName = "DL_ToDelete", Def = Def(mid.Single(p => p.Name == "DL_ToDelete")), Delete = true },
            }, _shared);
            Assert.That(r2.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", r2.Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var after = FamilyParams.Read(doc).Select(r => r.Def).ToList();
            Assert.That(after.Single(p => p.Name == "DL_Width").IsShared, "family -> shared");
            Assert.That(after.Single(p => p.Name == "DL_SharedNew").IsShared, Is.False, "shared -> family, same name");
            Assert.That(after.Any(p => p.Name == "DL_ToDelete"), Is.False);
            Assert.That(after.Single(p => p.Name == "DL_HostLen").Formula.Replace(" ", ""), Is.EqualTo("DL_Width*2"), "formula survives conversion");
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Nested_CreateAndAssociate_ThenRemove()
    {
        var doc = _app.OpenDocumentFile(FamilyFixtures.HostFamily(_app));
        try
        {
            var nested = FamilyParams.ListNested(doc);
            Assert.That(nested.Count, Is.EqualTo(1));
            Assert.That(nested[0].Count, Is.EqualTo(2), "two instances of the nested type");

            var ps = FamilyParams.ReadNested(doc, nested[0].Id);
            Assert.That(ps.Any(p => p.Name == "DL_NestText" && !p.IsTypeParameter));
            Assert.That(ps.Any(p => p.Name == "DL_NestLen" && p.IsTypeParameter));

            var report = FamilyParams.Associate(doc, nested[0].Id, new[]
            {
                ("DL_NestText", false, "DL_NestText_Host", true, true),
                ("DL_NestLen", true, "DL_NestLen_Host", true, false),
            });
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", report.Select(r => $"{r.Item}: {r.Message}")));

            var after = FamilyParams.ReadNested(doc, nested[0].Id);
            Assert.That(after.Single(p => p.Name == "DL_NestText").AssociatedWith, Is.EqualTo("DL_NestText_Host"));
            Assert.That(after.Single(p => p.Name == "DL_NestLen").AssociatedWith, Is.EqualTo("DL_NestLen_Host"));
            Assert.That(FamilyParams.Read(doc).Single(r => r.Def.Name == "DL_NestLen_Host").Def.IsInstance, Is.False);

            FamilyParams.Associate(doc, nested[0].Id, new[] { ("DL_NestText", false, "", false, true) });
            Assert.That(FamilyParams.ReadNested(doc, nested[0].Id).Single(p => p.Name == "DL_NestText").AssociatedWith, Is.Empty);
        }
        finally { doc.Close(false); }
    }
}
