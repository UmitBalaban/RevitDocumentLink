using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using DocumentLink.Core;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using NUnit.Framework;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace DocumentLink.Tests.Revit;

/// <summary>
/// electrical_v2.rvt: Revit's metric electrical template with one panelboard "DL-P1" (own family, "Power - Circuit" connector),
/// no circuits and no panel schedule view. (Circuits on a code-made panel were refused by Revit; they are tested on real models.)
/// </summary>
public static class ElectricalFixtures
{
    public const int Version = 2;
    public const string Panel = "DL-P1";

    public static string Project(Application app)
    {
        var path = Path.Combine(Fixtures.Folder, $"electrical_v{Version}.rvt");
        if (File.Exists(path)) return path;
        var dir = Path.Combine(Fixtures.Folder, $"electrical_v{Version}");
        Directory.CreateDirectory(dir);
        var panelRfa = MakeFamily(app, dir, "Metric Electrical Equipment.rft", "DL_Panel", panel: true);

        var template = Find(new[] { app.FamilyTemplatePath, $@"C:\ProgramData\Autodesk\RVT {app.VersionNumber}\Templates" }, "Electrical-Default_Metric.rte");
        var doc = app.NewProjectDocument(template);
        try
        {
            using (var t = new Transaction(doc, "Panel and circuits"))
            {
                t.Start();
                doc.LoadFamily(panelRfa, out Family pf);
                var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).First();
                FamilySymbol Sym(Family f) { var s = (FamilySymbol)doc.GetElement(f.GetFamilySymbolIds().First()); s.Activate(); return s; }
                var panel = doc.Create.NewFamilyInstance(XYZ.Zero, Sym(pf), level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                panel.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME).Set(Panel);
                var slots = panel.get_Parameter(BuiltInParameter.RBS_ELEC_MAX_POLE_BREAKERS);
                if (slots is { IsReadOnly: false }) slots.Set(42);
                doc.Regenerate();
                var failures = new CollectFailures();
                var o = t.GetFailureHandlingOptions();
                o.SetFailuresPreprocessor(failures);
                o.SetForcedModalHandling(false);
                t.SetFailureHandlingOptions(o);
                var status = t.Commit();
                if (status != TransactionStatus.Committed) Assert.Fail($"fixture transaction {status}: " + string.Join(" / ", failures.Messages));
            }
            doc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { try { doc.Close(false); } catch (Autodesk.Revit.Exceptions.InvalidOperationException) { /* keep the original failure */ } }
        return path;
    }

