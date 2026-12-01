namespace DocumentLink.Core.Models;

/// <summary>Kinds of types the Families window lists (FamilyReviser "family type filter").</summary>
public static class TypeKind
{
    public const string Loadable = "Loadable family", System = "System family", ModelGroup = "Model group", Assembly = "Assembly";
    public static readonly string[] All = { Loadable, System, ModelGroup, Assembly };
}

/// <summary>One element type in the Families window (docs/suite/40 cl. 1).</summary>
public sealed class FamilyTypeInfo
{
    public long TypeId { get; set; }
    public string UniqueId { get; set; } = "";
    public string Kind { get; set; } = TypeKind.Loadable;
    public long CategoryId { get; set; } = -1;
    public string Category { get; set; } = "";
    /// <summary>Loadable families: the Family element; -1 otherwise (system families, groups, assemblies have no renameable family).</summary>
    public long FamilyId { get; set; } = -1;
    public string FamilyName { get; set; } = "";
    public string TypeName { get; set; } = "";
    /// <summary>Instances in the chosen scope.</summary>
    public int Count { get; set; }
    public bool CanRenameFamily => FamilyId > 0;
}

/// <summary>Staged rename for FamilyService.Rename: only the parts present are written.</summary>
public sealed class FamilyRename
{
    public long TypeId { get; init; }
    public string? NewTypeName { get; init; }
    public long FamilyId { get; init; } = -1;
    public string? NewFamilyName { get; init; }
}
