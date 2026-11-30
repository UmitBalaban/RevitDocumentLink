using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Sheets tab (docs/suite/10 cl. 1): read sheets, create/duplicate/rename/delete in one Undo, print sets. API context.</summary>
public static class SheetService
{
    /// <summary>New sheets per transaction (see Apply).</summary>
    private const int CreateChunk = 8;

    /// <summary>Parameters shown as fixed columns or handled elsewhere; not offered as extra columns.</summary>
    private static readonly HashSet<BuiltInParameter> Fixed = new()
    {
        BuiltInParameter.SHEET_NUMBER, BuiltInParameter.SHEET_NAME, BuiltInParameter.VIEW_NAME,
        BuiltInParameter.ELEM_FAMILY_PARAM, BuiltInParameter.ELEM_TYPE_PARAM, BuiltInParameter.ELEM_FAMILY_AND_TYPE_PARAM,
        BuiltInParameter.ELEM_CATEGORY_PARAM, BuiltInParameter.ELEM_CATEGORY_PARAM_MT, BuiltInParameter.SYMBOL_ID_PARAM,
    };

    public static SheetLookups Lookups(Document doc)
    {
        var tbs = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType()
            .Cast<FamilySymbol>().Select(s => new LabeledId(s.Id.Id().ToString(), $"{s.FamilyName} : {s.Name}"))
            .OrderBy(t => t.Label, StringComparer.CurrentCultureIgnoreCase).ToList();
        tbs.Insert(0, new LabeledId("-1", "<None>"));
        var prints = new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>()
            .Select(s => new NamedSet
            {
                Name = s.Name, Kind = NamedSet.SheetKind,
                UniqueIds = s.Views.Cast<View>().OfType<ViewSheet>().Select(v => v.UniqueId).ToList(),
            }).OrderBy(s => s.Name).ToList();
        var names = new SortedSet<string>(StringComparer.CurrentCultureIgnoreCase);
        foreach (var sheet in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Take(50))
            foreach (Parameter p in sheet.Parameters)
                if (!(p.Definition is InternalDefinition d && Fixed.Contains(d.BuiltInParameter))) names.Add(p.Definition.Name);
        return new SheetLookups { TitleBlocks = tbs, PrintSets = prints, Parameters = names.ToList() };
    }

