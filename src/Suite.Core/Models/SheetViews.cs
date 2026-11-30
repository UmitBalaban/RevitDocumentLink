namespace DocumentLink.Core.Models;

/// <summary>How a view sits on a sheet: normal views once per model, legends and schedules on any number of sheets.</summary>
public static class ViewKind
{
    public const string View = "View", Legend = "Legend", Schedule = "Schedule";
    public static bool CanRepeat(string kind) => kind != View;
}

/// <summary>A view that can be placed on sheets (Views on Sheets tab, docs/suite/10 cl. 2).</summary>
public sealed record PlaceableView(long Id, string Name, string ViewType, string Kind)
{
    /// <summary>Label used in tables and Excel: the name, or "View type: name" when the name is used by several views.</summary>
    public string Label { get; init; } = Name;
}

/// <summary>A sheet with the views on it now (<see cref="Original"/>) and as staged (<see cref="Views"/>).</summary>
public sealed class SheetAssignment
{
    public long SheetId { get; init; }
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    public List<long> Original { get; init; } = new();
    public List<long> Views { get; set; } = new();
    public IEnumerable<long> Added => Views.Except(Original);
    public IEnumerable<long> Removed => Original.Except(Views);
    public bool IsChanged => Added.Any() || Removed.Any();
}

/// <summary>Staged view placement of one sheet for SheetViewsService.Apply.</summary>
public sealed class SheetViewsChange
{
    public long SheetId { get; init; }
    public List<long> Add { get; init; } = new();
    public List<long> Remove { get; init; } = new();
    /// <summary>Sheet whose viewport positions new views take (same view type, same order); -1 = title block centre, then a grid.</summary>
    public long LayoutSheetId { get; init; } = -1;
    /// <summary>A view that is already on another sheet is duplicated (with detailing) and the copy is placed.</summary>
    public bool DuplicateIfPlaced { get; init; }
}
