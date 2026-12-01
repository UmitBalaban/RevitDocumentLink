using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Views tab (docs/suite/20 cl. 1): read views and dropdown sources, apply staged changes in one Undo. API context.</summary>
public static class ViewService
{
    private static readonly HashSet<ViewType> Excluded = new()
    {
        ViewType.DrawingSheet, ViewType.ProjectBrowser, ViewType.SystemBrowser, ViewType.Internal, ViewType.Undefined,
        ViewType.Report, ViewType.CostReport, ViewType.LoadsReport, ViewType.PresureLossReport, ViewType.PanelSchedule,
        ViewType.ColumnSchedule,
    };

    private static readonly (string Key, BuiltInParameter Bip)[] PropParams =
    {
        (ViewProps.ScopeBox, BuiltInParameter.VIEWER_VOLUME_OF_INTEREST_CROP),
        (ViewProps.DetailLevel, BuiltInParameter.VIEW_DETAIL_LEVEL),
        (ViewProps.Scale, BuiltInParameter.VIEW_SCALE_PULLDOWN_METRIC),
        (ViewProps.Phase, BuiltInParameter.VIEW_PHASE),
        (ViewProps.PhaseFilter, BuiltInParameter.VIEW_PHASE_FILTER),
        (ViewProps.Discipline, BuiltInParameter.VIEW_DISCIPLINE),
        (ViewProps.TitleOnSheet, BuiltInParameter.VIEW_DESCRIPTION),
    };

    /// <summary>Parameters shown as fixed columns or meaningless as text; not offered as extra columns.</summary>
    private static readonly HashSet<BuiltInParameter> NotExtra = new()
    {
        BuiltInParameter.VIEW_NAME, BuiltInParameter.VIEW_TEMPLATE, BuiltInParameter.VIEW_TYPE, BuiltInParameter.VIEW_FAMILY,
        BuiltInParameter.VIEW_SCALE, BuiltInParameter.VIEW_SCALE_PULLDOWN_IMPERIAL, BuiltInParameter.ELEM_FAMILY_PARAM, BuiltInParameter.ELEM_TYPE_PARAM,
        BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM, BuiltInParameter.ELEM_CATEGORY_PARAM, BuiltInParameter.ELEM_CATEGORY_PARAM_MT,
        BuiltInParameter.SYMBOL_ID_PARAM, BuiltInParameter.VIEW_DEPENDENCY,
    };

    public static string Label(ViewType t) => t switch
    {
        ViewType.FloorPlan => "Floor Plan",
        ViewType.CeilingPlan => "Ceiling Plan",
        ViewType.EngineeringPlan => "Structural Plan",
        ViewType.AreaPlan => "Area Plan",
        ViewType.ThreeD => "3D View",
        ViewType.DraftingView => "Drafting View",
        ViewType.Schedule => "Schedule",
        ViewType.Legend => "Legend",
        ViewType.Elevation => "Elevation",
        ViewType.Section => "Section",
        ViewType.Detail => "Detail View",
        ViewType.Walkthrough => "Walkthrough",
        ViewType.Rendering => "Rendering",
        _ => t.ToString(),
    };

