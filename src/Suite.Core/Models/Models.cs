namespace DocumentLink.Core.Models;

public enum ParamScope { Instance, Type }

public enum ParamOrigin { BuiltIn, Shared, ProjectOrFamily, Pseudo }

public enum CellKind { Editable, Type, ReadOnly, Missing, Linked }

public enum SourceTab { Model, Annotation, Elements, Schedules, Spatial, Panels }

public enum ElementScope { WholeModel, ActiveView, Selection }

/// <summary>
/// Stable identity of a parameter, serialised as "I|BIP:ALL_MODEL_MARK", "T|SHR:guid", "I|NAM:Name", "I|DL:ID".
/// </summary>
public sealed record ParamKey(ParamScope Scope, ParamOrigin Origin, string Id)
{
    public static readonly ParamKey ElementId = new(ParamScope.Instance, ParamOrigin.Pseudo, "ID");
    public static readonly ParamKey Category = new(ParamScope.Instance, ParamOrigin.Pseudo, "CAT");
    public static readonly ParamKey Family = new(ParamScope.Instance, ParamOrigin.Pseudo, "FAM");
    public static readonly ParamKey TypeName = new(ParamScope.Instance, ParamOrigin.Pseudo, "TYPE");
    /// <summary>"Source" column (only with Include linked files): the link name, empty for this model.</summary>
    public static readonly ParamKey Source = new(ParamScope.Instance, ParamOrigin.Pseudo, "SRC");
    public static IReadOnlyList<ParamKey> Fixed { get; } = new[] { ElementId, Category, Family, TypeName };

    public override string ToString()
    {
        var s = Scope == ParamScope.Instance ? "I" : "T";
        var o = Origin switch
        {
            ParamOrigin.BuiltIn => "BIP",
            ParamOrigin.Shared => "SHR",
            ParamOrigin.ProjectOrFamily => "NAM",
            _ => "DL",
        };
        return $"{s}|{o}:{Id}";
    }

    public static ParamKey? TryParse(string? text)
    {
        if (text is null || string.IsNullOrWhiteSpace(text) || text.Length < 5 || text[1] != '|') return null;
        var scope = text[0] switch { 'I' => ParamScope.Instance, 'T' => ParamScope.Type, _ => (ParamScope?)null };
        var colon = text.IndexOf(':');
        if (scope is null || colon < 0) return null;
        var origin = text[2..colon] switch
        {
            "BIP" => ParamOrigin.BuiltIn,
            "SHR" => ParamOrigin.Shared,
            "NAM" => ParamOrigin.ProjectOrFamily,
            "DL" => ParamOrigin.Pseudo,
            _ => (ParamOrigin?)null,
        };
        return origin is null ? null : new ParamKey(scope.Value, origin.Value, text[(colon + 1)..]);
    }
}

/// <summary>Picker row / Excel column description.</summary>
public sealed class ParamInfo
{
    public required ParamKey Key { get; init; }
    public required string Name { get; init; }
    public string DataType { get; init; } = "";
    /// <summary>Revit storage: String, Double, Integer, ElementId — or "Custom Parameter" for the fixed columns.</summary>
    public string StorageType { get; init; } = "";
    /// <summary>Decimal places of the project's display accuracy (numbers only); null = general format.</summary>
    public int? Decimals { get; init; }
    public string Group { get; init; } = "";
    public bool IsReadOnly { get; init; }
    /// <summary>Display unit symbol, e.g. "mm"; empty for unitless.</summary>
    public string Unit { get; init; } = "";
    public string Header => string.IsNullOrEmpty(Unit) ? Name : $"{Name} [{Unit}]";
    public ParamOrigin Origin => Key.Origin;
    public ParamScope Scope => Key.Scope;
    /// <summary>NAM parameters only: true = project parameter, false = family parameter.</summary>
    public bool IsProjectParameter { get; init; }
    /// <summary>Number of scanned elements that have this parameter (on the element or its type).</summary>
    public int Coverage { get; set; }
    /// <summary>Number of scanned elements.</summary>
    public int Total { get; set; }

    public string OriginLabel => Origin switch
    {
        ParamOrigin.BuiltIn => $"Built-in · {Key.Id}",
        ParamOrigin.Shared => $"Shared · {Key.Id}",
        ParamOrigin.ProjectOrFamily => IsProjectParameter ? "Project" : "Family",
        _ => "DocumentLink",
    };
}

public sealed class RowData
{
    public required string UniqueId { get; init; }
    public long ElementId { get; init; }
    /// <summary>Values aligned with SheetData.Columns. Value is string, double, int or null.</summary>
    public required object?[] Values { get; init; }
    public required CellKind[] Kinds { get; init; }
}

/// <summary>One worksheet worth of data, independent of Revit and Excel.</summary>
public sealed class SheetData
{
    public required string Name { get; init; }
    public required List<ParamInfo> Columns { get; init; }
    public List<RowData> Rows { get; } = new();
    /// <summary>Column index → allowed values (dropdown lists).</summary>
    public Dictionary<int, List<string>> Lists { get; } = new();
}

public enum ChangeStatus { WillApply, Warning, Error }