    /// <summary>All sheets and placeholders with the given extra parameter columns.</summary>
    public static List<SheetInfo> ReadSheets(Document doc, IReadOnlyCollection<string> parameters)
    {
        var titleBlocks = new Dictionary<long, FamilyInstance>();
        foreach (var tb in new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>())
            if (!titleBlocks.ContainsKey(tb.OwnerViewId.Id())) titleBlocks[tb.OwnerViewId.Id()] = tb;
        var views = new Dictionary<long, SheetInfo>();
        var result = new List<SheetInfo>();
        foreach (var s in new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>())
        {
            var info = new SheetInfo
            {
                Id = s.Id.Id(), UniqueId = s.UniqueId, Number = s.SheetNumber, Name = s.Name, IsPlaceholder = s.IsPlaceholder,
                Revisions = string.Join(", ", s.GetAllRevisionIds().Select(id => doc.GetElement(id) as Revision).Where(r => r is not null)
                    .Select(r => s.GetRevisionNumberOnSheet(r!.Id) is { Length: > 0 } n ? n : r!.SequenceNumber.ToString())),
            };
            if (titleBlocks.TryGetValue(info.Id, out var tb)) { info.TitleBlockTypeId = tb.Symbol.Id.Id(); info.TitleBlock = $"{tb.Symbol.FamilyName} : {tb.Symbol.Name}"; }
            foreach (var name in parameters)
            {
                var p = s.LookupParameter(name);
                if (p is null) continue;
                info.Params[name] = Text(p);
                if (p.IsReadOnly) info.ReadOnly.Add(name);
            }
            views[info.Id] = info;
            result.Add(info);
        }
        foreach (var vp in new FilteredElementCollector(doc).OfClass(typeof(Viewport)).Cast<Viewport>())
            if (views.TryGetValue(vp.SheetId.Id(), out var info) && doc.GetElement(vp.ViewId) is View v)
            {
                info.Views.Add(v.Name);
                if (v.ViewType != ViewType.Legend) info.PlacedViews.Add(v.Name);
            }
        foreach (var si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
            if (!si.IsTitleblockRevisionSchedule && views.TryGetValue(si.OwnerViewId.Id(), out var info) && doc.GetElement(si.ScheduleId) is View v)
                info.Views.Add(v.Name);
        return result.OrderBy(r => r.Number, NaturalComparer.Instance).ToList();
    }

    /// <summary>Writable sheet parameters with a value (number, name, family/type excluded), to carry over to another sheet.</summary>
    private static List<(Definition Def, StorageType Type, object? Value)> Values(ViewSheet s)
    {
        var list = new List<(Definition, StorageType, object?)>();
        foreach (Parameter p in s.Parameters)
        {
            if (p.IsReadOnly || !p.HasValue || p.Definition is InternalDefinition d && Fixed.Contains(d.BuiltInParameter)) continue;
            object? v = p.StorageType switch
            {
                StorageType.String => p.AsString() is { Length: > 0 } str ? str : null,
                StorageType.Integer => p.AsInteger(),
                StorageType.Double => p.AsDouble(),
                StorageType.ElementId => p.AsElementId() is { } id && id != ElementId.InvalidElementId ? id : null,
                _ => null,
            };
            if (v is not null) list.Add((p.Definition, p.StorageType, v));
        }
        return list;
    }

    private static string Text(Parameter p) => p.StorageType switch
    {
        StorageType.String => p.AsString() ?? "",
        StorageType.None => "",
        _ => p.AsValueString() ?? "",
    };

    /// <summary>
    /// Creates (empty / from template / duplicate), renumbers (two passes so swaps work), renames, changes title blocks,
    /// writes parameters and deletes, all in one TransactionGroup (one Undo). Item = sheet number.
    /// </summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<SheetChange> changes)
    {
        var report = new List<ReportRow>();
        using var group = new TransactionGroup(doc, "DocumentLink: sheets");
        group.Start();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var laps = new List<string>();
        void Lap(string step) { laps.Add($"{step} {watch.Elapsed.TotalSeconds:0.0} s"); watch.Restart(); }
        var targets = new List<(ViewSheet Sheet, SheetChange Change)>();

        // 1. New sheets.
        var creates = changes.Where(c => c.Create && !c.Delete).ToList();
        // Converting placeholders: free their numbers first (the new sheets take them), keep their parameter values.
        var converts = new Dictionary<long, (string Number, List<(Definition Def, StorageType Type, object? Value)> Values)>();
        var toConvert = creates.Where(c => c.ReplacesPlaceholder > 0).ToList();
        if (toConvert.Count > 0)
            using (var t = Start(doc, "DocumentLink: prepare placeholders"))
            {
                var tmp = $"DL ph {DateTime.Now:HHmmssfff} ";
                var k = 0;
                foreach (var c in toConvert)
                {
                    if (doc.GetElement(c.ReplacesPlaceholder.ToElementId()) is not ViewSheet ph || !ph.IsPlaceholder)
                    { report.Add(new ReportRow($"placeholder {c.ReplacesPlaceholder}", "skip", ReportResult.Error, "placeholder not found")); continue; }
                    converts[c.ReplacesPlaceholder] = (ph.SheetNumber, Values(ph));
                    ph.SheetNumber = tmp + k++;
                }
                Commit(t, report);
            }
        if (creates.Count > 0)
        {
            // Template sheets are read before anything changes; reading after changes makes Revit regenerate.
            var layouts = new Dictionary<long, Layout>();
            foreach (var id in creates.Where(c => c.Id > 0).Select(c => c.Id).Distinct())
                if (doc.GetElement(id.ToElementId()) is ViewSheet s) layouts[id] = Layout.Read(doc, s);
            // Small transactions: committing many "with detailing" copies at once grows much faster than linearly
            // (Revit 2025: 50 copies 4 s, 150 copies 45 s). Still one Undo through the group.
            for (var i = 0; i < creates.Count; i += CreateChunk)
                using (var t = Start(doc, "DocumentLink: create sheets"))
                {
                    CreateSheets(doc, creates.Skip(i).Take(CreateChunk).ToList(), layouts, targets, report);
                    Commit(t, report);
                }
            Lap("create");
        }
        foreach (var c in changes.Where(c => !c.Create && !c.Delete))
            if (doc.GetElement(c.Id.ToElementId()) is ViewSheet s) targets.Add((s, c));
            else report.Add(new ReportRow($"sheet {c.Id}", "skip", ReportResult.Error, "sheet not found"));

        // 2. Numbers in two passes (temporary unique numbers first), then names.
        using (var t = Start(doc, "DocumentLink: sheet numbers and names"))
        {
            var renumber = targets.Where(x => x.Change.Values.TryGetValue(SheetProps.Number, out var n) && n != x.Sheet.SheetNumber).ToList();
            var temp = $"DL tmp {DateTime.Now:HHmmssfff} ";
            var i = 0;
            foreach (var (s, _) in renumber) { try { s.SheetNumber = temp + i++; } catch { /* reported below */ } }
            foreach (var (s, c) in renumber)
            {
                var number = c.Values[SheetProps.Number];
                try { s.SheetNumber = number; if (!c.Create) report.Add(new ReportRow(number, "renumbered", ReportResult.Ok, "", s.Id.Id())); }
                catch (Exception ex) { report.Add(new ReportRow(number, "number not set", ReportResult.Error, ex.Message, s.Id.Id())); }
            }
            foreach (var (s, c) in targets)
            {
                if (!c.Values.TryGetValue(SheetProps.Name, out var name) || name == s.Name) continue;
                try { s.Name = name; if (!c.Create) report.Add(new ReportRow(s.SheetNumber, "renamed", ReportResult.Ok, name, s.Id.Id())); }
                catch (Exception ex) { report.Add(new ReportRow(s.SheetNumber, "name not set", ReportResult.Error, ex.Message, s.Id.Id())); }
            }
            Commit(t, report); Lap("numbers and names");
        }

        // 3. Title blocks of existing sheets and parameter values.
        using (var t = Start(doc, "DocumentLink: sheet parameters"))
        {
            foreach (var (s, c) in targets)
                foreach (var kv in c.Values)
                {
                    if (kv.Key is SheetProps.Number or SheetProps.Name || kv.Key == SheetProps.TitleBlock && c.Create) continue;
                    try
                    {
                        if (kv.Key == SheetProps.TitleBlock) SetTitleBlock(doc, s, long.Parse(kv.Value).ToElementId());
                        else SetParam(s, kv.Key, kv.Value);
                        report.Add(new ReportRow(s.SheetNumber, kv.Key == SheetProps.TitleBlock ? "title block set" : $"{kv.Key} set", ReportResult.Ok, kv.Value, s.Id.Id()));
                    }
                    catch (Exception ex) { report.Add(new ReportRow(s.SheetNumber, $"{kv.Key} not set", ReportResult.Error, ex.Message, s.Id.Id())); }
                }
            Commit(t, report); Lap("parameters");
        }

        // 3b. Converted placeholders: their other parameter values move to the new sheet, then they are deleted
        // (or get their number back when the new sheet could not be created).
        if (converts.Count > 0)
            using (var t = Start(doc, "DocumentLink: convert placeholders"))
            {
                foreach (var c in toConvert.Where(c => converts.ContainsKey(c.ReplacesPlaceholder)))
                {
                    var (number, values) = converts[c.ReplacesPlaceholder];
                    var made = targets.FirstOrDefault(x => x.Change == c).Sheet;
                    try
                    {
                        if (made is null) { ((ViewSheet)doc.GetElement(c.ReplacesPlaceholder.ToElementId())).SheetNumber = number; continue; }
                        foreach (var (def, type, value) in values)
                        {
                            if (c.Values.ContainsKey(def.Name) || value is null) continue;
                            var q = made.get_Parameter(def);
                            if (q is null || q.IsReadOnly) continue;
                            try
                            {
                                switch (type)
                                {
                                    case StorageType.String: q.Set((string)value); break;
                                    case StorageType.Integer: q.Set((int)value); break;
                                    case StorageType.Double: q.Set((double)value); break;
                                    case StorageType.ElementId: q.Set((ElementId)value); break;
                                }
                            }
                            catch { /* not allowed on the sheet: skip */ }
                        }
                        doc.Delete(c.ReplacesPlaceholder.ToElementId());
                        report.Add(new ReportRow(made.SheetNumber, "placeholder converted", ReportResult.Ok, "", made.Id.Id()));
                    }
                    catch (Exception ex) { report.Add(new ReportRow(number, "placeholder not converted", ReportResult.Error, ex.Message, c.ReplacesPlaceholder)); }
                }
                Commit(t, report); Lap("convert");
            }

        // 4. Deletes.
        var deletes = changes.Where(c => c.Delete && !c.Create).ToList();
        if (deletes.Count > 0)
            using (var t = Start(doc, "DocumentLink: delete sheets"))
            {
                foreach (var c in deletes)
                {
                    var number = (doc.GetElement(c.Id.ToElementId()) as ViewSheet)?.SheetNumber ?? c.Id.ToString();
                    try { doc.Delete(c.Id.ToElementId()); report.Add(new ReportRow(number, "deleted", ReportResult.Ok, "", c.Id)); }
                    catch (Exception ex) { report.Add(new ReportRow(number, "delete failed", ReportResult.Error, ex.Message, c.Id)); }
                }
                Commit(t, report); Lap("delete");
            }

        group.Assimilate();
        Lap("undo group");
        report.Add(new ReportRow("Timing", "apply", ReportResult.Ok, string.Join(" · ", laps)));
        return report;
    }

    internal static FamilyInstance? TitleBlockOf(Document doc, ViewSheet sheet) =>
        new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>().FirstOrDefault(e => e.OwnerViewId == sheet.Id); // not view-scoped: that would regenerate

    /// <summary>What a template / source sheet carries, read once before anything is changed (reading after changes regenerates).</summary>
    internal sealed class Layout
    {
        public required ViewSheet Sheet { get; init; }
        public ElementId TitleBlockType { get; init; } = ElementId.InvalidElementId;
        public List<(View View, XYZ Center, ElementId TypeId, ViewportRotation Rotation, XYZ LabelOffset)> Viewports { get; } = new();
        public List<(ElementId Schedule, XYZ Point, ViewportRotation Rotation)> Schedules { get; } = new();
        public List<(Definition Def, StorageType Type, object? Value)> TitleBlockValues { get; } = new();
        public ICollection<ElementId> Revisions { get; init; } = new List<ElementId>();

        public static Layout Read(Document doc, ViewSheet s)
        {
            var tb = TitleBlockOf(doc, s);
            var l = new Layout { Sheet = s, TitleBlockType = tb?.Symbol.Id ?? ElementId.InvalidElementId, Revisions = s.GetAdditionalRevisionIds() };
            foreach (var id in s.GetAllViewports())
                if (doc.GetElement(id) is Viewport vp && doc.GetElement(vp.ViewId) is View v)
                    l.Viewports.Add((v, vp.GetBoxCenter(), vp.GetTypeId(), vp.Rotation, vp.LabelOffset));
            foreach (var si in new FilteredElementCollector(doc).OfClass(typeof(ScheduleSheetInstance)).Cast<ScheduleSheetInstance>())
                if (si.OwnerViewId == s.Id && !si.IsTitleblockRevisionSchedule) l.Schedules.Add((si.ScheduleId, si.Point, si.Rotation));
            if (tb is not null)
                foreach (Parameter p in tb.Parameters)
                {
                    if (p.IsReadOnly || p.Definition is InternalDefinition { BuiltInParameter: not BuiltInParameter.INVALID }) continue;
                    l.TitleBlockValues.Add((p.Definition, p.StorageType, p.StorageType switch
                    {
                        StorageType.String => p.AsString() ?? "",
                        StorageType.Integer => p.AsInteger(),
                        StorageType.Double => p.AsDouble(),
                        StorageType.ElementId => p.AsElementId(),
                        _ => null,
                    }));
                }
            return l;
        }
    }

    /// <summary>
    /// Creates the new sheets in three batches (sheets + view copies, then viewports, then viewport/schedule/title block
    /// details) so Revit regenerates as rarely as possible. One transaction.
    /// </summary>
    private static void CreateSheets(Document doc, List<SheetChange> creates, Dictionary<long, Layout> layouts, List<(ViewSheet Sheet, SheetChange Change)> targets, List<ReportRow> report)
    {

        var placements = new List<(ViewSheet Sheet, string Label, ElementId ViewId, int Index, Layout Layout)>();
        var made = new List<(ViewSheet Sheet, string Label, SheetChange Change, Layout? Layout)>();
        foreach (var c in creates)
        {
            var label = c.Values.TryGetValue(SheetProps.Number, out var n) ? n : "new sheet";
            try
            {
                Layout? l = null;
                if (c.Id > 0 && !layouts.TryGetValue(c.Id, out l)) throw new InvalidOperationException("template sheet not found");
                var tbType = c.Values.TryGetValue(SheetProps.TitleBlock, out var tbText) ? long.Parse(tbText).ToElementId() : l?.TitleBlockType ?? ElementId.InvalidElementId;
                var sheet = c.Placeholder ? ViewSheet.CreatePlaceholder(doc) : ViewSheet.Create(doc, tbType);
                if (l is not null && !c.Placeholder)
                {
                    var dup = c.Options.Views switch
                    {
                        ViewCopy.WithDetailing => ViewDuplicateOption.WithDetailing,
                        ViewCopy.AsDependent => ViewDuplicateOption.AsDependent,
                        _ => ViewDuplicateOption.Duplicate,
                    };
                    for (var i = 0; i < l.Viewports.Count; i++)
                    {
                        var v = l.Viewports[i].View;
                        if (v.ViewType == ViewType.Legend) { if (c.Options.KeepLegends) placements.Add((sheet, label, v.Id, i, l)); continue; }
                        if (c.Options.Views == ViewCopy.None) continue;
                        if (!v.CanViewBeDuplicated(dup)) { report.Add(new ReportRow(label, "view skipped", ReportResult.Warning, $"{v.Name} can't be duplicated this way")); continue; }
                        try { placements.Add((sheet, label, v.Duplicate(dup), i, l)); }
                        catch (Exception ex) { report.Add(new ReportRow(label, "view not copied", ReportResult.Warning, $"{v.Name}: {ex.Message}")); }
                    }
                    if (c.Options.CopyRevisions && l.Revisions.Count > 0) sheet.SetAdditionalRevisionIds(l.Revisions);
                }
                made.Add((sheet, label, c, l));
                targets.Add((sheet, c));
                report.Add(new ReportRow(label, "created", ReportResult.Ok, l is null ? "empty sheet" : $"from {l.Sheet.SheetNumber}", sheet.Id.Id()));
            }
            catch (Exception ex) { report.Add(new ReportRow(label, "create failed", ReportResult.Error, ex.Message)); }
        }

        var created = new List<(Viewport Vp, int Index, Layout Layout, string Label)>();
        foreach (var p in placements)
        {
            try
            {
                var vp = Viewport.Create(doc, p.Sheet.Id, p.ViewId, p.Layout.Viewports[p.Index].Center);
                if (vp is null) report.Add(new ReportRow(p.Label, "view not placed", ReportResult.Warning, p.Layout.Viewports[p.Index].View.Name));
                else created.Add((vp, p.Index, p.Layout, p.Label));
            }
            catch (Exception ex) { report.Add(new ReportRow(p.Label, "view not placed", ReportResult.Warning, $"{p.Layout.Viewports[p.Index].View.Name}: {ex.Message}")); }
        }
        foreach (var (vp, i, l, label) in created)
        {
            var src = l.Viewports[i];
            try
            {
                var moved = false;
                if (vp.GetTypeId() != src.TypeId) { vp.ChangeTypeId(src.TypeId); moved = true; }
                if (src.Rotation != ViewportRotation.None) { vp.Rotation = src.Rotation; moved = true; }
                if (moved) vp.SetBoxCenter(src.Center); // the type or rotation can shift the box
                vp.LabelOffset = src.LabelOffset;
            }
            catch (Exception ex) { report.Add(new ReportRow(label, "viewport details not copied", ReportResult.Warning, $"{src.View.Name}: {ex.Message}")); }
        }

        Dictionary<long, FamilyInstance>? newTitleBlocks = null;
        foreach (var (sheet, label, c, l) in made)
        {
            if (l is null) continue;
            if (c.Options.KeepSchedules)
                foreach (var (schedule, point, rotation) in l.Schedules)
                {
                    try
                    {
                        var si = ScheduleSheetInstance.Create(doc, sheet.Id, schedule, point);
                        if (rotation != ViewportRotation.None) si.Rotation = rotation;
                    }
                    catch (Exception ex) { report.Add(new ReportRow(label, "schedule not placed", ReportResult.Warning, ex.Message)); }
                }
            if (!c.Options.CopyTitleBlockValues || l.TitleBlockValues.Count == 0) continue;
            newTitleBlocks ??= new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsNotElementType().OfType<FamilyInstance>()
                .GroupBy(e => e.OwnerViewId.Id()).ToDictionary(g => g.Key, g => g.First());
            if (!newTitleBlocks.TryGetValue(sheet.Id.Id(), out var tb) || tb.Symbol.Id != l.TitleBlockType) continue;
            foreach (var (def, type, value) in l.TitleBlockValues)
            {
                var q = tb.get_Parameter(def);
                if (q is null || q.IsReadOnly || value is null) continue;
                try
                {
                    switch (type)
                    {
                        case StorageType.String: q.Set((string)value); break;
                        case StorageType.Integer: q.Set((int)value); break;
                        case StorageType.Double: q.Set((double)value); break;
                        case StorageType.ElementId: q.Set((ElementId)value); break;
                    }
                }
                catch { /* value not allowed on the copy: keep the default */ }
            }
        }
    }

    private static void SetTitleBlock(Document doc, ViewSheet sheet, ElementId typeId)
    {
        var tb = TitleBlockOf(doc, sheet);
        if (typeId == ElementId.InvalidElementId) { if (tb is not null) doc.Delete(tb.Id); return; }
        if (tb is not null) { tb.ChangeTypeId(typeId); return; }
        var symbol = doc.GetElement(typeId) as FamilySymbol ?? throw new InvalidOperationException("title block type not found");
        if (!symbol.IsActive) symbol.Activate();
        doc.Create.NewFamilyInstance(XYZ.Zero, symbol, sheet);
    }

    private static void SetParam(ViewSheet s, string name, string value)
    {
        var p = s.LookupParameter(name) ?? throw new InvalidOperationException("the sheet has no such parameter");
        if (p.IsReadOnly) throw new InvalidOperationException("read-only");
        var ok = p.StorageType switch
        {
            StorageType.String => p.Set(value),
            StorageType.Integer when p.Definition.GetDataType() == SpecTypeId.Boolean.YesNo =>
                p.Set(value.Trim().ToLowerInvariant() is "yes" or "1" or "true" ? 1 : 0),
            StorageType.Integer or StorageType.Double => value.Length == 0 ? false : p.SetValueString(value),
            _ => throw new InvalidOperationException("this parameter type can't be set from text"),
        };
        if (!ok) throw new InvalidOperationException($"'{value}' is not a valid value");
    }

    /// <summary>Creates or updates a Revit print set (ViewSheetSet) with the given sheets. Own transaction.</summary>
    public static void SavePrintSet(Document doc, string name, IEnumerable<long> sheetIds)
    {
        var set = new ViewSet();
        foreach (var id in sheetIds) if (doc.GetElement(id.ToElementId()) is ViewSheet s) set.Insert(s);
        using var t = new Transaction(doc, "DocumentLink: print set");
        t.Start();
        var pm = doc.PrintManager;
        pm.PrintRange = PrintRange.Select;
        var vss = pm.ViewSheetSetting;
        var existing = new FilteredElementCollector(doc).OfClass(typeof(ViewSheetSet)).Cast<ViewSheetSet>().FirstOrDefault(v => v.Name == name);
        if (existing is not null)
        {
            vss.CurrentViewSheetSet = existing;
            vss.CurrentViewSheetSet.Views = set;
            vss.Save();
        }
        else
        {
            vss.CurrentViewSheetSet.Views = set;
            vss.SaveAs(name);
        }
        t.Commit();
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
