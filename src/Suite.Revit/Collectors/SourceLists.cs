using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Source lists of the Elements tab (types) and the Schedules tab (schedules). One collector pass each.</summary>
public static partial class ElementSource
{
    /// <summary>
    /// Elements tab: every element type that has instances in scope, as "Family: Type", grouped by category.
    /// Id = type id, Count = instances in scope.
    /// </summary>
    public static List<CategoryItem> ListTypes(UIApplication app, ElementScope scope, double? boxOffsetMm = null)
    {
        var uidoc = app.ActiveUIDocument;
        return ListTypes(uidoc.Document, Scoped(uidoc, scope, boxOffsetMm));
    }

    /// <summary>Testable core of <see cref="ListTypes(UIApplication, ElementScope)"/>: types of the given non-type elements.</summary>
    public static List<CategoryItem> ListTypes(Document doc, IEnumerable<Element> scoped)
    {
        var topLevel = new HashSet<long>();
        foreach (Category c in doc.Settings.Categories) topLevel.Add(c.Id.Id());

        var counts = new Dictionary<long, (Category Cat, int Count)>();
        foreach (var e in scoped)
        {
            var c = e.Category;
            if (c is null) continue;
            var typeId = e.GetTypeId();
            if (typeId == ElementId.InvalidElementId) continue;
            if (!OnTab(c, CategoryType.Model, topLevel) && !OnTab(c, CategoryType.Annotation, topLevel)) continue;
            var id = typeId.Id();
            counts[id] = counts.TryGetValue(id, out var f) ? (f.Cat, f.Count + 1) : (c, 1);
        }

        var items = new List<CategoryItem>(counts.Count);
        foreach (var kv in counts)
        {
            var type = doc.GetElement(kv.Key.ToElementId());
            if (type is null) continue;
            var family = (type as ElementType)?.FamilyName;
            var name = string.IsNullOrEmpty(family) ? type.Name : $"{family}: {type.Name}";
            var cat = kv.Value.Cat;
            items.Add(new CategoryItem(kv.Key, name, cat.BuiltInCategory.ToString(), cat.CategoryType, kv.Value.Count, cat.Name));
        }
        return items.OrderBy(i => i.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Schedules tab: whole model = all schedules; active view = schedules placed on the active sheet (or the active schedule).
    /// Templates, revision schedules on title blocks and internal keynote schedules are left out.
    /// Count stays 0 (counting rows would cost one collector per schedule); the elements are counted when checked.
    /// </summary>
    public static List<CategoryItem> ListSchedules(UIApplication app, ElementScope scope)
    {
        var doc = app.ActiveUIDocument.Document;
        return ListSchedules(doc, scope == ElementScope.WholeModel ? null : doc.ActiveView);
    }

    /// <summary>Testable core: all schedules when <paramref name="active"/> is null, else the ones on that sheet / that schedule.</summary>
    public static List<CategoryItem> ListSchedules(Document doc, View? active)
    {
        IEnumerable<ViewSchedule> schedules;
        if (active is null)
        {
            schedules = new FilteredElementCollector(doc).OfClass(typeof(ViewSchedule)).Cast<ViewSchedule>();
        }
        else if (active is ViewSchedule vs)
        {
            schedules = new[] { vs };
        }
        else if (active is ViewSheet sheet)
        {
            schedules = new FilteredElementCollector(doc, sheet.Id).OfClass(typeof(ScheduleSheetInstance))
                .Cast<ScheduleSheetInstance>()
                .Where(i => !i.IsTitleblockRevisionSchedule)
                .Select(i => doc.GetElement(i.ScheduleId) as ViewSchedule)
                .Where(s => s is not null)!;
        }
        else
        {
            schedules = Enumerable.Empty<ViewSchedule>();
        }

        var items = new List<CategoryItem>();
        foreach (var s in schedules.Distinct(new IdComparerOf<ViewSchedule>()))
        {
            if (s.IsTemplate || s.IsTitleblockRevisionSchedule || s.IsInternalKeynoteSchedule) continue;
            var catId = s.Definition.CategoryId;
            var cat = catId == ElementId.InvalidElementId ? null : Category.GetCategory(doc, catId);
            var group = s.Definition.IsKeySchedule ? "Key schedules" : cat?.Name ?? "Multi-Category";
            items.Add(new CategoryItem(s.Id.Id(), s.Name, cat?.BuiltInCategory.ToString() ?? "", CategoryType.Model, 0, group));
        }
        return items.OrderBy(i => i.Group, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(i => i.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Element ids shown in each schedule (its own rows, honouring its filters).</summary>
    public static List<long> ScheduleElementIds(Document doc, long scheduleId) =>
        new FilteredElementCollector(doc, scheduleId.ToElementId()).WhereElementIsNotElementType().ToElementIds()
            .Select(i => i.Id()).ToList();

    /// <summary>
    /// The workbook's sheets: one per schedule on the Schedules tab (named after the schedule),
    /// otherwise one per category (or one "Data" sheet). On the Spatial tab a checked Rooms / Spaces category
    /// without elements still gets an empty sheet: the template for creating new rooms / spaces in Excel.
    /// </summary>
    public static List<(string Name, List<long> Ids)> PlanSheets(UIApplication app, ExportRequest req)
    {
        var doc = app.ActiveUIDocument.Document;
        if (req.Tab == SourceTab.Spatial && !req.SingleSheet)
        {
            var plan = ValueReader.PlanSheets(Collect(app, req), false, doc);
            foreach (var bic in new[] { BuiltInCategory.OST_Rooms, BuiltInCategory.OST_MEPSpaces })
            {
                var cat = Category.GetCategory(doc, bic);
                if (cat is not null && req.CategoryIds.Contains(cat.Id.Id()) && plan.All(p => p.Name != cat.Name))
                    plan.Add((cat.Name, new List<long>()));
            }
            return plan;
        }
        if (req.Tab != SourceTab.Schedules || req.SingleSheet)
            return ValueReader.PlanSheets(Collect(app, req), req.SingleSheet, doc);
        return req.ScheduleIds
            .Select(id => (doc.GetElement(id.ToElementId())?.Name ?? id.ToString(),
                req.ByType ? TypesOf(ScheduleElementIds(doc, id).Select(i => doc.GetElement(i.ToElementId())).Where(e => e is not null)).Select(t => t.Id.Id()).ToList()
                           : ScheduleElementIds(doc, id)))
            .Where(p => p.Item2.Count > 0)
            .ToList();
    }

    /// <summary>
    /// Parameter fields of the schedules in column order (hidden, calculated, count and percentage fields left out).
    /// Returns built-in parameter names or parameter names, to be matched against the scanned parameters.
    /// </summary>
    public static List<(string BuiltIn, string Name)> ScheduleFields(Document doc, IEnumerable<long> scheduleIds)
    {
        var result = new List<(string, string)>();
        var seen = new HashSet<string>();
        foreach (var id in scheduleIds)
        {
            if (doc.GetElement(id.ToElementId()) is not ViewSchedule s) continue;
            var def = s.Definition;
            for (var i = 0; i < def.GetFieldCount(); i++)
            {
                var f = def.GetField(i);
                if (f.IsHidden || f.IsCalculatedField || f.FieldType is ScheduleFieldType.Count or ScheduleFieldType.Percentage) continue;
                var pid = f.ParameterId;
                if (pid == ElementId.InvalidElementId) continue;
                var raw = pid.Id();
                string builtIn = "", name;
                if (raw < 0)
                {
                    builtIn = ((BuiltInParameter)(int)raw).ToString();
                    name = f.GetName();
                }
                else
                {
                    name = doc.GetElement(pid)?.Name ?? f.GetName();
                }
                if (seen.Add(builtIn + "|" + name)) result.Add((builtIn, name));
            }
        }
        return result;
    }

    private sealed class IdComparerOf<T> : IEqualityComparer<T> where T : Element
    {
        public bool Equals(T? x, T? y) => x?.Id == y?.Id;
        public int GetHashCode(T obj) => obj.Id.GetHashCode();
    }
}