public sealed class CellChange : System.ComponentModel.INotifyPropertyChanged
{
    private ChangeStatus _status;
    private string _reason = "";
    private bool _isSelected = true;

    public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
    private void Changed(params string[] names)
    {
        foreach (var n in names) PropertyChanged?.Invoke(this, new System.ComponentModel.PropertyChangedEventArgs(n));
    }

    public required string Sheet { get; init; }
    public required string UniqueId { get; init; }
    public long ElementId { get; init; }
    public string Category { get; init; } = "";
    public string TypeName { get; init; } = "";
    public required ParamKey Key { get; init; }
    public required string ParameterName { get; init; }
    public string OldValue { get; init; } = "";
    public string NewValue { get; init; } = "";
    public object? RawNewValue { get; init; }
    public ChangeStatus Status { get => _status; set { _status = value; Changed(nameof(Status), nameof(StatusText), nameof(CanSelect)); } }
    public string Reason { get => _reason; set { _reason = value; Changed(nameof(Reason), nameof(StatusText)); } }
    public bool IsSelected { get => _isSelected; set { if (_isSelected == value) return; _isSelected = value; Changed(nameof(IsSelected)); } }
    /// <summary>✗ changes can't be ticked.</summary>
    public bool CanSelect => Status != ChangeStatus.Error;
    /// <summary>For type parameters: the element type id the change is applied to.</summary>
    public long TargetTypeId { get; init; }
    /// <summary>Kind of the target cell (colours the Parameter column like the picker).</summary>
    public CellKind Kind { get; init; }
    /// <summary>Type changes: number of rows (elements) of that type in the workbook.</summary>
    public int ElementCount { get; set; } = 1;
    public string StatusText => Status switch
    {
        ChangeStatus.WillApply => string.IsNullOrEmpty(Reason) ? "✓ Will apply" : $"✓ {Reason}",
        ChangeStatus.Warning => $"⚠ {Reason}",
        _ => $"✗ {Reason}",
    };
}

public sealed class ExportRequest
{
    public SourceTab Tab { get; init; }
    public ElementScope Scope { get; init; }
    public List<long> CategoryIds { get; init; } = new();
    public List<long> ScheduleIds { get; init; } = new();
    /// <summary>Elements tab: checked element types; all their instances in scope are collected.</summary>
    public List<long> TypeIds { get; init; } = new();
    public List<long> ElementIds { get; init; } = new();
    public List<ParamKey> Parameters { get; init; } = new();
    public bool SortByType { get; init; }
    public bool SingleSheet { get; init; }
    /// <summary>Export by type: one row per element type (types of the collected elements), type parameters only.</summary>
    public bool ByType { get; init; }
    /// <summary>Also collect elements of loaded Revit links (Model, Annotation, Spatial tabs); their rows are read-only.</summary>
    public bool IncludeLinks { get; init; }
    /// <summary>Model / Elements tabs: only elements meeting the active 3D view's section box grown by this many mm; null = off.</summary>
    public double? SectionBoxOffsetMm { get; init; }
}

/// <summary>Rows of linked-model elements carry "LINK:&lt;link&gt;|&lt;UniqueId&gt;" so import can refuse them (01 cl. 6.3).</summary>
public static class LinkedRows
{
    public const string Prefix = "LINK:";
    public static string Uid(string link, string uniqueId) => $"{Prefix}{link}|{uniqueId}";
    public static bool Is(string? uid) => uid is not null && uid.StartsWith(Prefix, StringComparison.Ordinal);
}

/// <summary>A selected parameter in a profile: its key plus the name to show when the model doesn't have it.</summary>
public sealed class ProfileParameter
{
    public string Key { get; set; } = "";
    public string Name { get; set; } = "";
}

/// <summary>Saved configuration (01 §4). JSON, one file per profile.</summary>
public sealed class Profile
{
    public const int CurrentFormat = 2;

    /// <summary>1 = ParameterKeys only (0.1–0.5), 2 = Parameters with names + export options.</summary>
    public int Format { get; set; } = CurrentFormat;
    public string Name { get; set; } = "Default";
    public SourceTab Tab { get; set; }
    public ElementScope Scope { get; set; }
    /// <summary>Category BuiltInCategory names or schedule names (names survive across models, ids don't).</summary>
    public List<string> Sources { get; set; } = new();
    /// <summary>Selected parameters in Excel column order.</summary>
    public List<ProfileParameter> Parameters { get; set; } = new();
    /// <summary>Format 1 only; read for old files, no longer written.</summary>
    public List<string>? ParameterKeys { get; set; }
    public bool SortByType { get; set; }
    public bool SingleSheet { get; set; }
    public bool ByType { get; set; }
    public bool IncludeLinks { get; set; }
    public bool IncludeInstructions { get; set; } = true;
    public bool ProtectReadOnly { get; set; }
    public bool OpenFileAfterExport { get; set; } = true;

    /// <summary>Selected parameters of either format.</summary>
    public IEnumerable<ProfileParameter> AllParameters() =>
        Parameters.Count > 0 || ParameterKeys is null
            ? Parameters
            : ParameterKeys.Select(k => new ProfileParameter { Key = k, Name = ParamKey.TryParse(k)?.Id ?? k });
}
