using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>
/// "Include linked files" (01 cl. 10): elements of loaded Revit links. Sheet plans hold element ids as longs, so a linked element
/// is encoded as a negative number: -((link ordinal + 1) &lt;&lt; 40 | element id). The ordinal refers to <see cref="Links"/> of the current document.
/// </summary>
public static partial class ElementSource
{
    private const int LinkShift = 40;
    private static readonly long IdMask = (1L << LinkShift) - 1;

    /// <summary>Loaded link documents of <paramref name="doc"/>, one per linked file, in a stable order.</summary>
    public static List<(Document Doc, ElementId InstanceId)> Links(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Select(l => (Doc: l.GetLinkDocument(), l.Id))
            .Where(l => l.Doc is not null)
            .GroupBy(l => l.Doc.PathName, StringComparer.OrdinalIgnoreCase).Select(g => g.First())
            .OrderBy(l => l.Doc.Title, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>Name shown in the Source column.</summary>
    public static string LinkName(Document linkDoc) => linkDoc.Title;

    /// <summary>The number a sheet plan stores for an element (negative for linked elements).</summary>
    public static long RefOf(Document host, Element e)
    {
        if (!e.Document.IsLinked) return e.Id.Id();
        var links = Links(host);
        var i = links.FindIndex(l => l.Doc.Equals(e.Document));
        return i < 0 ? e.Id.Id() : -(((long)(i + 1) << LinkShift) | e.Id.Id());
    }

    /// <summary>Element of a plan number: host element, or the linked element it encodes.</summary>
    public static Element? Resolve(Document host, long reference, IReadOnlyList<(Document Doc, ElementId InstanceId)>? links = null)
    {
        if (reference >= 0) return host.GetElement(reference.ToElementId());
        var raw = -reference;
        var ordinal = (int)(raw >> LinkShift) - 1;
        links ??= Links(host);
        return ordinal >= 0 && ordinal < links.Count ? links[ordinal].Doc.GetElement((raw & IdMask).ToElementId()) : null;
    }

    /// <summary>Non-type elements of every loaded link with a category in <paramref name="categoryIds"/> (built-in category ids match across files).</summary>
    public static IEnumerable<Element> LinkedElements(Document host, ElementScope scope, ICollection<long> categoryIds)
    {
        if (scope == ElementScope.Selection) yield break; // linked elements can't be in Revit's element selection
        var wanted = new HashSet<long>(categoryIds);
        // Active view: links shown in the view, with all their elements (per-element visibility in a link view is not read).
        var shown = scope == ElementScope.ActiveView
            ? new HashSet<long>(new FilteredElementCollector(host, host.ActiveView.Id).OfClass(typeof(RevitLinkInstance)).ToElementIds().Select(i => i.Id()))
            : null;
        foreach (var (link, instance) in Links(host))
        {
            if (shown is not null && !shown.Contains(instance.Id())) continue;
            foreach (var e in new FilteredElementCollector(link).WhereElementIsNotElementType())
                if (e.Category is { } c && wanted.Contains(c.Id.Id())) yield return e;
        }
    }

    /// <summary>Non-type elements of every loaded link (for category counts).</summary>
    private static IEnumerable<Element> AllLinkedElements(Document host, ElementScope scope) =>
        scope == ElementScope.Selection ? Enumerable.Empty<Element>()
        : LinkedElements(host, scope, AllCategoryIds(host));

    private static List<long> AllCategoryIds(Document doc)
    {
        var ids = new List<long>();
        foreach (Category c in doc.Settings.Categories) ids.Add(c.Id.Id());
        ids.AddRange(ModelTabExtras.Select(b => (long)(int)b));
        return ids;
    }

    /// <summary>Only the elements of the open model (for select / isolate, which can't act on linked elements).</summary>
    public static IEnumerable<Element> HostOnly(IEnumerable<Element> elements) => elements.Where(e => !e.Document.IsLinked);
}
