using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

public sealed record CategoryItem(long Id, string Name, string BuiltInName, CategoryType Type, int Count);

/// <summary>Collects elements for each source tab. Must run in API context.</summary>
public static class ElementSource
{
    public static List<CategoryItem> ListCategories(UIApplication app, CategoryType type, ElementScope scope)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var counts = new Dictionary<long, int>();
        foreach (var e in Scoped(uidoc, scope))
        {
            var c = e.Category;
            if (c is null || c.CategoryType != type) continue;
            counts[c.Id.Id()] = counts.TryGetValue(c.Id.Id(), out var n) ? n + 1 : 1;
        }

        var result = new List<CategoryItem>();
        foreach (Category c in doc.Settings.Categories)
        {
            if (c.CategoryType != type || !counts.TryGetValue(c.Id.Id(), out var n)) continue;
            var bic = c.BuiltInCategory;
            result.Add(new CategoryItem(c.Id.Id(), c.Name, bic.ToString(), type, n));
        }
        return result.OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static List<Element> Collect(UIApplication app, ExportRequest req)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        IEnumerable<Element> elements = req.Tab switch
        {
            SourceTab.Elements => req.ElementIds.Select(id => doc.GetElement(id.ToElementId())).Where(e => e is not null)!,
            SourceTab.Schedules => req.ScheduleIds.SelectMany(id =>
                new FilteredElementCollector(doc, id.ToElementId()).WhereElementIsNotElementType().ToElements()),
            _ => Scoped(uidoc, req.Scope)
                    .Where(e => e.Category is not null && req.CategoryIds.Contains(e.Category.Id.Id())),
        };

        var list = elements.Distinct(new IdComparer()).ToList();
        return req.SortByType
            ? list.OrderBy(e => e.Category?.Name).ThenBy(e => e.GetTypeId().Id()).ThenBy(e => e.Id.Id()).ToList()
            : list.OrderBy(e => e.Category?.Name).ThenBy(e => FamilyName(e)).ThenBy(e => e.Id.Id()).ToList();
    }

    /// <summary>Replaces Revit's selection with the elements and zooms to them. Returns the count.</summary>
    public static int SelectInRevit(UIApplication app, IEnumerable<Element> elements)
    {
        var uidoc = app.ActiveUIDocument;
        var ids = elements.Select(e => e.Id).ToList();
        uidoc.Selection.SetElementIds(ids);
        if (ids.Count > 0) uidoc.ShowElements(ids);
        return ids.Count;
    }

    public static List<long> CurrentSelection(UIApplication app) =>
        app.ActiveUIDocument.Selection.GetElementIds().Select(i => i.Id()).ToList();

    public static string FamilyName(Element e) =>
        e is FamilyInstance fi ? fi.Symbol.FamilyName
        : (ParamResolver.GetType(e) as ElementType)?.FamilyName ?? "";

    public static string TypeName(Element e) => ParamResolver.GetType(e)?.Name ?? "";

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
        public bool Equals(Element? x, Element? y) => x?.Id == y?.Id;
        public int GetHashCode(Element obj) => obj.Id.GetHashCode();
    }
}
