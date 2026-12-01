using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Families;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>A type with its instances in scope and their workset (Families window, Worksets tab).</summary>
public sealed class WorksetRowInfo
{
    public long TypeId { get; init; }
    public string Category { get; init; } = "";
    public string FamilyName { get; init; } = "";
    public string TypeName { get; init; } = "";
    public List<long> InstanceIds { get; init; } = new();
    /// <summary>Workset of the instances; -1 when they are on different worksets.</summary>
    public long WorksetId { get; init; } = -1;
    public int Count => InstanceIds.Count;
}

/// <summary>Worksets tab (docs/suite/40 cl. 2): read, preview rules, assign worksets, create / rename worksets. API context.</summary>
public static class WorksetService
{
    public static List<LabeledId> Worksets(Document doc) =>
        new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset)
            .Select(w => new LabeledId(w.Id.IntegerValue.ToString(), w.Name)).OrderBy(w => w.Label, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>One row per element type with instances in scope whose workset can be set (model elements on user worksets).</summary>
    public static List<WorksetRowInfo> ReadRows(UIDocument uidoc, ElementScope scope)
    {
        var doc = uidoc.Document;
        if (!doc.IsWorkshared) return new List<WorksetRowInfo>();
        IEnumerable<Element> instances = scope switch
        {
            ElementScope.ActiveView => new FilteredElementCollector(doc, doc.ActiveView.Id).WhereElementIsNotElementType(),
            ElementScope.Selection => uidoc.Selection.GetElementIds().Count == 0 ? Enumerable.Empty<Element>()
                : new FilteredElementCollector(doc, uidoc.Selection.GetElementIds()).WhereElementIsNotElementType(),
            _ => new FilteredElementCollector(doc).WhereElementIsNotElementType(),
        };
        var table = doc.GetWorksetTable();
        var groups = new Dictionary<long, List<Element>>();
        foreach (var e in instances)
        {
            if (e.Category is not { CategoryType: CategoryType.Model } || e.GetTypeId() == ElementId.InvalidElementId || e.ViewSpecific) continue;
            var p = e.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
            if (p is null || p.IsReadOnly) continue;
            if (table.GetWorkset(e.WorksetId)?.Kind != WorksetKind.UserWorkset) continue;
            var t = e.GetTypeId().Id();
            if (!groups.TryGetValue(t, out var l)) groups[t] = l = new List<Element>();
            l.Add(e);
        }
        return groups.Select(g =>
        {
            var type = doc.GetElement(g.Key.ToElementId()) as ElementType;
            var ws = g.Value.Select(e => e.WorksetId.IntegerValue).Distinct().ToList();
            return new WorksetRowInfo
            {
                TypeId = g.Key, Category = g.Value[0].Category!.Name, FamilyName = (type as FamilySymbol)?.FamilyName ?? type?.FamilyName ?? "",
                TypeName = type?.Name ?? "", InstanceIds = g.Value.Select(e => e.Id.Id()).ToList(), WorksetId = ws.Count == 1 ? ws[0] : -1,
            };
        }).OrderBy(r => r.Category).ThenBy(r => r.FamilyName, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.TypeName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Values of the parameter fields the rules use, per type: from the first instance, else from the type.</summary>
    public static Dictionary<long, Dictionary<string, string>> FieldValues(Document doc, IEnumerable<WorksetRowInfo> rows, IReadOnlyCollection<string> fields)
    {
        var result = new Dictionary<long, Dictionary<string, string>>();
        var names = fields.Where(f => f is not (WorksetRule.FamilyField or WorksetRule.TypeField)).Distinct().ToList();
        if (names.Count == 0) return result;
        foreach (var r in rows)
        {
            var e = doc.GetElement(r.InstanceIds[0].ToElementId());
            var t = doc.GetElement(r.TypeId.ToElementId());
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var n in names)
            {
                var p = e?.LookupParameter(n) ?? t?.LookupParameter(n);
                d[n] = p is null ? "" : p.StorageType == StorageType.String ? p.AsString() ?? "" : p.AsValueString() ?? "";
            }
            result[r.TypeId] = d;
        }
        return result;
    }

    /// <summary>Moves the instances to the target worksets in one transaction (one Undo). Item = "family : type".</summary>
    public static List<ReportRow> Apply(Document doc, IReadOnlyList<(WorksetRowInfo Row, long WorksetId)> moves)
    {
        var report = new List<ReportRow>();
        using var t = new Transaction(doc, "DocumentLink: worksets");
        t.Start();
        foreach (var (row, ws) in moves)
        {
            int ok = 0, failed = 0;
            string? why = null;
            foreach (var id in row.InstanceIds)
            {
                try
                {
                    var p = doc.GetElement(id.ToElementId())?.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
                    if (p is null || p.IsReadOnly) { failed++; why ??= "workset can't be changed (read-only, e.g. hosted or in a group)"; continue; }
                    if (p.AsInteger() == ws) { ok++; continue; }
                    if (p.Set((int)ws)) ok++; else { failed++; why ??= "Revit refused the workset"; }
                }
                catch (Exception ex) { failed++; why ??= ex.Message; }
            }
            var label = $"{row.FamilyName} : {row.TypeName}";
            report.Add(new ReportRow(label, "workset set", failed == 0 ? ReportResult.Ok : ok == 0 ? ReportResult.Error : ReportResult.Warning,
                failed == 0 ? $"{ok} instances" : $"{ok} moved, {failed} not: {why}", row.TypeId));
        }
        if (t.Commit() != TransactionStatus.Committed) report.Add(new ReportRow("Worksets", "rolled back", ReportResult.Error, "Revit rolled this step back."));
        return report;
    }

    /// <summary>Creates a user workset (own transaction); returns its id.</summary>
    public static long Create(Document doc, string name)
    {
        if (!WorksetTable.IsWorksetNameUnique(doc, name)) throw new InvalidOperationException($"A workset named '{name}' exists.");
        using var t = new Transaction(doc, "DocumentLink: new workset");
        t.Start();
        var ws = Workset.Create(doc, name);
        t.Commit();
        return ws.Id.IntegerValue;
    }

    public static void Rename(Document doc, long worksetId, string name)
    {
        if (!WorksetTable.IsWorksetNameUnique(doc, name)) throw new InvalidOperationException($"A workset named '{name}' exists.");
        using var t = new Transaction(doc, "DocumentLink: rename workset");
        t.Start();
        WorksetTable.RenameWorkset(doc, new WorksetId((int)worksetId), name);
        t.Commit();
    }
}
