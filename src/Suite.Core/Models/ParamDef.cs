namespace DocumentLink.Core.Models;

/// <summary>
/// A project parameter as the Parameters module stages it (docs/suite/30). Revit-free:
/// data type and group are ForgeTypeId strings, categories are BuiltInCategory names.
/// </summary>
public sealed class ParamDef
{
    public string Name { get; set; } = "";
    /// <summary>New parameters are always shared (the Revit API cannot create plain project parameters).</summary>
    public bool IsShared { get; set; } = true;
    /// <summary>Group in the shared parameter file.</summary>
    public string SharedGroup { get; set; } = "DocumentLink";
    /// <summary>Empty = a new GUID is generated on Apply.</summary>
    public string Guid { get; set; } = "";
    /// <summary>Spec ForgeTypeId, e.g. "autodesk.spec:spec.string-2.0.0".</summary>
    public string DataType { get; set; } = "";
    /// <summary>Properties group ForgeTypeId; "" = Other.</summary>
    public string Group { get; set; } = "";
    public bool IsInstance { get; set; } = true;
    public bool VariesAcrossGroups { get; set; }
    public string Description { get; set; } = "";
    public bool UserModifiable { get; set; } = true;
    public bool Visible { get; set; } = true;
    public bool HideWhenNoValue { get; set; }
    /// <summary>BuiltInCategory names, e.g. "OST_Walls".</summary>
    public List<string> Categories { get; set; } = new();

    public ParamDef Clone()
    {
        var c = (ParamDef)MemberwiseClone();
        c.Categories = new List<string>(Categories);
        return c;
    }
}

/// <summary>A choice shown by label but stored by id (data types, groups, categories).</summary>
public sealed record LabeledId(string Id, string Label, string Extra = "")
{
    public override string ToString() => Label;
}

/// <summary>Id ⇄ label tables, filled from Revit, used by the Excel import/export and the UI.</summary>
public sealed class ParamLookups
{
    public List<LabeledId> DataTypes { get; init; } = new();
    public List<LabeledId> Groups { get; init; } = new();
    /// <summary>Bindable categories; Extra = discipline.</summary>
    public List<LabeledId> Categories { get; init; } = new();

    public static string LabelOf(List<LabeledId> list, string id) => list.FirstOrDefault(x => x.Id == id)?.Label ?? id;

    public static string? IdOf(List<LabeledId> list, string label) =>
        list.FirstOrDefault(x => string.Equals(x.Label, label, StringComparison.OrdinalIgnoreCase))?.Id
        ?? list.FirstOrDefault(x => string.Equals(x.Id, label, StringComparison.OrdinalIgnoreCase))?.Id;
}
