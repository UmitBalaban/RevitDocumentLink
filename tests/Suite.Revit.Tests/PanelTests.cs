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
/// electrical_v1.rvt: Revit's metric electrical template with one panelboard "DL-P1" (own family, power connector)
/// feeding three circuits of own fixture families, loads "DL Load 1..3". No panel schedule view.
/// </summary>
public static class ElectricalFixtures
{
    public const int Version = 1;
    public const string Panel = "DL-P1";
    public const int Circuits = 3;

    public static string Project(Application app)
    {
        var path = Path.Combine(Fixtures.Folder, $"electrical_v{Version}.rvt");
        if (File.Exists(path)) return path;
        var dir = Path.Combine(Fixtures.Folder, $"electrical_v{Version}");
        Directory.CreateDirectory(dir);
        var panelRfa = MakeFamily(app, dir, "Metric Electrical Equipment.rft", "DL_Panel", panel: true);
        var loadRfa = MakeFamily(app, dir, "Metric Electrical Fixture.rft", "DL_Load", panel: false);

        var template = Find(new[] { app.FamilyTemplatePath, $@"C:\ProgramData\Autodesk\RVT {app.VersionNumber}\Templates" }, "Electrical-Default_Metric.rte");
        var doc = app.NewProjectDocument(template);
        try
        {
            using (var t = new Transaction(doc, "Panel and circuits"))
            {
                t.Start();
                doc.LoadFamily(panelRfa, out Family pf);
                doc.LoadFamily(loadRfa, out Family lf);
                var level = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).First();
                FamilySymbol Sym(Family f) { var s = (FamilySymbol)doc.GetElement(f.GetFamilySymbolIds().First()); s.Activate(); return s; }
                var panel = doc.Create.NewFamilyInstance(XYZ.Zero, Sym(pf), level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                panel.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME).Set(Panel);
                var slots = panel.get_Parameter(BuiltInParameter.RBS_ELEC_MAX_POLE_BREAKERS);
                if (slots is { IsReadOnly: false }) slots.Set(42);
                var systems = new FilteredElementCollector(doc).OfClass(typeof(DistributionSysType)).Cast<DistributionSysType>()
                    .Where(d => d.VoltageLineToGround is not null)
                    .OrderBy(d => d.ElectricalPhase == ElectricalPhase.ThreePhase ? 0 : 1).ToList();
                if (systems.Count == 0) Assert.Inconclusive("The electrical template has no distribution system with a line-to-ground voltage.");
                var loads = new List<FamilyInstance>();
                for (var i = 1; i <= Circuits; i++)
                    loads.Add(doc.Create.NewFamilyInstance(new XYZ(3 * i, 0, 0), Sym(lf), level, Autodesk.Revit.DB.Structure.StructuralType.NonStructural));
                // The load voltage (family parameter DL_Voltage) follows the panel's distribution system; the first system that fits wins.
                var tried = new List<string>();
                var diag = "";
                DistributionSysType? used = null;
                foreach (var dst in systems)
                {
                    using var st = new SubTransaction(doc);
                    st.Start();
                    try
                    {
                        panel.get_Parameter(BuiltInParameter.RBS_FAMILY_CONTENT_DISTRIBUTION_SYSTEM).Set(dst.Id);
                        panel.LookupParameter("DL_Voltage")?.Set(dst.VoltageLineToLine?.ActualValue ?? dst.VoltageLineToGround.ActualValue);
                        foreach (var l in loads) l.LookupParameter("DL_Voltage")?.Set(dst.VoltageLineToGround.ActualValue);
                        doc.Regenerate();
                        for (var i = 0; i < loads.Count; i++)
                        {
                            var connector = loads[i].MEPModel.ConnectorManager.Connectors.Cast<Connector>().First();
                            var sys = ElectricalSystem.Create(connector, ElectricalSystemType.PowerCircuit);
                            var pc = panel.MEPModel.ConnectorManager.Connectors.Cast<Connector>().First();
                            string P(Element e, BuiltInParameter b) => e.get_Parameter(b)?.AsValueString() ?? "-";
                            diag = $"circuit V {P(sys, BuiltInParameter.RBS_ELEC_VOLTAGE)} poles {P(sys, BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES)} type {sys.SystemType} conn {connector.ElectricalSystemType}" +
                                   $" | panel DST {doc.GetElement(panel.get_Parameter(BuiltInParameter.RBS_FAMILY_CONTENT_DISTRIBUTION_SYSTEM).AsElementId())?.Name} conn {pc.ElectricalSystemType} panelV {P(panel, BuiltInParameter.RBS_ELEC_VOLTAGE)}" +
                                   $" | MEPModel {panel.MEPModel?.GetType().Name} loadMEP {loads[i].MEPModel?.GetType().Name}";
                            sys.SelectPanel(panel);
                            sys.get_Parameter(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME).Set($"DL Load {i + 1}");
                        }
                        st.Commit();
                        used = dst;
                        break;
                    }
                    catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
                    {
                        var part = ((FamilyInstance)panel).Symbol.Family.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.AsInteger();
                        var lv = loads[0].LookupParameter("DL_Voltage");
                        tried.Add($"{dst.Name} ({dst.ElectricalPhase}, LG {dst.VoltageLineToGround.ActualValue:0.##}): {ex.Message} | part {part} | DL_Voltage {(lv is null ? "missing" : lv.AsDouble().ToString("0.##"))}" +
                                  $" | slots {panel.get_Parameter(BuiltInParameter.RBS_ELEC_MAX_POLE_BREAKERS)?.AsInteger()} | {diag}");
                        st.RollBack();
                    }
                }
                if (used is null) Assert.Fail("No distribution system fits the test loads:\n" + string.Join("\n", tried));
                t.Commit();
            }
            doc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { doc.Close(false); }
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
                Set(BuiltInParameter.RBS_ELEC_VOLTAGE, UnitUtils.ConvertToInternalUnits(panel ? 400 : 230, UnitTypeId.Volts));
                if (!panel) Set(BuiltInParameter.RBS_ELEC_APPARENT_LOAD, UnitUtils.ConvertToInternalUnits(1000, UnitTypeId.VoltAmperes));
                var volt = fam.FamilyManager.AddParameter("DL_Voltage", GroupTypeId.ElectricalLoads, SpecTypeId.ElectricalPotential, true);
                fam.FamilyManager.AssociateElementParameterToFamilyParameter(c.get_Parameter(BuiltInParameter.RBS_ELEC_VOLTAGE), volt);
                if (panel) fam.OwnerFamily.get_Parameter(BuiltInParameter.FAMILY_CONTENT_PART_TYPE)?.Set((int)PartType.PanelBoard);
                t.Commit();
            }
            fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true });
        }
        finally { fam.Close(false); }
        return path;
    }
}

