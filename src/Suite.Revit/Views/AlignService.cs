using Autodesk.Revit.DB;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>A viewport on a sheet (Align Views lists).</summary>
public sealed record ViewportItem(long Id, long SheetId, string Sheet, string View, string ViewType, string Family, int Scale);

/// <summary>Align Views (docs/suite/20 cl. 5). API context.</summary>
public static class AlignService
{
    private static readonly HashSet<ViewType> PlanTypes = new() { ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan };

    /// <summary>"View family" used by "similar views only": plan types count as one family.</summary>
    public static string FamilyOf(ViewType t) => PlanTypes.Contains(t) ? "Plan" : t.ToString();

    public static List<ViewportItem> ListViewports(Document doc)
    {
        var result = new List<ViewportItem>();
        foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
        {
            if (doc.GetElement(vp.SheetId) is not ViewSheet sheet || doc.GetElement(vp.ViewId) is not View v) continue;
            result.Add(new ViewportItem(vp.Id.Id(), sheet.Id.Id(), $"{sheet.SheetNumber} - {sheet.Name}", v.Name, ViewService.Label(v.ViewType),
                FamilyOf(v.ViewType), v.ViewType == ViewType.DraftingView ? 0 : v.Scale));
        }
        return result.OrderBy(r => r.Sheet, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.View).ToList();
    }

    /// <summary>The active sheet and its first viewport, to preselect the reference.</summary>
    public static (long SheetId, long ViewportId) ActiveReference(Autodesk.Revit.UI.UIDocument uidoc)
    {
        if (uidoc.ActiveView is not ViewSheet s) return (-1, -1);
        var first = s.GetAllViewports().FirstOrDefault();
        return (s.Id.Id(), first?.Id() ?? -1);
    }

    /// <summary>
    /// Aligns the targets to the reference in one transaction. byModel: plan-type views are moved so the model origin lands
    /// on the same sheet point as on the reference (works for any model point when scales match); other views fall back to
    /// viewport position. applyScopeBox copies the reference view's scope box first (it changes the crop).
    /// </summary>
    public static List<ReportRow> Align(Document doc, long referenceId, IReadOnlyList<long> targetIds, bool byModel, bool applyScopeBox)
    {
        var report = new List<ReportRow>();
        var refVp = doc.GetElement(referenceId.ToElementId()) as Viewport ?? throw new InvalidOperationException("reference viewport not found");
        var refView = (View)doc.GetElement(refVp.ViewId);
        using var t = new Transaction(doc, "DocumentLink: align views");
        t.Start();

        if (applyScopeBox)
        {
            var box = refView.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP)?.AsElementId() ?? ElementId.InvalidElementId;
            foreach (var id in targetIds)
            {
                if (doc.GetElement(id.ToElementId()) is not Viewport vp || doc.GetElement(vp.ViewId) is not View v) continue;
                var p = v.get_Parameter(BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP);
                if (p is null || p.IsReadOnly) { report.Add(new ReportRow(v.Name, "scope box not applied", ReportResult.Warning, p is null ? "view has no scope box" : "controlled by its template")); continue; }
                try { p.Set(box); } catch (Exception ex) { report.Add(new ReportRow(v.Name, "scope box not applied", ReportResult.Warning, ex.Message)); }
            }
            doc.Regenerate();
        }

        var refSheetPoint = byModel && PlanTypes.Contains(refView.ViewType) ? SheetPointOfOrigin(refVp, refView) : null;
        var refCenter = refVp.GetBoxCenter();
        foreach (var id in targetIds)
        {
            if (id == referenceId) continue;
            if (doc.GetElement(id.ToElementId()) is not Viewport vp || doc.GetElement(vp.ViewId) is not View v)
            { report.Add(new ReportRow($"viewport {id}", "not aligned", ReportResult.Error, "viewport not found")); continue; }
            var label = $"{(doc.GetElement(vp.SheetId) as ViewSheet)?.SheetNumber} · {v.Name}";
            try
            {
                if (refSheetPoint is not null && PlanTypes.Contains(v.ViewType) && SheetPointOfOrigin(vp, v) is { } here)
                {
                    // The projection-to-sheet transform is only refreshed by a regenerate, and the box centre is not exactly
                    // linear to it (annotation crop, title); move, regenerate, measure again until it is within 0.01 mm.
                    for (var pass = 0; pass < 4 && here is not null; pass++)
                    {
                        var move = new XYZ(refSheetPoint.X - here.X, refSheetPoint.Y - here.Y, 0);
                        if (move.GetLength() < 3e-5) break;
                        vp.SetBoxCenter(vp.GetBoxCenter() + move);
                        doc.Regenerate();
                        here = SheetPointOfOrigin(vp, v);
                    }
                    var note = v.Scale != refView.Scale ? $"scale 1:{v.Scale} differs from the reference (1:{refView.Scale}) – only the origin lines up" : "";
                    report.Add(new ReportRow(label, "aligned by model coordinates", note.Length == 0 ? ReportResult.Ok : ReportResult.Warning, note, vp.Id.Id()));
                }
                else
                {
                    vp.SetBoxCenter(new XYZ(refCenter.X, refCenter.Y, vp.GetBoxCenter().Z));
                    var why = !byModel ? "" : refSheetPoint is null ? "reference is not a plan view – used viewport position" : "not a plan view – used viewport position";
                    report.Add(new ReportRow(label, byModel ? "aligned by position (fallback)" : "aligned by position", why.Length == 0 ? ReportResult.Ok : ReportResult.Warning, why, vp.Id.Id()));
                }
            }
            catch (Exception ex) { report.Add(new ReportRow(label, "not aligned", ReportResult.Error, ex.Message, vp.Id.Id())); }
        }
        t.Commit();
        return report;
    }

    /// <summary>Where the model origin (0,0,0) lands on the sheet for this viewport (null when the view has no single projection).</summary>
    public static XYZ? SheetPointOfOrigin(Viewport vp, View v)
    {
        var transforms = v.GetModelToProjectionTransforms();
        if (transforms.Count != 1) return null;
        var proj = transforms[0].GetModelToProjectionTransform().OfPoint(XYZ.Zero);
        return vp.GetProjectionToSheetTransform().OfPoint(proj);
    }
}
