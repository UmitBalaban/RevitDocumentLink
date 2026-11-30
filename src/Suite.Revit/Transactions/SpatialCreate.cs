using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>What a "➕ new" change creates (carried in <see cref="CellChange.RawNewValue"/>).</summary>
public sealed record SpatialNew(BuiltInCategory Category, string Number, string Name, long PhaseId);

/// <summary>
/// New rows on a Rooms / Spaces sheet (no UniqueId, no Element Id) create rooms / spaces (01 §10.6).
/// They are created unplaced in the given phase (the API needs a point to place them; Level is set when placing in Revit).
/// API context.
/// </summary>
public static class SpatialCreate
{
    /// <summary>Pseudo key of the create change. Other cells of the row use a temporary UniqueId "new:&lt;sheet&gt;:&lt;row&gt;".</summary>
    public static readonly ParamKey NewKey = new(ParamScope.Instance, ParamOrigin.Pseudo, "NEW");
    public const string TempPrefix = "new:";

    public static bool IsCreate(CellChange c) => c.Key.Origin == ParamOrigin.Pseudo && c.Key.Id == NewKey.Id;

    /// <summary>Changes for one new row: the create change first, then one change per further non-empty cell.</summary>
    public static List<CellChange> Plan(Document doc, SheetData sheet, RowData row, int rowIndex, CultureInfo culture)
    {
        var temp = $"{TempPrefix}{sheet.Name}:{rowIndex}";
        var list = new List<CellChange>();
        var bic = SheetCategory(doc, sheet.Name);
        var noun = bic == BuiltInCategory.OST_MEPSpaces ? "space" : "room";

        string Cell(BuiltInParameter bip)
        {
            var i = sheet.Columns.FindIndex(c => c.Key.Origin == ParamOrigin.BuiltIn && c.Key.Id == bip.ToString());
            return i < 0 ? "" : DiffEngine.Format(row.Values[i], culture).Trim();
        }

        CellChange Make(ParamKey key, string param, string value, object? raw, ChangeStatus status, string reason) => new()
        {
            Sheet = sheet.Name,
            UniqueId = temp,
            ElementId = 0,
            Category = sheet.Name,
            TargetTypeId = -1,
            Key = key,
            ParameterName = param,
            NewValue = value,
            RawNewValue = raw,
            Kind = CellKind.Editable,
            Status = status,
            Reason = reason,
            IsSelected = status != ChangeStatus.Error,
        };

        var number = Cell(BuiltInParameter.ROOM_NUMBER);
        var name = Cell(BuiltInParameter.ROOM_NAME);
        if (bic is null)
        {
            list.Add(Make(NewKey, "New element", $"{number} {name}".Trim(), null, ChangeStatus.Error,
                "row has no UniqueId / Element Id – new rows can only create rooms or spaces (on a Rooms or Spaces sheet)"));
            return list;
        }
        if (number.Length == 0 || name.Length == 0)
        {
            list.Add(Make(NewKey, $"New {noun}", $"{number} {name}".Trim(), null, ChangeStatus.Error, $"new {noun} needs Number and Name"));
            return list;
        }

        var phases = doc.Phases.Cast<Phase>().ToList();
        var phaseText = Cell(BuiltInParameter.ROOM_PHASE);
        var phase = phaseText.Length == 0 ? phases.LastOrDefault()
            : phases.FirstOrDefault(p => string.Equals(p.Name, phaseText, StringComparison.CurrentCultureIgnoreCase));
        if (phase is null)
        {
            list.Add(Make(NewKey, $"New {noun}", $"{number} {name}", null, ChangeStatus.Error, $"unknown phase '{phaseText}'"));
            return list;
        }

        var level = Cell(BuiltInParameter.ROOM_LEVEL_ID);
        var (status, reason) = level.Length > 0
            ? (ChangeStatus.Warning, $"➕ new {noun} in phase {phase.Name} – created unplaced; Level '{level}' applies when you place it in Revit")
            : (ChangeStatus.WillApply, $"➕ new {noun} in phase {phase.Name} (unplaced)");
        list.Add(Make(NewKey, $"New {noun}", $"{number} {name}", new SpatialNew(bic.Value, number, name, phase.Id.Id()), status, reason));

        var handled = new HashSet<string>
        {
            BuiltInParameter.ROOM_NUMBER.ToString(), BuiltInParameter.ROOM_NAME.ToString(),
            BuiltInParameter.ROOM_PHASE.ToString(), BuiltInParameter.ROOM_LEVEL_ID.ToString(),
        };
        for (var c = 0; c < sheet.Columns.Count; c++)
        {
            var col = sheet.Columns[c];
            if (col.Key.Origin == ParamOrigin.Pseudo || col.Key.Scope == ParamScope.Type) continue;
            if (col.Key.Origin == ParamOrigin.BuiltIn && handled.Contains(col.Key.Id)) continue;
            var text = DiffEngine.Format(row.Values[c], culture);
            if (text.Length == 0) continue;
            list.Add(Make(col.Key, col.Name, text, row.Values[c], ChangeStatus.WillApply, $"on new {noun}"));
        }
        return list;
    }

    /// <summary>Rooms / Spaces sheet → its category (sheet names are this document's category names); otherwise null.</summary>
    public static BuiltInCategory? SheetCategory(Document doc, string sheetName)
    {
        foreach (var bic in new[] { BuiltInCategory.OST_Rooms, BuiltInCategory.OST_MEPSpaces })
            if (string.Equals(Category.GetCategory(doc, bic)?.Name, sheetName, StringComparison.CurrentCultureIgnoreCase))
                return bic;
        return null;
    }

    /// <summary>Creates the element of a create change (inside the caller's transaction) and returns it.</summary>
    public static Element Create(Document doc, SpatialNew n)
    {
        var phase = doc.GetElement(n.PhaseId.ToElementId()) as Phase ?? throw new InvalidOperationException("phase not found");
        SpatialElement e = n.Category == BuiltInCategory.OST_MEPSpaces
            ? doc.Create.NewSpace(phase)
            : doc.Create.NewRoom(phase);
        e.get_Parameter(BuiltInParameter.ROOM_NUMBER)?.Set(n.Number);
        e.get_Parameter(BuiltInParameter.ROOM_NAME)?.Set(n.Name);
        return e;
    }

    /// <summary>
    /// Parameters of a not-yet-existing room / space: creates one in a transaction that is rolled back and scans it.
    /// Used when a Spatial category has no elements, so its parameters can still be picked for an empty template.
    /// </summary>
    public static List<ParamInfo> ScanTemplate(Document doc, BuiltInCategory bic)
    {
        if (doc.IsReadOnly || doc.IsModifiable) return new List<ParamInfo>();
        var phase = doc.Phases.Cast<Phase>().LastOrDefault();
        if (phase is null) return new List<ParamInfo>();
        using var t = new Transaction(doc, "DocumentLink: scan template");
        t.Start();
        try
        {
            var e = Create(doc, new SpatialNew(bic, "0", "template", phase.Id.Id()));
            doc.Regenerate();
            var infos = ParameterScanner.Scan(doc, new List<Element> { e });
            foreach (var i in infos) { i.Coverage = 0; i.Total = 0; }
            return infos;
        }
        finally
        {
            t.RollBack();
        }
    }
}