    public static ViewLookups Lookups(Document doc)
    {
        LabeledId L(Element e, string extra = "") => new(e.Id.Id().ToString(), e.Name, extra);
        var none = new LabeledId("-1", "<None>");
        var templates = new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => v.IsTemplate)
            .Select(v => L(v, v.ViewType.ToString())).OrderBy(t => t.Label).ToList();
        templates.Insert(0, none);
        var scope = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_VolumeOfInterest).WhereElementIsNotElementType()
            .Select(e => L(e)).OrderBy(s => s.Label).ToList();
        scope.Insert(0, none);
        var phases = doc.Phases.Cast<Phase>().Select(p => L(p)).ToList();
        var filters = new FilteredElementCollector(doc).OfClass(typeof(PhaseFilter)).Select(e => L(e)).OrderBy(f => f.Label).ToList();
        filters.Insert(0, none);
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        var fixedBips = new HashSet<BuiltInParameter>(PropParams.Select(p => p.Bip).Concat(NotExtra));
        foreach (var g in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>().Where(v => !v.IsTemplate).GroupBy(v => v.ViewType))
            foreach (var v in g.Take(10))
                foreach (Parameter p in v.Parameters)
                    if (p.StorageType != StorageType.None && !(p.Definition is InternalDefinition d && fixedBips.Contains(d.BuiltInParameter)))
                        names.Add(p.Definition.Name);
        return new ViewLookups
        {
            Templates = templates, ScopeBoxes = scope, Phases = phases, PhaseFilters = filters,
            DetailLevels = new[] { ViewDetailLevel.Coarse, ViewDetailLevel.Medium, ViewDetailLevel.Fine }
                .Select(d => new LabeledId(d.ToString(), d.ToString())).ToList(),
            Disciplines = Enum.GetValues(typeof(ViewDiscipline)).Cast<ViewDiscipline>()
                .Select(d => new LabeledId(d.ToString(), d.ToString())).ToList(),
            Parameters = names.ToList(),
        };
    }

    public static List<ViewInfo> ReadViews(Document doc, IReadOnlyCollection<string>? parameters = null)
    {
        // Placement: viewports and schedule instances → sheet numbers.
        var placed = new Dictionary<long, List<string>>();
        void Place(ElementId viewId, ElementId sheetId)
        {
            var number = (doc.GetElement(sheetId) as ViewSheet)?.SheetNumber ?? "";
            var k = viewId.Id();
            if (!placed.TryGetValue(k, out var l)) placed[k] = l = new List<string>();
            if (!l.Contains(number)) l.Add(number);
        }
        foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>()) Place(vp.ViewId, vp.SheetId);
        foreach (var si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            if (!si.IsTitleblockRevisionSchedule) Place(si.ScheduleId, si.OwnerViewId);

        var controlledCache = new Dictionary<long, List<string>>();
        var result = new List<ViewInfo>();
        foreach (var v in new FilteredElementCollector(doc).OfClass(typeof(View)).Cast<View>())
        {
            if (v.IsTemplate || Excluded.Contains(v.ViewType)) continue;
            if (v is ViewSchedule s && (s.IsTitleblockRevisionSchedule || s.IsInternalKeynoteSchedule)) continue;
            var info = new ViewInfo
            {
                Id = v.Id.Id(), UniqueId = v.UniqueId, Name = v.Name, ViewType = v.ViewType.ToString(), ViewTypeLabel = Label(v.ViewType),
                Level = v.GenLevel?.Name ?? "", TemplateId = v.ViewTemplateId.Id(), IsDependent = v.GetPrimaryViewId() != ElementId.InvalidElementId,
                Sheet = placed.TryGetValue(v.Id.Id(), out var sh) ? string.Join(", ", sh.OrderBy(x => x)) : "",
            };
            info.CanDuplicate = v.CanViewBeDuplicated(ViewDuplicateOption.Duplicate);
            foreach (var (key, bip) in PropParams)
            {
                var p = v.get_Parameter(bip);
                if (p is null) continue;
                info.Has.Add(key);
                switch (key)
                {
                    case ViewProps.ScopeBox: info.ScopeBoxId = p.AsElementId().Id(); break;
                    case ViewProps.DetailLevel: info.DetailLevel = Enum.IsDefined(typeof(ViewDetailLevel), p.AsInteger()) ? ((ViewDetailLevel)p.AsInteger()).ToString() : ""; break;
                    case ViewProps.Scale: info.Scale = p.AsInteger(); break;
                    case ViewProps.Phase: info.PhaseId = p.AsElementId().Id(); break;
                    case ViewProps.PhaseFilter: info.PhaseFilterId = p.AsElementId().Id(); break;
                    case ViewProps.Discipline: info.Discipline = Enum.IsDefined(typeof(ViewDiscipline), p.AsInteger()) ? ((ViewDiscipline)p.AsInteger()).ToString() : ""; break;
                    case ViewProps.TitleOnSheet: info.TitleOnSheet = p.AsString() ?? ""; break;
                }
            }
            foreach (var name in parameters ?? Array.Empty<string>())
            {
                var p = v.LookupParameter(name);
                if (p is null) continue;
                info.Params[name] = ParamText.Read(p);
                if (!ParamText.Editable(p)) info.ReadOnlyParams.Add(name);
            }
            if (info.TemplateId > 0)
            {
                if (!controlledCache.TryGetValue(info.TemplateId, out var c))
                    controlledCache[info.TemplateId] = c = Controlled(doc.GetElement(v.ViewTemplateId) as View);
                info.Controlled = c;
            }
            result.Add(info);
        }
        return result.OrderBy(r => r.ViewTypeLabel).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Property keys a template controls (its template parameters minus the ones marked "not controlled").</summary>
    private static List<string> Controlled(View? template)
    {
        if (template is null) return new List<string>();
        var all = new HashSet<long>(template.GetTemplateParameterIds().Select(i => i.Id()));
        foreach (var nc in template.GetNonControlledTemplateParameterIds()) all.Remove(nc.Id());
        return PropParams.Where(p => all.Contains((long)(int)p.Bip)).Select(p => p.Key).ToList();
    }

    /// <summary>
    /// Duplicates, deletes and property changes in one TransactionGroup (one Undo). Names are set in two passes
    /// (temporary unique names first) so swaps like A↔B work. Returns report rows; Item = view name.
    /// </summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<ViewChange> changes)
    {
        var report = new List<ReportRow>();
        using var group = new TransactionGroup(doc, "DocumentLink: views");
        group.Start();

        // 1. Duplicates (they get their staged name in the rename pass).
        var targets = new List<(View View, ViewChange Change)>();
        using (var t = Start(doc, "DocumentLink: duplicate views"))
        {
            foreach (var c in changes.Where(c => c.Duplicate.Length > 0 && !c.Delete))
            {
                try
                {
                    var src = doc.GetElement(c.Id.ToElementId()) as View ?? throw new InvalidOperationException("source view not found");
                    var opt = c.Duplicate switch
                    {
                        "WithDetailing" => ViewDuplicateOption.WithDetailing,
                        "AsDependent" => ViewDuplicateOption.AsDependent,
                        _ => ViewDuplicateOption.Duplicate,
                    };
                    if (!src.CanViewBeDuplicated(opt)) throw new InvalidOperationException($"this view can't be duplicated {c.Duplicate}");
                    var copy = (View)doc.GetElement(src.Duplicate(opt));
                    targets.Add((copy, c));
                    report.Add(new ReportRow(copy.Name, "duplicated", ReportResult.Ok, $"from {src.Name} ({c.Duplicate})", copy.Id.Id()));
                }
                catch (Exception ex) { report.Add(new ReportRow($"view {c.Id}", "duplicate failed", ReportResult.Error, ex.Message)); }
            }
            Commit(t, report);
        }
        foreach (var c in changes.Where(c => c.Duplicate.Length == 0 && !c.Delete))
            if (doc.GetElement(c.Id.ToElementId()) is View v) targets.Add((v, c));
            else report.Add(new ReportRow($"view {c.Id}", "skip", ReportResult.Error, "view not found"));

        // 2. Names, two passes.
        using (var t = Start(doc, "DocumentLink: rename views"))
        {
            var renames = targets.Where(x => x.Change.Values.TryGetValue(ViewProps.Name, out var n) && n != x.View.Name).ToList();
            var temp = $"DL tmp {DateTime.Now:HHmmssfff} ";
            var i = 0;
            foreach (var (v, _) in renames) { try { v.Name = temp + i++; } catch { /* reported in pass 2 */ } }
            foreach (var (v, c) in renames)
            {
                var name = c.Values[ViewProps.Name];
                try { v.Name = name; report.Add(new ReportRow(name, "renamed", ReportResult.Ok, "", v.Id.Id())); }
                catch (Exception ex) { report.Add(new ReportRow(name, "rename failed", ReportResult.Error, ex.Message, v.Id.Id())); }
            }
            Commit(t, report);
        }

        // 3. Template first (it may lock other properties), then the other properties.
        using (var t = Start(doc, "DocumentLink: view properties"))
        {
            foreach (var (v, c) in targets)
            {
                foreach (var kv in c.Values.OrderBy(kv => kv.Key == ViewProps.Template ? 0 : 1))
                {
                    if (kv.Key == ViewProps.Name) continue;
                    try { SetProperty(doc, v, kv.Key, kv.Value); report.Add(new ReportRow(v.Name, $"{kv.Key} set", ReportResult.Ok, kv.Value, v.Id.Id())); }
                    catch (Exception ex) { report.Add(new ReportRow(v.Name, $"{kv.Key} not set", ReportResult.Error, ex.Message, v.Id.Id())); }
                }
            }
            Commit(t, report);
        }

        // 4. Deletes last (a deleted view can't be the source of a duplicate any more).
        var deletes = changes.Where(c => c.Delete).ToList();
        if (deletes.Count > 0)
            using (var t = Start(doc, "DocumentLink: delete views"))
            {
                foreach (var c in deletes)
                {
                    var name = doc.GetElement(c.Id.ToElementId())?.Name ?? c.Id.ToString();
                    try { doc.Delete(c.Id.ToElementId()); report.Add(new ReportRow(name, "deleted", ReportResult.Ok, "", c.Id)); }
                    catch (Exception ex) { report.Add(new ReportRow(name, "delete failed", ReportResult.Error, ex.Message, c.Id)); }
                }
                Commit(t, report);
            }

        group.Assimilate();
        return report;
    }

    private static void SetProperty(Document doc, View v, string key, string value)
    {
        if (key.StartsWith(ViewProps.ParamPrefix, StringComparison.Ordinal))
        {
            var name = key.Substring(ViewProps.ParamPrefix.Length);
            var pp = v.LookupParameter(name) ?? throw new InvalidOperationException("this view has no such parameter");
            if (pp.IsReadOnly) throw new InvalidOperationException("controlled by the view template or read-only");
            ParamText.Set(pp, value);
            return;
        }
        if (key == ViewProps.Template)
        {
            var id = long.Parse(value).ToElementId();
            if (id != ElementId.InvalidElementId && !v.IsValidViewTemplate(id)) throw new InvalidOperationException("template does not fit this view type");
            v.ViewTemplateId = id;
            return;
        }
        var bip = PropParams.First(p => p.Key == key).Bip;
        var p = v.get_Parameter(bip) ?? throw new InvalidOperationException("this view has no such property");
        if (p.IsReadOnly) throw new InvalidOperationException("controlled by the view template or read-only");
        switch (key)
        {
            case ViewProps.ScopeBox:
            case ViewProps.Phase:
            case ViewProps.PhaseFilter:
                p.Set(long.Parse(value).ToElementId()); break;
            case ViewProps.DetailLevel: p.Set((int)(ViewDetailLevel)Enum.Parse(typeof(ViewDetailLevel), value)); break;
            case ViewProps.Discipline: p.Set((int)(ViewDiscipline)Enum.Parse(typeof(ViewDiscipline), value)); break;
            case ViewProps.Scale:
                if (!int.TryParse(value.Replace("1:", "").Trim(), out var s) || s < 1) throw new InvalidOperationException($"'{value}' is not a scale");
                v.Scale = s; break;
            case ViewProps.TitleOnSheet: p.Set(value); break;
        }
    }

    private static Transaction Start(Document doc, string name)
    {
        var t = new Transaction(doc, name);
        var o = t.GetFailureHandlingOptions();
        o.SetFailuresPreprocessor(new WarningSwallower());
        t.SetFailureHandlingOptions(o);
        t.Start();
        return t;
    }

    private static void Commit(Transaction t, List<ReportRow> report)
    {
        if (t.Commit() != TransactionStatus.Committed)
            report.Add(new ReportRow(t.GetName(), "rolled back", ReportResult.Error, "Revit rolled this step back."));
        t.Dispose();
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
