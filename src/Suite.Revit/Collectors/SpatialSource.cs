using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Spatial tab: Rooms, Spaces and Areas, placed and unplaced.</summary>
public static partial class ElementSource
{
    /// <summary>Spatial categories, always listed (also with 0 elements, so new rooms/spaces can be created from Excel).</summary>
    public static readonly BuiltInCategory[] SpatialCategories =
        { BuiltInCategory.OST_Rooms, BuiltInCategory.OST_MEPSpaces, BuiltInCategory.OST_Areas };

    /// <summary>Spatial tab list: Rooms / Spaces / Areas with their element counts in scope (unplaced ones included).</summary>
    public static List<CategoryItem> ListSpatial(UIApplication app, ElementScope scope, bool includeLinks = false)
    {
        var uidoc = app.ActiveUIDocument;
        var scoped = Scoped(uidoc, scope);
        if (includeLinks) scoped = scoped.Concat(LinkedElements(uidoc.Document, scope, SpatialCategories.Select(b => (long)(int)b).ToList()));
        return ListSpatial(uidoc.Document, scoped);
    }

    /// <summary>Testable core of <see cref="ListSpatial(UIApplication, ElementScope)"/>.</summary>
    public static List<CategoryItem> ListSpatial(Document doc, IEnumerable<Element> scoped)
    {
        var counts = SpatialCategories.ToDictionary(b => (long)(int)b, _ => 0);
        foreach (var e in scoped)
        {
            var id = e.Category?.Id.Id();
            if (id is long l && counts.ContainsKey(l)) counts[l]++;
        }
        var items = new List<CategoryItem>();
        foreach (var bic in SpatialCategories)
        {
            var cat = Category.GetCategory(doc, bic);
            if (cat is null) continue;
            items.Add(new CategoryItem(cat.Id.Id(), cat.Name, bic.ToString(), cat.CategoryType, counts[(int)bic]));
        }
        return items;
    }

    /// <summary>Parameters pre-selected on the Spatial tab, in this order (the minimum for new rows plus Level).</summary>
    public static readonly BuiltInParameter[] SpatialDefaultFields =
        { BuiltInParameter.ROOM_NUMBER, BuiltInParameter.ROOM_NAME, BuiltInParameter.ROOM_LEVEL_ID, BuiltInParameter.ROOM_PHASE };
}
