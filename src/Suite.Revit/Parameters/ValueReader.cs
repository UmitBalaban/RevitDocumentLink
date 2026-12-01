using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Reads Revit values into Excel-ready values and builds SheetData. API context.</summary>
public static class ValueReader
{
    /// <summary>Fixed columns followed by the selected parameters, in the user's order.</summary>
    public static List<ParamInfo> Columns(ExportRequest req, IReadOnlyDictionary<string, ParamInfo> infoByKey) =>
        ParamKey.Fixed.Take(1).Concat(req.IncludeLinks ? new[] { ParamKey.Source } : Array.Empty<ParamKey>()).Concat(ParamKey.Fixed.Skip(1)).Select(FixedInfo)
            .Concat(req.Parameters.Where(k => !req.ByType || k.Scope == ParamScope.Type).Select(k => infoByKey.TryGetValue(k.ToString(), out var i) ? i : Unknown(k)))
            .ToList();

    /// <summary>Splits the (already sorted) elements into worksheets: one per category, or one "Data" sheet.</summary>
    public static List<(string Name, List<long> Ids)> PlanSheets(IEnumerable<Element> elements, bool singleSheet, Document? host = null) =>
        elements.GroupBy(e => singleSheet ? "Data" : e.Category?.Name ?? "Other")
            .Select(g => (g.Key, g.Select(e => host is null ? e.Id.Id() : ElementSource.RefOf(host, e)).ToList()))
            .ToList();

    /// <summary>Reads one batch of rows. Called repeatedly so the window can show progress and cancel between batches.</summary>
    public static List<RowData> ReadRows(Document doc, IEnumerable<long> ids, IReadOnlyList<ParamInfo> columns)
    {
        var rows = new List<RowData>();
        var links = ElementSource.Links(doc);
        foreach (var id in ids)
        {
            var e = ElementSource.Resolve(doc, id, links);
            if (e is null) continue; // deleted since the export started
            var linked = e.Document.IsLinked;
            var values = new object?[columns.Count];
            var kinds = new CellKind[columns.Count];
            for (int c = 0; c < columns.Count; c++)
            {
                (values[c], kinds[c]) = Read(e, columns[c].Key);
                if (linked) kinds[c] = CellKind.Linked;
            }
            var uid = linked ? LinkedRows.Uid(ElementSource.LinkName(e.Document), e.UniqueId) : e.UniqueId;
            rows.Add(new RowData { UniqueId = uid, ElementId = e.Id.Id(), Values = values, Kinds = kinds });
        }
        return rows;
    }

    public static (object? value, CellKind kind) Read(Element e, ParamKey key)
    {
        if (key.Origin == ParamOrigin.Pseudo)
        {
            return key.Id switch
            {
                "ID" => (e.Id.Id(), CellKind.ReadOnly),
                "CAT" => (e.Category?.Name ?? "", CellKind.ReadOnly),
                "FAM" => (ElementSource.FamilyName(e), CellKind.ReadOnly),
                "TYPE" => (ElementSource.TypeName(e), e.GetTypeId() == ElementId.InvalidElementId ? CellKind.ReadOnly : CellKind.Editable),
                "SRC" => (e.Document.IsLinked ? ElementSource.LinkName(e.Document) : "", CellKind.ReadOnly),
                _ => (null, CellKind.Missing),
            };
        }

        var p = ParamResolver.Find(e, key);
        if (p is null) return (null, CellKind.Missing);

        var kind = ParamResolver.IsReadOnly(p) ? CellKind.ReadOnly
            : key.Scope == ParamScope.Type ? CellKind.Type
            : CellKind.Editable;
        if (e.Document.IsLinked) kind = CellKind.Linked;
        if (kind == CellKind.Editable && e.GroupId != ElementId.InvalidElementId && (p.Definition as InternalDefinition)?.VariesAcrossGroups != true)
            kind = CellKind.ReadOnly;

        return (ToExcel(p, e.Document), kind);
    }