/// <summary>Panels tab: list panels, collect panel + circuits, edit a load name through the normal diff / apply, formatted panel schedule.</summary>
public class PanelTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Panels_ListCollectEditLoadName_AndFormattedSchedule()
    {
        var doc = _app.OpenDocumentFile(ElectricalFixtures.Project(_app));
        try
        {
            var panels = Timing.Measure(nameof(Panels_ListCollectEditLoadName_AndFormattedSchedule), "list",
                () => PanelSource.ListPanels(new FilteredElementCollector(doc)));
            var p = panels.Single(x => x.Name == ElectricalFixtures.Panel);
            Assert.That(p.Count, Is.EqualTo(ElectricalFixtures.Circuits), "circuits fed by the panel");
            Assert.That(p.Group, Is.Not.EqualTo(PanelSource.NoSystem));

            var elements = PanelSource.Collect(doc, new[] { p.Id });
            Assert.That(elements, Has.Count.EqualTo(1 + ElectricalFixtures.Circuits));
            Assert.That(elements.Skip(1).Cast<ElectricalSystem>().Select(s => s.LoadName), Is.EqualTo(new[] { "DL Load 1", "DL Load 2", "DL Load 3" }));
            var plan = ValueReader.PlanSheets(elements, false, doc);
            Assert.That(plan.Select(s => s.Ids.Count), Is.EquivalentTo(new[] { 1, ElectricalFixtures.Circuits }), "equipment sheet + circuits sheet");

            // Edit a load name through the normal workbook path.
            var loadName = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.RBS_ELEC_CIRCUIT_NAME));
            var number = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER));
            var req = new ExportRequest { Tab = SourceTab.Panels, CategoryIds = new() { p.Id }, Parameters = new() { number, loadName } };
            var columns = ValueReader.Columns(req, new Dictionary<string, ParamInfo>());
            var circuits = plan.Single(s => s.Ids.Count == ElectricalFixtures.Circuits);
            var sheet = new SheetData { Name = circuits.Name, Columns = columns };
            sheet.Rows.AddRange(ValueReader.ReadRows(doc, circuits.Ids, columns));
            int ci(ParamKey k) => columns.FindIndex(c => c.Key == k);
            Assert.That(sheet.Rows[0].Kinds[ci(loadName)], Is.EqualTo(CellKind.Editable));
            sheet.Rows[0].Values[ci(loadName)] = "DL Lighting";
            var changes = DiffEngine.Diff(doc, new[] { sheet }, CultureInfo.InvariantCulture);
            Assert.That(changes.Count(c => c.Status == ChangeStatus.WillApply), Is.EqualTo(1), string.Join("\n", changes.Select(c => c.Reason)));
            ChangeApplier.Apply(doc, changes, CultureInfo.InvariantCulture);
            Assert.That(PanelSource.Circuits((FamilyInstance)elements[0]).First().LoadName, Is.EqualTo("DL Lighting"));

            // Formatted: no schedule view yet -> a temporary one is read and rolled back.
            Assert.That(PanelSource.ScheduleOf(doc, p.Id), Is.Null);
            var table = Timing.Measure(nameof(Panels_ListCollectEditLoadName_AndFormattedSchedule), "formatted", () => PanelSource.ReadFormatted(doc, p.Id));
            Assert.That(PanelSource.ScheduleOf(doc, p.Id), Is.Null, "temporary schedule rolled back");
            Assert.That(table.Name, Is.EqualTo(ElectricalFixtures.Panel));
            var texts = table.Rows.SelectMany(r => r.Select(c => c.Text)).ToList();
            Assert.That(texts, Has.Some.Contains("DL Lighting"));
            Assert.That(texts, Has.Some.Contains("DL Load 3"));
            Assert.That(table.Rows.All(r => r.Length == table.Columns));
        }
        finally { doc.Close(false); }
    }
}
