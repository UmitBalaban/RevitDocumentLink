using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Show / isolate / section box for the elements of a list (Excel Sync view tools). API context, no open transaction.</summary>
public static class ViewTools
{
    /// <summary>Section boxes this session replaced: view id → (was active, old box), so Reset view can put them back.</summary>
    private static readonly Dictionary<long, (bool Active, BoundingBoxXYZ Box)> OldBoxes = new();

    /// <summary>Zooms to the elements without changing the selection.</summary>
    public static int Show(UIApplication app, IEnumerable<Element> elements)
    {
        var ids = ElementSource.HostOnly(elements).Select(e => e.Id).ToList();
        if (ids.Count > 0) app.ActiveUIDocument.ShowElements(ids);
        return ids.Count;
    }

    /// <summary>Temporary isolate (Revit's sunglasses mode) of the elements that are in the active view. Returns how many.</summary>
    public static int Isolate(UIApplication app, IEnumerable<Element> elements) => Isolate(app.ActiveUIDocument.Document.ActiveView, elements);

    public static int Isolate(View view, IEnumerable<Element> elements)
    {
        var doc = view.Document;
        if (!view.CanUseTemporaryVisibilityModes()) throw new InvalidOperationException($"'{view.Name}' can't isolate elements (schedules, sheets and legends can't).");
        var inView = new HashSet<long>(new FilteredElementCollector(doc, view.Id).WhereElementIsNotElementType().ToElementIds().Select(i => i.Id()));
        var ids = ElementSource.HostOnly(elements).Select(e => e.Id).Where(i => inView.Contains(i.Id())).ToList();
        if (ids.Count == 0) return 0;
        using var t = new Transaction(doc, "DocumentLink: isolate");
        t.Start();
        if (view.IsTemporaryHideIsolateActive()) view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
        view.IsolateElementsTemporary(ids);
        t.Commit();
        return ids.Count;
    }

    /// <summary>Section box of the active 3D view around the elements (+ 300 mm). The old box is kept for <see cref="Reset"/>.</summary>
    public static int SectionBox(UIApplication app, IEnumerable<Element> elements) => SectionBox(app.ActiveUIDocument.Document.ActiveView, elements);

    public static int SectionBox(View active, IEnumerable<Element> elements)
    {
        var doc = active.Document;
        if (active is not View3D view || view.IsTemplate) throw new InvalidOperationException("Open a 3D view first – a section box needs a 3D view.");
        XYZ? min = null, max = null;
        var n = 0;
        foreach (var e in ElementSource.HostOnly(elements))
        {
            var bb = e.get_BoundingBox(null);
            if (bb is null) continue;
            min = min is null ? bb.Min : new XYZ(Math.Min(min.X, bb.Min.X), Math.Min(min.Y, bb.Min.Y), Math.Min(min.Z, bb.Min.Z));
            max = max is null ? bb.Max : new XYZ(Math.Max(max.X, bb.Max.X), Math.Max(max.Y, bb.Max.Y), Math.Max(max.Z, bb.Max.Z));
            n++;
        }
        if (min is null || max is null) return 0;
        var pad = new XYZ(1, 1, 1); // ~300 mm (internal units are feet)
        using var t = new Transaction(doc, "DocumentLink: section box");
        t.Start();
        var key = view.Id.Id();
        if (!OldBoxes.ContainsKey(key)) OldBoxes[key] = (view.IsSectionBoxActive, view.GetSectionBox());
        // The section box is in the view's model transform; elements' boxes are in model coordinates.
        view.SetSectionBox(new BoundingBoxXYZ { Min = min - pad, Max = max + pad });
        view.IsSectionBoxActive = true;
        t.Commit();
        return n;
    }

    /// <summary>Ends temporary isolate and restores a section box this session changed in the active view.</summary>
    public static string Reset(UIApplication app) => Reset(app.ActiveUIDocument.Document.ActiveView);

    public static string Reset(View view)
    {
        var doc = view.Document;
        var done = new List<string>();
        using var t = new Transaction(doc, "DocumentLink: reset view");
        t.Start();
        if (view.IsTemporaryHideIsolateActive())
        {
            view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
            done.Add("isolation ended");
        }
        if (view is View3D v3 && OldBoxes.TryGetValue(v3.Id.Id(), out var old))
        {
            v3.SetSectionBox(old.Box);
            v3.IsSectionBoxActive = old.Active;
            OldBoxes.Remove(v3.Id.Id());
            done.Add(old.Active ? "section box restored" : "section box removed");
        }
        t.Commit();
        return done.Count == 0 ? "Nothing to reset in the active view." : string.Join(", ", done) + ".";
    }
}
