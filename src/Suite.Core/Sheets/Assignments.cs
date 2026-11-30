using DocumentLink.Core.Models;

namespace DocumentLink.Core.Sheets;

/// <summary>Rules and Excel text for view-to-sheet assignments (Revit-free, docs/suite/10 cl. 2).</summary>
public static class Assignments
{
    public const string Separator = "; ";

    /// <summary>Gives every view its label: the name, or "View type: name" when several views share the name.</summary>
    public static List<PlaceableView> WithLabels(IEnumerable<PlaceableView> views)
    {
        var list = views.ToList();
        var shared = list.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        return list.Select(v => v with { Label = shared.Contains(v.Name) ? $"{v.ViewType}: {v.Name}" : v.Name }).ToList();
    }

    public static string Cell(IEnumerable<long> viewIds, IReadOnlyDictionary<long, PlaceableView> views) =>
        string.Join(Separator, viewIds.Where(views.ContainsKey).Select(id => views[id].Label));

    /// <summary>
    /// Sheets where a normal view would end up on more than one sheet (sheet id → message). With
    /// <paramref name="duplicateIfPlaced"/> a view newly added to a sheet while it stays elsewhere is fine (a copy is placed).
    /// </summary>
    public static Dictionary<long, string> Conflicts(IEnumerable<SheetAssignment> sheets, IReadOnlyDictionary<long, PlaceableView> views, bool duplicateIfPlaced)
    {
        var all = sheets.ToList();
        var result = new Dictionary<long, List<string>>();
        var byView = all.SelectMany(s => s.Views.Distinct().Select(v => (View: v, Sheet: s)))
            .Where(x => views.TryGetValue(x.View, out var pv) && !ViewKind.CanRepeat(pv.Kind))
            .GroupBy(x => x.View);
        foreach (var g in byView)
        {
            var on = g.Select(x => x.Sheet).ToList();
            if (on.Count < 2) continue;
            // Kept where it is now (or the first one); the other sheets are the conflict, unless a copy will be placed there.
            var keeper = on.FirstOrDefault(s => s.Original.Contains(g.Key)) ?? on[0];
            foreach (var s in on.Where(s => s != keeper))
            {
                if (duplicateIfPlaced && !s.Original.Contains(g.Key)) continue;
                if (!result.TryGetValue(s.SheetId, out var l)) result[s.SheetId] = l = new List<string>();
                l.Add($"{views[g.Key].Label} is also on {keeper.Number}");
            }
        }
        foreach (var s in all)
        {
            var twice = s.Views.GroupBy(v => v).Where(g => g.Count() > 1 && views.ContainsKey(g.Key)).Select(g => views[g.Key].Label).ToList();
            if (twice.Count == 0) continue;
            if (!result.TryGetValue(s.SheetId, out var l)) result[s.SheetId] = l = new List<string>();
            l.AddRange(twice.Select(t => $"{t} is listed twice"));
        }
        return result.ToDictionary(kv => kv.Key, kv => string.Join("; ", kv.Value));
    }

    /// <summary>
    /// Applies an imported table (sheet number → views cell) to the sheets. Sheets not in the table stay as they are;
    /// an empty cell removes all views. Returns error rows for unknown sheets and view names (those cells are skipped).
    /// </summary>
    public static List<string> Import(IEnumerable<(string Number, string Views)> rows, IList<SheetAssignment> sheets, IEnumerable<PlaceableView> views)
    {
        var errors = new List<string>();
        var byNumber = sheets.GroupBy(s => s.Number, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
        var viewList = views.ToList();
        var byLabel = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        foreach (var v in viewList) byLabel[v.Label] = v.Id;
        // Plain names are accepted too when they are unique.
        foreach (var g in viewList.GroupBy(v => v.Name, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() == 1))
            if (!byLabel.ContainsKey(g.Key)) byLabel[g.Key] = g.First().Id;
        foreach (var (number, cell) in rows)
        {
            if (number.Trim().Length == 0) continue;
            if (!byNumber.TryGetValue(number.Trim(), out var sheet)) { errors.Add($"{number}: no sheet with this number"); continue; }
            var ids = new List<long>();
            var bad = new List<string>();
            foreach (var part in cell.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).Select(p => p.Trim()).Where(p => p.Length > 0))
            {
                if (byLabel.TryGetValue(part, out var id)) ids.Add(id);
                else bad.Add(part);
            }
            if (bad.Count > 0) { errors.Add($"{number}: unknown or ambiguous view {string.Join(", ", bad.Select(b => $"'{b}'"))} – row skipped"); continue; }
            sheet.Views = ids;
        }
        return errors;
    }
}
