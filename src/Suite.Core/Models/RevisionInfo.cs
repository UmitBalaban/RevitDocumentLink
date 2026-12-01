namespace DocumentLink.Core.Models;

/// <summary>A project revision as the Revisions tab and editor show it (docs/suite/10 cl. 3).</summary>
public sealed record RevisionInfo
{
    /// <summary>Element id; &lt;= 0 for a revision staged in the editor.</summary>
    public long Id { get; init; }
    public int Sequence { get; init; }
    /// <summary>Revision number Revit gives it (from its numbering sequence); read-only.</summary>
    public string Number { get; init; } = "";
    /// <summary>Revision numbering sequence id ("-1" = none).</summary>
    public string Numbering { get; init; } = "-1";
    public string Date { get; init; } = "";
    public string Description { get; init; } = "";
    public string IssuedTo { get; init; } = "";
    public string IssuedBy { get; init; } = "";
    public bool Issued { get; init; }
    /// <summary>RevisionVisibility name: Hidden, TagVisible, CloudAndTagVisible.</summary>
    public string Visibility { get; init; } = "CloudAndTagVisible";

    /// <summary>Column / list label: "Seq 2 · Issued for tender".</summary>
    public string Label => $"Seq {Sequence} · {Description}";
}

/// <summary>Revisions on one sheet: the ones set on the sheet (editable) and the ones that come from clouds (read-only).</summary>
public sealed class SheetRevisions
{
    public long SheetId { get; init; }
    public string Number { get; init; } = "";
    public string Name { get; init; } = "";
    public List<long> Original { get; init; } = new();
    public List<long> Additional { get; set; } = new();
    public List<long> Clouded { get; init; } = new();
    /// <summary>Revit's current revision of the sheet (-1 = none).</summary>
    public long Current { get; init; } = -1;
    /// <summary>Number of the current revision on this sheet (per-sheet or project numbering).</summary>
    public string CurrentNumber { get; init; } = "";
    public bool IsChanged => !new HashSet<long>(Original).SetEquals(Additional);
}

/// <summary>Editor result for RevisionService.ApplyRevisions: final list in order (new ones have Id &lt;= 0) and deleted ids.</summary>
public sealed class RevisionEdit
{
    public List<RevisionInfo> Revisions { get; init; } = new();
    public List<long> Deleted { get; init; } = new();
}
