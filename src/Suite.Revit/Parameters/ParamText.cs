using Autodesk.Revit.DB;

namespace DocumentLink.Core.Revit;

/// <summary>Parameter values as the Properties palette shows them, and setting them from that text (extra columns of Sheets / Views).</summary>
public static class ParamText
{
    public static string Read(Parameter p) => p.StorageType switch
    {
        StorageType.String => p.AsString() ?? "",
        StorageType.None => "",
        _ => p.AsValueString() ?? "",
    };

    /// <summary>Sets text, Yes/No, numbers in display units; element-id parameters can't be set from text.</summary>
    public static void Set(Parameter p, string value)
    {
        if (p.IsReadOnly) throw new InvalidOperationException("read-only");
        var ok = p.StorageType switch
        {
            StorageType.String => p.Set(value),
            StorageType.Integer when p.Definition.GetDataType() == SpecTypeId.Boolean.YesNo =>
                p.Set(value.Trim().ToLowerInvariant() is "yes" or "1" or "true" ? 1 : 0),
            StorageType.Integer or StorageType.Double => value.Length == 0 ? false : p.SetValueString(value),
            _ => throw new InvalidOperationException("this parameter type can't be set from text"),
        };
        if (!ok) throw new InvalidOperationException($"'{value}' is not a valid value");
    }

    /// <summary>Element-id parameters (levels, phases, …) are shown but not editable as text.</summary>
    public static bool Editable(Parameter p) => !p.IsReadOnly && p.StorageType is StorageType.String or StorageType.Integer or StorageType.Double;
}
