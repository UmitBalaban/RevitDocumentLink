using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>One of the four view-range planes: level (id as text, special ids for Associated/Above/Below/Unlimited) + offset in display units.</summary>
public sealed class RangePlane
{
    public string LevelId { get; set; } = "";
    public double Offset { get; set; }
}

/// <summary>View range of one plan view (docs/suite/20 cl. 4).</summary>
public sealed class RangeInfo
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public string ViewType { get; set; } = "";
    public string Level { get; set; } = "";
    /// <summary>Name of the template that controls the view range, "" = editable.</summary>
    public string ControlledBy { get; set; } = "";
    public long TemplateId { get; set; } = -1;
    public RangePlane Top { get; set; } = new();
    public RangePlane Cut { get; set; } = new();
    public RangePlane Bottom { get; set; } = new();
    public RangePlane Depth { get; set; } = new();
}

/// <summary>A staged view-range change: the planes to write (null = unchanged).</summary>
public sealed class RangeChange
{
    public long Id { get; init; }
    public RangePlane? Top { get; init; }
    public RangePlane? Cut { get; init; }
    public RangePlane? Bottom { get; init; }
    public RangePlane? Depth { get; init; }
}

/// <summary>View Range tab: read and write the view range of plan views in project display units. API context.</summary>
public static class ViewRangeService
{
    private static readonly HashSet<ViewType> Plans = new() { ViewType.FloorPlan, ViewType.CeilingPlan, ViewType.EngineeringPlan, ViewType.AreaPlan };

    /// <summary>Unit symbol of lengths in the project, e.g. "mm".</summary>
    public static string UnitLabel(Document doc)
    {
        var unit = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId();
        try { return LabelUtils.GetLabelForUnit(unit); } catch { return ""; }
    }

    /// <summary>Levels plus the special choices, as (id text, label).</summary>
    public static List<LabeledId> LevelChoices(Document doc)
    {
        var list = new List<LabeledId>
        {
            new(PlanViewRange.Current.Id().ToString(), "Associated Level"),
            new(PlanViewRange.LevelAbove.Id().ToString(), "Level Above"),
            new(PlanViewRange.LevelBelow.Id().ToString(), "Level Below"),
            new(PlanViewRange.Unlimited.Id().ToString(), "Unlimited"),
        };
        list.AddRange(new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation)
            .Select(l => new LabeledId(l.Id.Id().ToString(), l.Name)));
        return list.GroupBy(l => l.Id).Select(g => g.First()).ToList();
    }

    public static List<RangeInfo> Read(Document doc)
    {
        var unit = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId();
        var rangeParam = new ElementId(BuiltInParameter.PLAN_VIEW_RANGE);
        var result = new List<RangeInfo>();
        foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>())
        {
            if (v.IsTemplate || !Plans.Contains(v.ViewType)) continue;
            PlanViewRange r;
            try { r = v.GetViewRange(); } catch { continue; }
            var info = new RangeInfo { Id = v.Id.Id(), Name = v.Name, ViewType = ViewService.Label(v.ViewType), Level = v.GenLevel?.Name ?? "" };
            if (doc.GetElement(v.ViewTemplateId) is View t && t.GetTemplateParameterIds().Contains(rangeParam) && !t.GetNonControlledTemplateParameterIds().Contains(rangeParam))
            {
                info.ControlledBy = t.Name;
                info.TemplateId = t.Id.Id();
            }
            RangePlane P(PlanViewPlane p) => new()
            {
                LevelId = r.GetLevelId(p).Id().ToString(),
                Offset = Math.Round(UnitUtils.ConvertFromInternalUnits(r.GetOffset(p), unit), 6),
            };
            info.Top = P(PlanViewPlane.TopClipPlane);
            info.Cut = P(PlanViewPlane.CutPlane);
            info.Bottom = P(PlanViewPlane.BottomClipPlane);
            info.Depth = P(PlanViewPlane.ViewDepthPlane);
            result.Add(info);
        }
        return result.OrderBy(r => r.ViewType).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Writes the ranges in one transaction. Template-controlled views are skipped and reported, unless
    /// <paramref name="editTemplates"/> is set: then the change goes to their template (once per template).
    /// </summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<RangeChange> changes, bool editTemplates)
    {
        var unit = doc.GetUnits().GetFormatOptions(SpecTypeId.Length).GetUnitTypeId();
        var rangeParam = new ElementId(BuiltInParameter.PLAN_VIEW_RANGE);
        var report = new List<ReportRow>();
        var doneTemplates = new HashSet<long>();
        using var t = new Transaction(doc, "DocumentLink: view range");
        t.Start();
        foreach (var c in changes)
        {
            if (doc.GetElement(c.Id.ToElementId()) is not View v) { report.Add(new ReportRow($"view {c.Id}", "skip", ReportResult.Error, "view not found")); continue; }
            var target = v;
            if (doc.GetElement(v.ViewTemplateId) is View tpl && tpl.GetTemplateParameterIds().Contains(rangeParam) && !tpl.GetNonControlledTemplateParameterIds().Contains(rangeParam))
            {
                if (!editTemplates) { report.Add(new ReportRow(v.Name, "not changed", ReportResult.Warning, $"view range is controlled by template '{tpl.Name}'")); continue; }
                if (!doneTemplates.Add(tpl.Id.Id())) { report.Add(new ReportRow(v.Name, "via template", ReportResult.Ok, tpl.Name)); continue; }
                target = tpl;
            }
            try
            {
                var plan = target as ViewPlan ?? throw new InvalidOperationException("not a plan view or plan template");
                var r = plan.GetViewRange();
                void Set(PlanViewPlane p, RangePlane? x)
                {
                    if (x is null) return;
                    // Templates only take relative levels (Associated / Above / Below / Unlimited): a real level keeps the template's own choice.
                    var level = x.LevelId.Length > 0 ? long.Parse(x.LevelId).ToElementId() : ElementId.InvalidElementId;
                    var special = level == PlanViewRange.Current || level == PlanViewRange.LevelAbove || level == PlanViewRange.LevelBelow || level == PlanViewRange.Unlimited;
                    if (level != ElementId.InvalidElementId && (!target.IsTemplate || special)) r.SetLevelId(p, level);
                    r.SetOffset(p, UnitUtils.ConvertToInternalUnits(x.Offset, unit));
                }
                Set(PlanViewPlane.TopClipPlane, c.Top);
                Set(PlanViewPlane.CutPlane, c.Cut);
                Set(PlanViewPlane.BottomClipPlane, c.Bottom);
                Set(PlanViewPlane.ViewDepthPlane, c.Depth);
                plan.SetViewRange(r);
                report.Add(new ReportRow(target == v ? v.Name : $"{v.Name} → template {target.Name}", "view range set", ReportResult.Ok));
            }
            catch (Exception ex) { report.Add(new ReportRow(v.Name, "view range not set", ReportResult.Error, ex.Message)); }
        }
        t.Commit();
        return report;
    }
}
