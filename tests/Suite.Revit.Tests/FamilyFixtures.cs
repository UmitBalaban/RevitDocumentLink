using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>
/// families_v1.rvt: a project with 21 Generic Model families made from Revit's own template:
/// DL_Source (5 parameters: 3 family incl. one with a formula, 2 shared) and DL_Fam_01 … DL_Fam_20 (empty).
/// </summary>
public static class FamilyFixtures
{
    public const int Version = 1;
    public const int Targets = 20;
    public const string Source = "DL_Source";
    public static readonly string SharedA = "a1b2c3d4-0000-4000-8000-000000000001";
    public static readonly string SharedB = "a1b2c3d4-0000-4000-8000-000000000002";

    public static string Project(Application app)
    {
        var path = Path.Combine(Fixtures.Folder, $"families_v{Version}.rvt");
        if (File.Exists(path)) return path;

        var template = FindTemplate(app);
        var famDir = Path.Combine(Fixtures.Folder, $"families_v{Version}");
        Directory.CreateDirectory(famDir);
        var files = new List<string> { MakeFamily(app, template, famDir, Source, withParameters: true) };
        for (var i = 1; i <= Targets; i++) files.Add(MakeFamily(app, template, famDir, $"DL_Fam_{i:00}", withParameters: false));

        var doc = app.NewProjectDocument(UnitSystem.Metric);
        try
        {
            using (var t = new Transaction(doc, "Load families"))
            {
                t.Start();
                foreach (var f in files) doc.LoadFamily(f);
                t.Commit();
            }
            doc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { doc.Close(false); }
        return path;
    }

    private static string FindTemplate(Application app)
    {
        var roots = new[] { app.FamilyTemplatePath, @"C:\ProgramData\Autodesk\RVT " + app.VersionNumber + @"\Family Templates" }
            .Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r));
        foreach (var root in roots)
        {
            var hit = Directory.GetFiles(root, "*Generic Model.rft", SearchOption.AllDirectories)
                .OrderBy(f => f.Contains("Metric") ? 0 : 1).FirstOrDefault();
            if (hit is not null) return hit;
        }
        Assert.Inconclusive("No 'Generic Model.rft' family template found.");
        return "";
    }

    private static string MakeFamily(Application app, string template, string dir, string name, bool withParameters)
    {
        var fam = app.NewFamilyDocument(template);
        var path = Path.Combine(dir, name + ".rfa");
        try
        {
            using (var t = new Transaction(fam, "Parameters"))
            {
                t.Start();
                var fm = fam.FamilyManager;
                using var defs = new SharedDefinitions(app);
                if (fm.Types.Size == 0) fm.NewType(name);
                if (withParameters)
                {
                    var data = GroupTypeId.Data;
                    fm.AddParameter("DL_Text", data, SpecTypeId.String.Text, true);
                    var len = fm.AddParameter("DL_Len", GroupTypeId.Geometry, SpecTypeId.Length, false);
                    var dbl = fm.AddParameter("DL_Double", GroupTypeId.Geometry, SpecTypeId.Length, false);
                    fm.Set(len, UnitUtils.ConvertToInternalUnits(500, UnitTypeId.Millimeters));
                    fm.SetFormula(dbl, "DL_Len * 2");
                    fm.AddParameter(defs.Get(new FamilyParamDef { Name = "DL_SharedA", Guid = SharedA, DataType = SpecTypeId.String.Text.TypeId }), data, true);
                    fm.AddParameter(defs.Get(new FamilyParamDef { Name = "DL_SharedB", Guid = SharedB, DataType = SpecTypeId.Int.Integer.TypeId }), data, false);
                }
                t.Commit();
            }
            fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { fam.Close(false); }
        return path;
    }
}
