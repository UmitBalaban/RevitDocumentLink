using Autodesk.Revit.DB;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Revit;

/// <summary>Maps between Revit Parameter objects and ParamKey. Must run in API context.</summary>
public static class ParamResolver
{
    // Built-ins that Revit shows under the same name on other element kinds (views/sheets carry their own "Family").
    // They fold into one canonical key so the picker lists a single row; Find falls back to the alias.
    private static readonly Dictionary<BuiltInParameter, BuiltInParameter> Aliases = new()
    {
        [BuiltInParameter.VIEW_FAMILY] = BuiltInParameter.ELEM_FAMILY_PARAM,
        [BuiltInParameter.VIEW_FAMILY_SCHEDULES] = BuiltInParameter.ELEM_FAMILY_PARAM,
    };

    public static ParamKey KeyOf(Parameter p, ParamScope scope)
    {
        if (p.Definition is InternalDefinition idef && idef.BuiltInParameter != BuiltInParameter.INVALID)
        {
            var bip = Aliases.TryGetValue(idef.BuiltInParameter, out var canon) ? canon : idef.BuiltInParameter;
            return new ParamKey(scope, ParamOrigin.BuiltIn, bip.ToString());
        }
        if (p.IsShared)
            return new ParamKey(scope, ParamOrigin.Shared, p.GUID.ToString());
        return new ParamKey(scope, ParamOrigin.ProjectOrFamily, p.Definition.Name);
    }

    /// <summary>Returns the parameter on the element (instance key) or on its type (type key).</summary>
    public static Parameter? Find(Element element, ParamKey key)
    {
        var host = key.Scope == ParamScope.Type ? GetType(element) : element;
        if (host is null) return null;
        return key.Origin switch
        {
            ParamOrigin.BuiltIn when Enum.TryParse<BuiltInParameter>(key.Id, out var bip) =>
                host.get_Parameter(bip) ?? Aliases.Where(a => a.Value == bip)
                    .Select(a => host.get_Parameter(a.Key)).FirstOrDefault(x => x is not null),
            ParamOrigin.Shared when Guid.TryParse(key.Id, out var g) => host.get_Parameter(g),
            ParamOrigin.ProjectOrFamily => host.LookupParameter(key.Id),
            _ => null,
        };
    }

    public static Element? GetType(Element e)
    {
        var tid = e.GetTypeId();
        return tid == ElementId.InvalidElementId ? null : e.Document.GetElement(tid);
    }

    public static ParamInfo Describe(Parameter p, ParamScope scope, Document doc)
    {
        var dataType = p.Definition.GetDataType();
        string unit = "";
        int? decimals = null;
        if (dataType is not null && !dataType.Empty() && UnitUtils.IsMeasurableSpec(dataType))
        {
            try
            {
                var fo = doc.GetUnits().GetFormatOptions(dataType);
                var symbol = fo.GetSymbolTypeId();
                unit = symbol is not null && !symbol.Empty()
                    ? LabelUtils.GetLabelForSymbol(symbol)
                    : LabelUtils.GetLabelForUnit(fo.GetUnitTypeId());
                var acc = fo.Accuracy;
                if (acc > 0) decimals = Math.Max(0, Math.Min(8, (int)Math.Ceiling(-Math.Log10(acc) - 1e-9)));
            }
            catch { /* some specs have no format options */ }
        }

        string group = "";
        try { group = LabelUtils.GetLabelForGroup(p.Definition.GetGroupTypeId()); } catch { }

        string typeLabel = p.StorageType.ToString();
        try
        {
            if (dataType is not null && !dataType.Empty())
                typeLabel = LabelUtils.GetLabelForSpec(dataType);
        }
        catch { }

        var key = KeyOf(p, scope);
        return new ParamInfo
        {
            Key = key,
            Name = p.Definition.Name,
            DataType = typeLabel,
            StorageType = p.StorageType.ToString(),
            Decimals = decimals,
            Group = group,
            IsReadOnly = p.IsReadOnly,
            Unit = unit,
            // Project parameters have a ParameterElement in the document; family parameters don't.
            IsProjectParameter = key.Origin == ParamOrigin.ProjectOrFamily && doc.GetElement(p.Id) is ParameterElement,
        };
    }
}
