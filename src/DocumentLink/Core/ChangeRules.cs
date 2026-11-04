using DocumentLink.Core.Models;

namespace DocumentLink.Core;

/// <summary>A type-parameter cell of one workbook row: which type it belongs to and the value the row asks for.</summary>
public sealed record TypeCell(string Key, long TypeId, string NewText);

/// <summary>Import rules that need no Revit API (01 §6.3). Unit-tested.</summary>
public static class ChangeRules
{
    /// <summary>
    /// Type parameters: every row of a type must ask for the same value. If they agree, the type gets one change
    /// ("type · N elements"); if they disagree, every change of that type is ✗. Rows that were not edited count
    /// too — changing one door of a type and leaving the others is a conflict, not a type change.
    /// </summary>
    public static List<CellChange> ApplyTypeRule(IEnumerable<CellChange> changes, IEnumerable<TypeCell> cells)
    {
        var byType = cells.GroupBy(c => (c.Key, c.TypeId)).ToDictionary(g => g.Key, g => g.ToList());
        var result = new List<CellChange>();
        var seen = new Dictionary<(string, long), CellChange>();

        foreach (var c in changes)
        {
            if (c.Key.Scope != ParamScope.Type || c.Status == ChangeStatus.Error)
            {
                result.Add(c);
                continue;
            }

            var id = (c.Key.ToString(), c.TargetTypeId);
            var rows = byType.TryGetValue(id, out var list) ? list : new List<TypeCell>();
            var distinct = rows.Select(r => r.NewText).Distinct(StringComparer.Ordinal).Count();
            if (distinct > 1)
            {
                c.Status = ChangeStatus.Error;
                c.Reason = $"Instances of type '{c.TypeName}' have different values ({rows.Count} rows) – make them identical.";
                c.IsSelected = false;
                result.Add(c);
                continue;
            }

            if (seen.ContainsKey(id)) continue; // same type change, already listed once
            c.ElementCount = Math.Max(1, rows.Count);
            if (c.Status == ChangeStatus.WillApply) c.Reason = $"type · {c.ElementCount} element{(c.ElementCount == 1 ? "" : "s")}";
            seen[id] = c;
            result.Add(c);
        }
        return result;
    }

    /// <summary>Warnings that don't block a change but deserve a second look; such changes start unticked.</summary>
    public static string? Suspicious(string oldText, string newText)
    {
        if (newText.Length > 0 && newText.Trim().Length != newText.Length) return "leading or trailing space";
        if (newText.Length == 0 && oldText.Length > 0) return "value will be cleared";
        return null;
    }
}
