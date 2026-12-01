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
        BuiltInCategory.OST_ProjectInformation, // export and import Project Information like any other category
    };

    /// <summary>
    /// Categories with elements in scope. Model tab = Model + AnalyticalModel categories plus groups;
    /// imported CAD categories (no BuiltInCategory, e.g. "Details.dwg") are left out.
    /// </summary>
    public static List<CategoryItem> ListCategories(UIApplication app, CategoryType type, ElementScope scope, bool includeLinks = false, double? boxOffsetMm = null)
    {
        var uidoc = app.ActiveUIDocument;
        var doc = uidoc.Document;
        var topLevel = new HashSet<long>();
        foreach (Category c in doc.Settings.Categories) topLevel.Add(c.Id.Id());

        var found = new Dictionary<long, (Category Cat, int Count)>();
        var elements = includeLinks ? Scoped(uidoc, scope, boxOffsetMm).Concat(AllLinkedElements(doc, scope)) : Scoped(uidoc, scope, boxOffsetMm);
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
            SourceTab.Elements => Scoped(uidoc, req.Scope, req.SectionBoxOffsetMm).Where(e => typeSet.Contains(e.GetTypeId().Id())),
            SourceTab.Panels => PanelSource.Collect(doc, req.CategoryIds),
            SourceTab.Schedules => req.ScheduleIds.SelectMany(id =>
                new FilteredElementCollector(doc, id.ToElementId()).WhereElementIsNotElementType().ToElements()),
            _ => Scoped(uidoc, req.Scope, req.Tab == SourceTab.Model ? req.SectionBoxOffsetMm : null)
                    .Where(e => e.Category is not null && req.CategoryIds.Contains(e.Category.Id.Id())),
        };
        if (req.IncludeLinks && req.Tab is SourceTab.Model or SourceTab.Annotation or SourceTab.Spatial)
            elements = elements.Concat(LinkedElements(doc, req.Scope, req.CategoryIds));

        var list = elements.Distinct(new IdComparer()).ToList();
        if (req.ByType) return TypesOf(list);
        if (req.Tab == SourceTab.Panels) return list; // panels, then each panel's circuits in slot order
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
    private static IEnumerable<Element> Scoped(UIDocument uidoc, ElementScope scope, double? boxOffsetMm = null)
    {
        var doc = uidoc.Document;
        FilteredElementCollector c;
        switch (scope)
        {
            case ElementScope.ActiveView:
                c = new FilteredElementCollector(doc, doc.ActiveView.Id); break;
            case ElementScope.Selection:
                var ids = uidoc.Selection.GetElementIds();
                if (ids.Count == 0) return Enumerable.Empty<Element>();
                c = new FilteredElementCollector(doc, ids); break;
            default:
                c = new FilteredElementCollector(doc); break;
        }
        c.WhereElementIsNotElementType();
        if (boxOffsetMm is { } mm) c.WherePasses(SectionBoxFilter(doc, mm));
        return c;
    }

    /// <summary>
    /// "Inside the section box": elements whose bounding box meets the active 3D view's section box, grown by
    /// <paramref name="offsetMm"/> (may be negative). Throws when the active view has no active section box.
    /// </summary>
    public static ElementFilter SectionBoxFilter(Document doc, double offsetMm)
    {
        if (doc.ActiveView is not View3D v || !v.IsSectionBoxActive)
            throw new InvalidOperationException("The section box filter needs an active 3D view with its section box turned on.");
        return SectionBoxFilter(v, offsetMm);
    }

    public static ElementFilter SectionBoxFilter(View3D v, double offsetMm)
    {
        var box = v.GetSectionBox();
        var corners = new[] { box.Min.X, box.Max.X }.SelectMany(x => new[] { box.Min.Y, box.Max.Y }.SelectMany(y => new[] { box.Min.Z, box.Max.Z }
            .Select(z => box.Transform.OfPoint(new XYZ(x, y, z))))).ToList();
        var o = UnitUtils.ConvertToInternalUnits(offsetMm, UnitTypeId.Millimeters);
        var min = new XYZ(corners.Min(p => p.X) - o, corners.Min(p => p.Y) - o, corners.Min(p => p.Z) - o);
        var max = new XYZ(corners.Max(p => p.X) + o, corners.Max(p => p.Y) + o, corners.Max(p => p.Z) + o);
        if (min.X > max.X || min.Y > max.Y || min.Z > max.Z) { min = max = new XYZ(1e9, 1e9, 1e9); } // shrunk away: nothing is inside
        return new BoundingBoxIntersectsFilter(new Outline(min, max));
    }

    private sealed class IdComparer : IEqualityComparer<Element>
    {
        public bool Equals(Element? x, Element? y) => x?.Id == y?.Id && object.Equals(x?.Document, y?.Document);
        public int GetHashCode(Element obj) => obj.Id.GetHashCode();
    }
}
