namespace DocumentLink.Core.Models;

/// <summary>A view as the Views tab shows it (names, never ids, except the *Id fields used for dropdowns).</summary>
public sealed class ViewInfo
{
    public long Id { get; set; }
    public string UniqueId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>Revit ViewType name, e.g. FloorPlan, Section, ThreeD.</summary>
    public string ViewType { get; set; } = "";
    /// <summary>Label shown in the type list, e.g. "Floor Plan".</summary>
    public string ViewTypeLabel { get; set; } = "";
    public string Level { get; set; } = "";
    public long TemplateId { get; set; } = -1;
    public long ScopeBoxId { get; set; } = -1;
    /// <summary>DetailLevel enum name (Coarse/Medium/Fine) or "".</summary>
    public string DetailLevel { get; set; } = "";
    public int Scale { get; set; }
    public long PhaseId { get; set; } = -1;
    public long PhaseFilterId { get; set; } = -1;
    /// <summary>ViewDiscipline enum name or "".</summary>
    public string Discipline { get; set; } = "";
    public string TitleOnSheet { get; set; } = "";
    /// <summary>Sheet number(s) the view is placed on, "" = not placed.</summary>
    public string Sheet { get; set; } = "";
    public bool IsDependent { get; set; }
    public bool CanDuplicate { get; set; }
    /// <summary>Properties the view's template controls (read-only in the grid): TEMPLATE-controlled keys, see ViewProps.</summary>
    public List<string> Controlled { get; set; } = new();
    /// <summary>Extra parameter columns: name → value as shown in Properties; <see cref="ReadOnlyParams"/> can't be edited.</summary>
    public Dictionary<string, string> Params { get; set; } = new();
    public List<string> ReadOnlyParams { get; set; } = new();
    /// <summary>Which of the editable properties exist on this view (e.g. drafting views have no scope box).</summary>
    public List<string> Has { get; set; } = new();
}

/// <summary>Keys of the editable view properties (used in Controlled / Has and for staged changes).</summary>
public static class ViewProps
{
    /// <summary>Prefix of extra parameter keys in <see cref="ViewChange.Values"/> ("P:Sub-Discipline").</summary>
    public const string ParamPrefix = "P:";
    public const string Name = "Name", Template = "Template", ScopeBox = "ScopeBox", DetailLevel = "DetailLevel", Scale = "Scale",
        Phase = "Phase", PhaseFilter = "PhaseFilter", Discipline = "Discipline", TitleOnSheet = "TitleOnSheet";
}

/// <summary>Dropdown sources for the Views tab.</summary>
public sealed class ViewLookups
{
    /// <summary>View templates; Extra = ViewType name the template is made for.</summary>
    public List<LabeledId> Templates { get; init; } = new();
    public List<LabeledId> ScopeBoxes { get; init; } = new();
    public List<LabeledId> Phases { get; init; } = new();
    public List<LabeledId> PhaseFilters { get; init; } = new();
    public List<LabeledId> DetailLevels { get; init; } = new();
    public List<LabeledId> Disciplines { get; init; } = new();
    /// <summary>Other view parameters that can be shown as extra columns (by name).</summary>
    public List<string> Parameters { get; init; } = new();
}

/// <summary>A staged change of one view for ViewService.Apply.</summary>
public sealed class ViewChange
{
    /// <summary>Existing view, or the source view when <see cref="Duplicate"/> is set.</summary>
    public long Id { get; init; }
    public bool Delete { get; init; }
    /// <summary>"" = no duplicate; "None" / "WithDetailing" / "AsDependent" = create a copy of <see cref="Id"/>.</summary>
    public string Duplicate { get; init; } = "";
    /// <summary>Only the properties present here are written (key → value: names/numbers as text, ids as text).</summary>
    public Dictionary<string, string> Values { get; init; } = new();
}

/// <summary>A named set of views/sheets stored in the document.</summary>
public sealed class NamedSet
{
    public string Name { get; set; } = "";
    /// <summary>"" = view set (Views window), "Sheets" = sheet set (Sheets window).</summary>
    public string Kind { get; set; } = "";
    public List<string> UniqueIds { get; set; } = new();
    public const string SheetKind = "Sheets";
}
