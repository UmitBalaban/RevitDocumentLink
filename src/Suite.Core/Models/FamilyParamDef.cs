namespace DocumentLink.Core.Models;

/// <summary>A loadable family in the project (Transfer tab lists).</summary>
public sealed record FamilyItem(long Id, string Name, string Category);

/// <summary>A family parameter read from a source family, to be copied into other families (docs/suite/30 cl. 3).</summary>
public sealed class FamilyParamDef
{
    public string Name { get; set; } = "";
    /// <summary>Name in the destination families (family parameters can be renamed on copy; shared ones keep their name).</summary>
    public string TargetName { get; set; } = "";
    public bool IsShared { get; set; }
    public string Guid { get; set; } = "";
    /// <summary>Spec ForgeTypeId.</summary>
    public string DataType { get; set; } = "";
    /// <summary>Properties group ForgeTypeId ("" = Other).</summary>
    public string Group { get; set; } = "";
    public bool IsInstance { get; set; }
    public string Formula { get; set; } = "";
    public bool IsReporting { get; set; }
}
