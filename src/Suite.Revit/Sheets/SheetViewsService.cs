using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Sheets;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Views on Sheets tab (docs/suite/10 cl. 2): which views are on which sheet; place and remove in one Undo. API context.</summary>
public static class SheetViewsService
{
    private const int Chunk = 10;

    private static readonly HashSet<ViewType> NotPlaceable = new()
    {
        ViewType.DrawingSheet, ViewType.ProjectBrowser, ViewType.SystemBrowser, ViewType.Internal, ViewType.Undefined,
        ViewType.Report, ViewType.CostReport, ViewType.LoadsReport, ViewType.PresureLossReport, ViewType.ColumnSchedule, ViewType.PanelSchedule,
    };

    /// <summary>Placeable views (with labels) and the real sheets (no placeholders) with the views on them.</summary>
    public static (List<PlaceableView> Views, List<SheetAssignment> Sheets) Read(Document doc)
    {
        var views = new List<PlaceableView>();
        foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
        {
            if (v.IsTemplate || NotPlaceable.Contains(v.ViewType)) continue;
            if (v is ViewSchedule s && (s.IsTitleblockRevisionSchedule || s.IsInternalKeynoteSchedule)) continue;
            var kind = v.ViewType == ViewType.Legend ? ViewKind.Legend : v is ViewSchedule ? ViewKind.Schedule : ViewKind.View;
            views.Add(new PlaceableView(v.Id.Id(), v.Name, ViewService.Label(v.ViewType), kind));
        }
        var sheets = new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsPlaceholder)
            .Select(s => new SheetAssignment { SheetId = s.Id.Id(), Number = s.SheetNumber, Name = s.Name })
            .ToDictionary(s => s.SheetId);
        foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
            if (sheets.TryGetValue(vp.SheetId.Id(), out var s)) s.Original.Add(vp.ViewId.Id());
        foreach (var si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            if (!si.IsTitleblockRevisionSchedule && sheets.TryGetValue(si.OwnerViewId.Id(), out var s) && !s.Original.Contains(si.ScheduleId.Id())) s.Original.Add(si.ScheduleId.Id());
        foreach (var s in sheets.Values) s.Views = s.Original.ToList();
        return (Assignments.WithLabels(views), sheets.Values.OrderBy(s => s.Number, NaturalComparer.Instance).ToList());
    }

    /// <summary>Removes and places views per sheet in one TransactionGroup (one Undo). Item = sheet number.</summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<SheetViewsChange> changes)
    {
        var report = new List<ReportRow>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // Layout sheets are read before anything changes (reading after changes makes Revit regenerate).
        var layouts = new Dictionary<long, SheetService.Layout>();
        foreach (var id in changes.Select(c => c.LayoutSheetId).Where(id => id > 0).Distinct())
            if (doc.GetElement(id.ToElementId()) is ViewSheet ls) layouts[id] = SheetService.Layout.Read(doc, ls);
        var placedOn = PlacedOn(doc);

        using var group = new TransactionGroup(doc, "DocumentLink: views on sheets");
        group.Start();
        for (var i = 0; i < changes.Count; i += Chunk)
        {
            using var t = new Transaction(doc, "DocumentLink: views on sheets");
            var o = t.GetFailureHandlingOptions();
            o.SetFailuresPreprocessor(new WarningSwallower());
            t.SetFailureHandlingOptions(o);
            t.Start();
            foreach (var c in changes.Skip(i).Take(Chunk))
            {
                if (doc.GetElement(c.SheetId.ToElementId()) is not ViewSheet sheet) { report.Add(new ReportRow($"sheet {c.SheetId}", "skip", ReportResult.Error, "sheet not found")); continue; }
                Remove(doc, sheet, c.Remove, report);
                Place(doc, sheet, c, layouts.TryGetValue(c.LayoutSheetId, out var l) ? l : null, placedOn, report);
            }
            if (t.Commit() != TransactionStatus.Committed) report.Add(new ReportRow("views on sheets", "rolled back", ReportResult.Error, "Revit rolled this step back."));
        }
        group.Assimilate();
        report.Add(new ReportRow("Timing", "apply", ReportResult.Ok, $"{changes.Count} sheets {watch.Elapsed.TotalSeconds:0.0} s"));
        return report;
    }

    /// <summary>View id → sheet number for views that are on a sheet now (normal views only; legends and schedules repeat).</summary>
    private static Dictionary<long, string> PlacedOn(Document doc)
    {
        var result = new Dictionary<long, string>();
        foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
            result[vp.ViewId.Id()] = (doc.GetElement(vp.SheetId) as ViewSheet)?.SheetNumber ?? "";
        return result;
    }

    private static void Remove(Document doc, ViewSheet sheet, List<long> remove, List<ReportRow> report)
    {
        if (remove.Count == 0) return;
        var set = remove.ToHashSet();
        var ids = sheet.GetAllViewports().Where(id => doc.GetElement(id) is Viewport vp && set.Contains(vp.ViewId.Id())).ToList();
        ids.AddRange(new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>()
            .Where(si => si.OwnerViewId == sheet.Id && set.Contains(si.ScheduleId.Id())).Select(si => si.Id));
        foreach (var id in ids)
        {
            var name = doc.GetElement(id) switch { Viewport vp => doc.GetElement(vp.ViewId)?.Name, ScheduleSheetInstance si => doc.GetElement(si.ScheduleId)?.Name, _ => "" };
            try { doc.Delete(id); report.Add(new ReportRow(sheet.SheetNumber, "view removed", ReportResult.Ok, name ?? "", sheet.Id.Id())); }
            catch (Exception ex) { report.Add(new ReportRow(sheet.SheetNumber, "view not removed", ReportResult.Error, $"{name}: {ex.Message}", sheet.Id.Id())); }
        }
    }

