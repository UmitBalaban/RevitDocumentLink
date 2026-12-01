using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Electrical;
using Autodesk.Revit.UI;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>
/// Panels tab: electrical equipment (panels, switchboards …) and the circuits they feed. Rows of the source list are panels;
/// the export holds the panels (Electrical Equipment sheet) and their circuits (Electrical Circuits sheet). API context.
/// </summary>
public static class PanelSource
{
    public const string NoSystem = "No distribution system";

    /// <summary>Default columns when nothing is selected yet: panel name, then the usual panel schedule fields of a circuit.</summary>
    public static readonly BuiltInParameter[] DefaultFields =
    {
        BuiltInParameter.RBS_ELEC_PANEL_NAME,
        BuiltInParameter.RBS_ELEC_CIRCUIT_PANEL_PARAM,
        BuiltInParameter.RBS_ELEC_CIRCUIT_NUMBER,
        BuiltInParameter.RBS_ELEC_CIRCUIT_NAME,
        BuiltInParameter.RBS_ELEC_CIRCUIT_RATING_PARAM,
        BuiltInParameter.RBS_ELEC_NUMBER_OF_POLES,
        BuiltInParameter.RBS_ELEC_APPARENT_LOAD,
    };

    public static List<CategoryItem> ListPanels(UIApplication app, ElementScope scope)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        FilteredElementCollector c = scope switch
        {
            ElementScope.ActiveView => new FilteredElementCollector(doc, doc.ActiveView.Id),
            ElementScope.Selection when uidoc.Selection.GetElementIds().Count > 0 => new FilteredElementCollector(doc, uidoc.Selection.GetElementIds()),
            ElementScope.Selection => null!,
            _ => new FilteredElementCollector(doc),
        };
        return c is null ? new List<CategoryItem>() : ListPanels(c);
    }

    /// <summary>Testable core: every electrical equipment instance of the collector, grouped by distribution system.</summary>
    public static List<CategoryItem> ListPanels(FilteredElementCollector c) =>
        c.OfCategory(BuiltInCategory.OST_ElectricalEquipment).WhereElementIsNotElementType().OfType<FamilyInstance>()
            .Where(f => f.MEPModel is ElectricalEquipment)
            .Select(f => new CategoryItem(f.Id.Id(), Name(f), nameof(BuiltInCategory.OST_ElectricalEquipment), CategoryType.Model,
                Circuits(f).Count, SystemName(f)))
            .OrderBy(i => i.Group, StringComparer.CurrentCultureIgnoreCase).ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>"Panel Name", or Family : Type when it is empty.</summary>
    public static string Name(FamilyInstance f)
    {
        var n = f.get_Parameter(BuiltInParameter.RBS_ELEC_PANEL_NAME)?.AsString();
        return string.IsNullOrWhiteSpace(n) ? $"{f.Symbol.FamilyName} : {f.Symbol.Name}" : n!;
    }

    private static string SystemName(FamilyInstance f)
    {
        var p = f.get_Parameter(BuiltInParameter.RBS_FAMILY_CONTENT_DISTRIBUTION_SYSTEM);
        var id = p?.AsElementId();
        return id is null || id == ElementId.InvalidElementId ? NoSystem : f.Document.GetElement(id)?.Name ?? NoSystem;
    }

    /// <summary>Circuits fed by the panel (not the one feeding it), in slot order.</summary>
    public static List<ElectricalSystem> Circuits(FamilyInstance panel)
    {
        var set = panel.MEPModel?.GetAssignedElectricalSystems();
        if (set is null) return new List<ElectricalSystem>();
        return set.OrderBy(s => s.StartSlot).ThenBy(s => s.CircuitNumber, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Panels and their circuits, panels first (export order: Electrical Equipment sheet, then Electrical Circuits).</summary>
    public static List<Element> Collect(Document doc, IEnumerable<long> panelIds)
    {
        var panels = panelIds.Select(id => doc.GetElement(id.ToElementId())).OfType<FamilyInstance>().ToList();
        var result = new List<Element>(panels);
        foreach (var p in panels) result.AddRange(Circuits(p));
        return result;
    }

    /// <summary>The panel schedule view of the panel, or null.</summary>
    public static PanelScheduleView? ScheduleOf(Document doc, long panelId) =>
        new FilteredElementCollector(doc).OfClass(typeof(PanelScheduleView)).Cast<PanelScheduleView>()
            .FirstOrDefault(v => !v.IsTemplate && v.GetPanel().Id() == panelId);

    /// <summary>
    /// The panel schedule as Revit draws it. A panel without a schedule view gets a temporary one (default template),
    /// read and rolled back, so nothing is added to the model.
    /// </summary>
    public static FormattedTable ReadFormatted(Document doc, long panelId)
    {
        var name = doc.GetElement(panelId.ToElementId()) is FamilyInstance f ? Name(f) : panelId.ToString();
        if (ScheduleOf(doc, panelId) is { } view) return ScheduleTables.Read(view, name);
        using var t = new Transaction(doc, "DocumentLink: temporary panel schedule");
        t.Start();
        try
        {
            var temp = PanelScheduleView.CreateInstanceView(doc, panelId.ToElementId());
            doc.Regenerate();
            return ScheduleTables.Read(temp, name);
        }
        finally { t.RollBack(); }
    }
}
