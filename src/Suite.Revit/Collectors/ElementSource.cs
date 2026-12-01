using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>One row of the source list: a category (Model/Annotation), a type (Elements, Group = category) or a schedule (Schedules).</summary>
public sealed record CategoryItem(long Id, string Name, string BuiltInName, CategoryType Type, int Count, string Group = "");

/// <summary>Collects elements for each source tab. Must run in API context.</summary>
public static partial class ElementSource
{
    // Groups are CategoryType.Internal and not top-level in Settings.Categories, but users expect them on the Model tab.
    private static readonly HashSet<BuiltInCategory> ModelTabExtras = new()
    {
        BuiltInCategory.OST_IOSModelGroups,
        BuiltInCategory.OST_IOSDetailGroups,
    };

    /// <summary>
    /// Categories with elements in scope. Model tab = Model + AnalyticalModel categories plus groups;
    /// imported CAD categories (no BuiltInCategory, e.g. "Details.dwg") are left out.
    /// </summary>
    public static List<CategoryItem> ListCategories(UIApplication app, CategoryType type, ElementScope scope, bool includeLinks = false)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var topLevel = new HashSet<long>();
        foreach (Category c in doc.Settings.Categories) topLevel.Add(c.Id.Id());

        var found = new Dictionary<long, (Category Cat, int Count)>();
        var elements = includeLinks ? Scoped(uidoc, scope).Concat(AllLinkedElements(doc, scope)) : Scoped(uidoc, scope);
        foreach (var e in elements)
        {
            var c = e.Category;
            if (c is null || !OnTab(c, type, topLevel)) continue;
            var id = c.Id.Id();
            found[id] = found.TryGetValue(id, out var f) ? (f.Cat, f.Count + 1) : (c, 1);
        }

        return found.Values
            .Select(f => new CategoryItem(f.Cat.Id.Id(), f.Cat.Name, f.Cat.BuiltInCategory.ToString(), type, f.Count))
            .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static bool OnTab(Category c, CategoryType type, HashSet<long> topLevel)
    {
        var bic = c.BuiltInCategory;
        if (bic == BuiltInCategory.INVALID) return false;
        if (type == CategoryType.Model && ModelTabExtras.Contains(bic)) return true;
        if (!topLevel.Contains(c.Id.Id())) return false;
        return type == CategoryType.Model
            ? c.CategoryType is CategoryType.Model or CategoryType.AnalyticalModel
            : c.CategoryType == type;
    }

    public static List<Element> Collect(UIApplication app, ExportRequest req)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var typeSet = new HashSet<long>(req.TypeIds);
        IEnumerable<Element> elements = req.Tab switch
        {
            SourceTab.Elements when req.ElementIds.Count > 0 => req.ElementIds.Select(id => doc.GetElement(id.ToElementId())).Where(e => e is not null)!,
            SourceTab.Elements => Scoped(uidoc, req.Scope).Where(e => typeSet.Contains(e.GetTypeId().Id())),
            SourceTab.Schedules => req.ScheduleIds.SelectMany(id =>
                new FilteredElementCollector(doc, id.ToElementId()).WhereElementIsNotElementType().ToElements()),
            _ => Scoped(uidoc, req.Scope)
                    .Where(e => e.Category is not null && req.CategoryIds.Contains(e.Category.Id.Id())),
        };
        if (req.IncludeLinks && req.Tab is SourceTab.Model or SourceTab.Annotation or SourceTab.Spatial)
            elements = elements.Concat(LinkedElements(doc, req.Scope, req.CategoryIds));

        var list = elements.Distinct(new IdComparer()).ToList();
        if (req.ByType) return TypesOf(list);
        return req.SortByType
            ? list.OrderBy(e => e.Category?.Name).ThenBy(e => e.GetTypeId().Id()).ThenBy(e => e.Id.Id()).ToList()
            : list.OrderBy(e => e.Category?.Name).ThenBy(e => FamilyName(e)).ThenBy(e => e.Id.Id()).ToList();
    }

    /// <summary>Export by type (DiRoots "Export by Type ID"): one row per type of the elements; the type itself is the row.</summary>
    public static List<Element> TypesOf(IEnumerable<Element> elements) =>
        elements.Select(ParamResolver.GetType).OfType<ElementType>().Cast<Element>().Distinct(new IdComparer())
            .OrderBy(t => t.Category?.Name).ThenBy(t => FamilyName(t)).ThenBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>Replaces Revit's selection with the elements and zooms to them. Returns the count.</summary>
    public static int SelectInRevit(UIApplication app, IEnumerable<Element> elements)
    {
        var uidoc = app.ActiveUIDocument;
        var ids = HostOnly(elements).Select(e => e.Id).ToList();
        uidoc.Selection.SetElementIds(ids);
        if (ids.Count > 0) uidoc.ShowElements(ids);
        return ids.Count;
    }

    public static List<long> CurrentSelection(UIApplication app) =>
        app.ActiveUIDocument.Selection.GetElementIds().Select(i => i.Id()).ToList();

    public static string FamilyName(Element e) =>
        e is FamilyInstance fi ? fi.Symbol.FamilyName
        : (ParamResolver.TypeOf(e) as ElementType)?.FamilyName ?? "";

    public static string TypeName(Element e) => ParamResolver.TypeOf(e)?.Name ?? "";

    /// <summary>Non-type elements in scope. An empty selection yields no elements (not the whole model).</summary>
    private static IEnumerable<Element> Scoped(UIDocument uidoc, ElementScope scope)
    {
        var doc = uidoc.Document;
        switch (scope)
        {
            case ElementScope.ActiveView:
                return new FilteredElementCollector(doc, doc.ActiveView.Id).WhereElementIsNotElementType();
            case ElementScope.Selection:
                var ids = uidoc.Selection.GetElementIds();
                return ids.Count == 0
                    ? Enumerable.Empty<Element>()
                    : new FilteredElementCollector(doc, ids).WhereElementIsNotElementType();
            default:
                return new FilteredElementCollector(doc).WhereElementIsNotElementType();
        }
    }

    private sealed class IdComparer : IEqualityComparer<Element>
    {
        public bool Equals(Element? x, Element? y) => x?.Id == y?.Id && object.Equals(x?.Document, y?.Document);
        public int GetHashCode(Element obj) => obj.Id.GetHashCode();
    }
}
