using System.Globalization;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;
using DocumentLink.Core.Revit;

namespace DocumentLink.Core;

/// <summary>Compares sheets read from Excel with the current model and produces CellChanges (01 §6.3). API context.</summary>
public static class DiffEngine
{
    public static List<CellChange> Diff(Document doc, IEnumerable<SheetData> sheets, CultureInfo culture)
    {
        var changes = new List<CellChange>();
        var typeCells = new List<TypeCell>();

        foreach (var sheet in sheets)
        {
            var linkedRows = sheet.Rows.Where(r => LinkedRows.Is(r.UniqueId)).ToList();
            if (linkedRows.Count > 0)
                changes.Add(Make(sheet, linkedRows[0], null, sheet.Columns[0], CellKind.Linked, "", "",
                    ChangeStatus.Error, $"{linkedRows.Count} rows from linked models are not imported (read-only)"));
            foreach (var row in sheet.Rows)
            {
                if (LinkedRows.Is(row.UniqueId)) continue; // linked-model rows are for reference only (01 cl. 6.3), reported once per sheet above
                var e = string.IsNullOrEmpty(row.UniqueId) ? null : doc.GetElement(row.UniqueId);
                var matchedById = false;
                if (e is null && string.IsNullOrEmpty(row.UniqueId) && row.ElementId > 0)
                {
                    e = doc.GetElement(row.ElementId.ToElementId());
                    matchedById = e is not null;
                }
                if (e is null)
                {
                    // No UniqueId and no Element Id: a new row (creates a room / space on Rooms / Spaces sheets).
                    if (string.IsNullOrEmpty(row.UniqueId) && row.ElementId <= 0)
                    {
                        changes.AddRange(SpatialCreate.Plan(doc, sheet, row, sheet.Rows.IndexOf(row), culture));
                        continue;
                    }
                    changes.Add(Make(sheet, row, null, sheet.Columns[0], CellKind.ReadOnly, "", row.ElementId.ToString(),
                        ChangeStatus.Error, "element not found in this model"));
                    continue;
                }

                for (int c = 0; c < sheet.Columns.Count; c++)
                {
                    var col = sheet.Columns[c];
                    if (col.Key.Origin == ParamOrigin.Pseudo && col.Key.Id != "TYPE") continue;

                    var newRaw = row.Values[c];
                    var newText = Format(newRaw, culture);
                    var (current, kind) = ValueReader.Read(e, col.Key);
                    if (col.Key.Scope == ParamScope.Type && kind == CellKind.Type)
                        typeCells.Add(new TypeCell(col.Key.ToString(), ParamResolver.TypeOf(e)?.Id.Id() ?? -1, newText));

                    var oldText = Format(current, culture);
                    if (Same(oldText, newText, current, newRaw)) continue;

                    var (status, reason) = Classify(e, col, kind, oldText, newText, newRaw, culture);
                    if (status == ChangeStatus.WillApply && matchedById)
                        (status, reason) = (ChangeStatus.Warning, "matched by Element Id (UniqueId cell is empty)");
                    changes.Add(Make(sheet, row, e, col, kind, oldText, newText, status, reason, newRaw));
                }
            }
        }

        return ChangeRules.ApplyTypeRule(changes, typeCells);
    }

    private static (ChangeStatus, string) Classify(Element e, ParamInfo col, CellKind kind, string oldText, string newText,
        object? newRaw, CultureInfo culture)
    {
        switch (kind)
        {
            case CellKind.Missing:
                return (ChangeStatus.Error, "parameter does not exist for this element");
            case CellKind.Linked:
                return (ChangeStatus.Error, "element is in a linked model");
            case CellKind.ReadOnly:
                var p = ParamResolver.Find(e, col.Key);
                if (e.GroupId != ElementId.InvalidElementId && p is not null && !ParamResolver.IsReadOnly(p))
                    return (ChangeStatus.Warning, "element is in a group – this parameter can't vary per group instance");
                return (ChangeStatus.Error, "read-only parameter");
        }

        if (newText.Length == 0 && col.Key.Origin != ParamOrigin.Pseudo &&
            ParamResolver.Find(e, col.Key)?.StorageType == StorageType.Double)
            return (ChangeStatus.Warning, "empty cell – the number in the model is kept");

        try { ValueWriter.Write(e, col.Key, newRaw, culture, dryRun: true); }
        catch (Exception ex) { return (ChangeStatus.Error, ex.Message.TrimEnd('.')); }

        return ChangeRules.Suspicious(oldText, newText) is { } warning
            ? (ChangeStatus.Warning, warning)
            : (ChangeStatus.WillApply, "");
    }

    private static CellChange Make(SheetData sheet, RowData row, Element? e, ParamInfo col, CellKind kind, string oldV, string newV,
        ChangeStatus status, string reason, object? raw = null) => new()
    {
        Sheet = sheet.Name,
        UniqueId = string.IsNullOrEmpty(row.UniqueId) ? e?.UniqueId ?? "" : row.UniqueId,
        ElementId = e?.Id.Id() ?? row.ElementId,
        Category = e?.Category?.Name ?? "",
        TypeName = e is null ? "" : TypeLabel(e),
        TargetTypeId = e is null ? -1 : ParamResolver.TypeOf(e)?.Id.Id() ?? -1,
        Key = col.Key,
        ParameterName = col.Name,
        Kind = kind,
        OldValue = oldV,
        NewValue = newV,
        RawNewValue = raw,
        Status = status,
        Reason = reason,
        IsSelected = status == ChangeStatus.WillApply,
    };

    private static string TypeLabel(Element e)
    {
        var family = ElementSource.FamilyName(e);
        var type = ElementSource.TypeName(e);
        return string.IsNullOrEmpty(family) ? type : $"{family}: {type}";
    }

    public static string Format(object? v, CultureInfo culture) => v switch
    {
        null => "",
        double d => d.ToString("0.######", culture),
        IFormattable f => f.ToString(null, culture),
        _ => v.ToString() ?? "",
    };

    private static bool Same(string oldText, string newText, object? oldRaw, object? newRaw)
    {
        if (oldRaw is double a && newRaw is double b) return Math.Abs(a - b) < 1e-6 * Math.Max(1, Math.Abs(a));
        return string.Equals(oldText, newText, StringComparison.Ordinal);
    }
}
