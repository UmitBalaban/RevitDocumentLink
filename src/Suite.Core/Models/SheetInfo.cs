namespace DocumentLink.Core.Models;

/// <summary>A sheet (or placeholder) as the Sheets tab shows it.</summary>
public sealed class SheetInfo
{
    public long Id { get; set; }
    public string UniqueId { get; set; } = "";
    public string Number { get; set; } = "";
    public string Name { get; set; } = "";
    public bool IsPlaceholder { get; set; }
    /// <summary>Title block type id on the sheet (-1 = none); the first one when there are several.</summary>
    public long TitleBlockTypeId { get; set; } = -1;
    public string TitleBlock { get; set; } = "";
    /// <summary>Names of the views placed on the sheet (viewports + schedules, no revision schedules).</summary>
    public List<string> Views { get; set; } = new();
    /// <summary>Of <see cref="Views"/>: the ones that are not legends or schedules (they become unplaced when the sheet is deleted).</summary>
    public List<string> PlacedViews { get; set; } = new();
    public string Revisions { get; set; } = "";
    /// <summary>Extra parameter columns (sheet parameter name → value as text).</summary>
    public Dictionary<string, string> Params { get; set; } = new();
    /// <summary>Parameters of <see cref="Params"/> that are read-only on this sheet.</summary>
    public List<string> ReadOnly { get; set; } = new();
}

/// <summary>Keys of the fixed sheet properties in <see cref="SheetChange.Values"/>.</summary>
public static class SheetProps
{
    public const string Number = "Number", Name = "Name", TitleBlock = "TitleBlock";
}

/// <summary>How views of a template / source sheet are copied to a new sheet.</summary>
public static class ViewCopy
{
    public const string None = "None", Duplicate = "Duplicate", WithDetailing = "WithDetailing", AsDependent = "AsDependent";
    public static readonly string[] All = { WithDetailing, Duplicate, AsDependent, None };
    public static string Label(string mode) => mode switch
    {
        WithDetailing => "Duplicate with detailing",
        AsDependent => "Duplicate as dependent",
        Duplicate => "Duplicate",
        _ => "Don't copy views",
    };
}

/// <summary>Options for sheets created from a template sheet or duplicated.</summary>
public sealed record SheetCopyOptions
{
    public string Views { get; init; } = ViewCopy.WithDetailing;
    public bool KeepLegends { get; init; } = true;
    public bool KeepSchedules { get; init; } = true;
    public bool CopyRevisions { get; init; }
    public bool CopyTitleBlockValues { get; init; } = true;
}

/// <summary>Dropdown sources for the Sheets tab.</summary>
public sealed class SheetLookups
{
    /// <summary>Title block types; Label = "Family : Type". Item 0 = &lt;None&gt;.</summary>
    public List<LabeledId> TitleBlocks { get; init; } = new();
    /// <summary>Revit print sets (ViewSheetSet): name → sheet unique ids.</summary>
    public List<NamedSet> PrintSets { get; init; } = new();
    /// <summary>Sheet parameters that can be added as columns (names, sorted).</summary>
    public List<string> Parameters { get; init; } = new();
    /// <summary>Sheet list schedules (incl. placeholder lists): name → visible field names in column order.</summary>
    public Dictionary<string, List<string>> SheetSchedules { get; init; } = new();
}

/// <summary>A staged change of one sheet for SheetService.Apply.</summary>
public sealed class SheetChange
{
    /// <summary>Existing sheet; for new sheets the template/source sheet (-1 = empty sheet).</summary>
    public long Id { get; init; } = -1;
    public bool Delete { get; init; }
    /// <summary>True = create a new sheet (empty when <see cref="Id"/> is -1, else a copy of that sheet).</summary>
    public bool Create { get; init; }
    /// <summary>Create a placeholder sheet (no title block, no views) instead of a real one.</summary>
    public bool Placeholder { get; init; }
    /// <summary>Convert: the placeholder this new sheet replaces (its number, name and parameters move over; it is deleted). -1 = none.</summary>
    public long ReplacesPlaceholder { get; init; } = -1;
    public SheetCopyOptions Options { get; init; } = new();
    /// <summary>Number, Name, TitleBlock (type id) and parameter names → values; only these are written.</summary>
    public Dictionary<string, string> Values { get; init; } = new();
}