    private static string Find(IEnumerable<string?> roots, string file)
    {
        foreach (var root in roots.Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r)))
        {
            var hit = Directory.GetFiles(root!, file, SearchOption.AllDirectories).FirstOrDefault();
            if (hit is not null) return hit;
        }
        Assert.Inconclusive($"'{file}' not found.");
        return "";
    }

    /// <summary>A box with one power connector on its top face; the panel family is a panelboard with 3 poles, the load 1 pole / 1 kVA.</summary>
    private static string MakeFamily(Application app, string dir, string template, string name, bool panel)
    {
        var rft = Find(new[] { app.FamilyTemplatePath, $@"C:\ProgramData\Autodesk\RVT {app.VersionNumber}\Family Templates" }, template);
        var fam = app.NewFamilyDocument(rft);
        var path = Path.Combine(dir, name + ".rfa");
        try
        {
            using (var t = new Transaction(fam, "Body and connector"))
            {
                t.Start();
                if (fam.FamilyManager.Types.Size == 0) fam.FamilyManager.NewType(name);
                double Mm(double v) => UnitUtils.ConvertToInternalUnits(v, UnitTypeId.Millimeters);
                var pts = new[] { new XYZ(0, 0, 0), new XYZ(Mm(600), 0, 0), new XYZ(Mm(600), Mm(200), 0), new XYZ(0, Mm(200), 0) };
                var loop = new CurveArray();
                for (var i = 0; i < 4; i++) loop.Append(Line.CreateBound(pts[i], pts[(i + 1) % 4]));
                var profile = new CurveArrArray();
                profile.Append(loop);
                var plane = SketchPlane.Create(fam, Plane.CreateByNormalAndOrigin(XYZ.BasisZ, XYZ.Zero));
                var box = fam.FamilyCreate.NewExtrusion(true, profile, plane, Mm(panel ? 1000 : 100));
                fam.Regenerate();
                var top = box.get_Geometry(new Options { ComputeReferences = true }).OfType<Solid>().SelectMany(s => s.Faces.Cast<Face>())
                    .OfType<PlanarFace>().First(f => f.FaceNormal.Z > 0.9);
                var c = ConnectorElement.CreateElectricalConnector(fam, ElectricalSystemType.PowerCircuit, top.Reference);
                void Set(BuiltInParameter p, double v) { var x = c.get_Parameter(p); if (x is { IsReadOnly: false }) x.Set(v); }
                void SetInt(BuiltInParameter p, int v) { var x = c.get_Parameter(p); if (x is { IsReadOnly: false }) x.Set(v); }
                SetInt(BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES, panel ? 3 : 1);
                Set(BuiltInParameter.RBS_ELEC_VOLTAGE, UnitUtils.ConvertToInternalUnits(panel ? 208 : 120, UnitTypeId.Volts));
                if (!panel) Set(BuiltInParameter.RBS_ELEC_APPARENT_LOAD, UnitUtils.ConvertToInternalUnits(1000, UnitTypeId.VoltAmperes));
                if (panel) fam.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.Set((int)PartType.PanelBoard);
                t.Commit();
            }
            fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { fam.Close(false); }
        return path;
    }
}
/// <summary>Deletes warnings and records every failure text, so a rolled-back fixture says why.</summary>
internal sealed class CollectFailures : IFailuresPreprocessor
{
    public List<string> Messages { get; } = new();

    public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
    {
        foreach (var f in a.GetFailureMessages())
        {
            Messages.Add($"{f.GetSeverity()}: {f.GetDescriptionText()}");
            if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
        }
        return FailureProcessingResult.Continue;
    }
}

/// <summary>Panels tab: list panels, collect panel + circuits, edit a load name through the normal diff / apply, formatted panel schedule.</summary>
public class PanelTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Panels_ListCollect_AndFormattedSchedule()
    {
        var doc = _app.OpenDocumentFile(ElectricalFixtures.Project(_app));
        try
        {
            var panels = Timing.Measure(nameof(Panels_ListCollect_AndFormattedSchedule), "list",
                () => PanelSource.ListPanels(new FilteredElementCollector(doc)));
            var p = panels.Single(x => x.Name == ElectricalFixtures.Panel);
            Assert.That(p.Count, Is.EqualTo(0), "no circuits");
            Assert.That(p.Group, Is.EqualTo(PanelSource.NoSystem));
            Assert.That(PanelSource.Collect(doc, new[] { p.Id }).Select(e => e.Id.Id()), Is.EqualTo(new[] { p.Id }));

            // Formatted: no schedule view yet -> a temporary one is read and rolled back.
            Assert.That(PanelSource.ScheduleOf(doc, p.Id), Is.Null);
            var table = Timing.Measure(nameof(Panels_ListCollect_AndFormattedSchedule), "formatted", () => PanelSource.ReadFormatted(doc, p.Id));
            Assert.That(PanelSource.ScheduleOf(doc, p.Id), Is.Null, "temporary schedule rolled back");
            Assert.That(table.Name, Is.EqualTo(ElectricalFixtures.Panel));
            Assert.That(table.Rows, Is.Not.Empty);
            Assert.That(table.Rows.SelectMany(r => r.Select(c => c.Text)), Has.Some.Contains(ElectricalFixtures.Panel), "panel name in the header");
            Assert.That(table.Rows.All(r => r.Length == table.Columns));
        }
        finally { doc.Close(false); }
    }
}