    /// <summary>
    /// Converts a parameter value to what the Properties palette shows (docs/08_VALUE_RULES.md):
    /// names instead of ids, labels instead of enum integers, numbers in project display units.
    /// </summary>
    public static object? ToExcel(Parameter p, Document doc)
    {
        if (!p.HasValue && p.StorageType != StorageType.ElementId) return null;
        var dataType = p.Definition.GetDataType();
        var bip = (p.Definition as InternalDefinition)?.BuiltInParameter ?? BuiltInParameter.INVALID;
        switch (p.StorageType)
        {
            case StorageType.String:
                return (p.AsString() ?? "").Replace("\r\n", "\n");

            case StorageType.Integer:
                if (dataType == SpecTypeId.Boolean.YesNo) return p.AsInteger() == 1 ? "Yes" : "No";
                if (bip == BuiltInParameter.ELEM_PARTITION_PARAM) return RevitNames.Workset(doc, p.AsInteger());
                if (dataType == SpecTypeId.Int.Integer) return (long)p.AsInteger();
                // enum-like integers (Location Line, Function, Shape…): export the label Revit shows
                var label = p.AsValueString();
                return string.IsNullOrEmpty(label) ? p.AsInteger() : label;

            case StorageType.Double:
                var raw = p.AsDouble();
                if (dataType is not null && !dataType.Empty() && UnitUtils.IsMeasurableSpec(dataType))
                {
                    var unit = doc.GetUnits().GetFormatOptions(dataType).GetUnitTypeId();
                    return UnitUtils.ConvertFromInternalUnits(raw, unit);
                }
                return raw;

            case StorageType.ElementId:
                return RevitNames.Of(doc, p.AsElementId(), p);

            default:
                return p.AsValueString();
        }
    }

    private const int MaxListValues = 2000;

    /// <summary>Dropdown lists for Yes/No, Level, Workset, Phase, Material and other element references.</summary>
    public static void AddLists(Document doc, SheetData sheet)
    {
        for (int c = 0; c < sheet.Columns.Count; c++)
        {
            var info = sheet.Columns[c];
            if (info.Origin == ParamOrigin.Pseudo) continue;
            // read-only everywhere → nothing to choose
            if (sheet.Rows.All(r => r.Kinds[c] is CellKind.ReadOnly or CellKind.Missing or CellKind.Linked)) continue;

            if (info.DataType.ContainsIgnoreCase("Yes/No"))
                sheet.Lists[c] = new() { "Yes", "No" };
            else if (Enum.TryParse<BuiltInParameter>(info.Key.Id, out var bip) && RevitNames.IsLevelParam(bip))
                sheet.Lists[c] = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>()
                    .OrderBy(l => l.Elevation).Select(l => l.Name).ToList();
            else if (info.Key.Id == "ELEM_PARTITION_PARAM" && doc.IsWorkshared)
                sheet.Lists[c] = new FilteredWorksetCollector(doc).OfKind(WorksetKind.UserWorkset).Select(w => w.Name).OrderBy(n => n).ToList();
            else if (info.Key.Id is "PHASE_CREATED" or "PHASE_DEMOLISHED")
                sheet.Lists[c] = doc.Phases.Cast<Phase>().Select(p => p.Name).ToList();
            else if (info.StorageType == nameof(StorageType.ElementId) && ReferenceList(doc, sheet, c) is { Count: > 0 } refs)
                sheet.Lists[c] = refs;
            // TODO(M3): integer enum labels and key-schedule values have no API list of valid values yet.
        }
    }

    /// <summary>Names of the valid targets of an ElementId parameter, taken from a sample element that has it.</summary>
    private static List<string>? ReferenceList(Document doc, SheetData sheet, int col)
    {
        var key = sheet.Columns[col].Key;
        foreach (var row in sheet.Rows)
        {
            if (row.Kinds[col] is not (CellKind.Editable or CellKind.Type)) continue;
            var e = doc.GetElement(row.ElementId.ToElementId());
            var p = e is null ? null : ParamResolver.Find(e, key);
            if (p is null || p.StorageType != StorageType.ElementId) continue;
            // with an empty value the target kind is unknown (RevitNames.Candidates would guess Level)
            if (!RevitNames.IsMaterial(p) && doc.GetElement(p.AsElementId()) is null) continue;

            var names = RevitNames.Candidates(doc, p).Select(x => RevitNames.Of(doc, x.Id, p))
                .Where(n => n.Length > 0).Distinct().OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();
            if (names.Count == 0 || names.Count > MaxListValues) return null;
            names.Insert(0, RevitNames.IsMaterial(p) ? RevitNames.ByCategory : RevitNames.None);
            return names;
        }
        return null;
    }

    private static ParamInfo FixedInfo(ParamKey k) => new()
    {
        Key = k,
        Name = k.Id switch { "ID" => "Element Id", "SRC" => "Source", "CAT" => "Category", "FAM" => "Family", _ => "Type" },
        IsReadOnly = k.Id != "TYPE",
        DataType = "Text",
        StorageType = "Custom Parameter",
    };

    private static ParamInfo Unknown(ParamKey k) => new() { Key = k, Name = k.Id, IsReadOnly = true };
}