    /// <summary>
    /// Positions: the i-th new view of a view type takes the position of the i-th viewport of that type on the layout sheet;
    /// the rest go to the centre of the title block (one view) or a grid over it.
    /// </summary>
    private static void Place(Document doc, ViewSheet sheet, SheetViewsChange c, SheetService.Layout? layout, Dictionary<long, string> placedOn, List<ReportRow> report)
    {
        if (c.Add.Count == 0) return;
        var views = c.Add.Select(id => doc.GetElement(id.ToElementId()) as View).ToList();
        var points = new XYZ?[views.Count];
        if (layout is not null)
        {
            var used = new Dictionary<ViewType, int>();
            var schedules = 0;
            for (var i = 0; i < views.Count; i++)
            {
                var v = views[i];
                if (v is null) continue;
                if (v is ViewSchedule) { if (schedules < layout.Schedules.Count) points[i] = layout.Schedules[schedules++].Point; continue; }
                used.TryGetValue(v.ViewType, out var n);
                var match = layout.Viewports.Where(x => x.View.ViewType == v.ViewType).Skip(n).FirstOrDefault();
                if (match.View is not null) { points[i] = match.Center; used[v.ViewType] = n + 1; }
            }
        }
        var free = Enumerable.Range(0, views.Count).Where(i => points[i] is null).ToList();
        if (free.Count > 0)
        {
            var box = SheetBox(doc, sheet);
            var cols = (int)Math.Ceiling(Math.Sqrt(free.Count));
            var rows = (int)Math.Ceiling(free.Count / (double)cols);
            for (var k = 0; k < free.Count; k++)
            {
                double u = (k % cols + 0.5) / cols, w = 1 - (k / cols + 0.5) / rows;
                points[free[k]] = new XYZ(box.Min.X + u * (box.Max.X - box.Min.X), box.Min.Y + w * (box.Max.Y - box.Min.Y), 0);
            }
        }

        for (var i = 0; i < views.Count; i++)
        {
            var v = views[i];
            if (v is null) { report.Add(new ReportRow(sheet.SheetNumber, "view not placed", ReportResult.Error, $"view {c.Add[i]} not found", sheet.Id.Id())); continue; }
            try
            {
                if (v is ViewSchedule)
                {
                    ScheduleSheetInstance.Create(doc, sheet.Id, v.Id, points[i]!);
                    report.Add(new ReportRow(sheet.SheetNumber, "schedule placed", ReportResult.Ok, v.Name, sheet.Id.Id()));
                    continue;
                }
                var viewId = v.Id;
                var note = v.Name;
                if (!Viewport.CanAddViewToSheet(doc, sheet.Id, viewId))
                {
                    var where = placedOn.TryGetValue(viewId.Id(), out var n) ? n : "";
                    if (where.Length == 0) { report.Add(new ReportRow(sheet.SheetNumber, "view not placed", ReportResult.Error, $"{v.Name}: Revit can't place this view (an empty view can't go on a sheet)", sheet.Id.Id())); continue; }
                    if (!c.DuplicateIfPlaced || !v.CanViewBeDuplicated(ViewDuplicateOption.WithDetailing))
                    { report.Add(new ReportRow(sheet.SheetNumber, "view not placed", ReportResult.Error, $"{v.Name} is already on sheet {where}", sheet.Id.Id())); continue; }
                    viewId = v.Duplicate(ViewDuplicateOption.WithDetailing);
                    note = $"{doc.GetElement(viewId).Name} (copy of {v.Name}, which is on {where})";
                }
                if (Viewport.Create(doc, sheet.Id, viewId, points[i]!) is null)
                { report.Add(new ReportRow(sheet.SheetNumber, "view not placed", ReportResult.Error, $"{v.Name}: Revit refused the viewport", sheet.Id.Id())); continue; }
                if (v.ViewType != ViewType.Legend) placedOn[viewId.Id()] = sheet.SheetNumber;
                report.Add(new ReportRow(sheet.SheetNumber, "view placed", ReportResult.Ok, note, sheet.Id.Id()));
            }
            catch (Exception ex) { report.Add(new ReportRow(sheet.SheetNumber, "view not placed", ReportResult.Error, $"{v.Name}: {ex.Message}", sheet.Id.Id())); }
        }
    }

    /// <summary>Drawing area: the title block's box shrunk by 10 % per side, or an A1 landscape sheet when there is no title block.</summary>
    private static BoundingBoxXYZ SheetBox(Document doc, ViewSheet sheet)
    {
        var bb = SheetService.TitleBlockOf(doc, sheet)?.get_BoundingBox(sheet);
        if (bb is null || bb.Max.X - bb.Min.X < 0.1)
        {
            double Mm(double mm) => UnitUtils.ConvertToInternalUnits(mm, UnitTypeId.Millimeters);
            bb = new BoundingBoxXYZ { Min = XYZ.Zero, Max = new XYZ(Mm(841), Mm(594), 0) };
        }
        var dx = (bb.Max.X - bb.Min.X) * 0.1;
        var dy = (bb.Max.Y - bb.Min.Y) * 0.1;
        return new BoundingBoxXYZ { Min = new XYZ(bb.Min.X + dx, bb.Min.Y + dy, 0), Max = new XYZ(bb.Max.X - dx, bb.Max.Y - dy, 0) };
    }

    private sealed class WarningSwallower : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (var f in a.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }
}
