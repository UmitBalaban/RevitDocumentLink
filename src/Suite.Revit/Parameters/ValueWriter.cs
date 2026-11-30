using System.Globalization;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Revit;

/// <summary>Writes an Excel value into a Revit parameter (inside an open Transaction).</summary>
public static class ValueWriter
{
    /// <param name="dryRun">
    /// true = only convert and validate (names, numbers, types) and throw the same errors Write would; nothing is set.
    /// Used by DiffEngine so the preview shows ✗ before anything is written.
    /// </param>
    public static void Write(Element e, ParamKey key, object? value, CultureInfo culture, bool dryRun = false)
    {
        var doc = e.Document;

        if (key.Origin == ParamOrigin.Pseudo)
        {
            if (key.Id != "TYPE") throw new InvalidOperationException("Column is read-only.");
            var target = FindType(e, Text(value, culture));
            if (!dryRun) e.ChangeTypeId(target.Id);
            return;
        }

        var p = ParamResolver.Find(e, key) ?? throw new InvalidOperationException("Parameter not found on element.");
        if (ParamResolver.IsReadOnly(p)) throw new InvalidOperationException("Parameter is read-only.");

        var text = Text(value, culture);
        var dataType = p.Definition.GetDataType();
        var bip = (p.Definition as InternalDefinition)?.BuiltInParameter ?? BuiltInParameter.INVALID;
        bool ok;

        switch (p.StorageType)
        {
            case StorageType.String:
                if (bip is BuiltInParameter.SYMBOL_NAME_PARAM or BuiltInParameter.ALL_MODEL_TYPE_NAME)
                    CheckTypeName(p.Element as ElementType, text);
                ok = dryRun || p.Set(text);
                break;

            case StorageType.Integer:
                if (dataType == SpecTypeId.Boolean.YesNo)
                {
                    var yes = YesNo(text);
                    ok = dryRun || p.Set(yes ? 1 : 0);
                }
                else if (bip == BuiltInParameter.ELEM_PARTITION_PARAM)
                {
                    var ws = RevitNames.ResolveWorkset(doc, text);
                    ok = dryRun || p.Set(ws);
                }
                else if (dataType == SpecTypeId.Int.Integer || value is double or long)
                {
                    var i = Convert.ToInt32(Number(value, text, culture));
                    ok = dryRun || p.Set(i);
                }
                else
                    ok = dryRun || p.SetValueString(text); // enum label, e.g. "Finish Face: Exterior" — validated by Revit only
                break;

            case StorageType.Double:
                if (string.IsNullOrWhiteSpace(text)) throw new InvalidOperationException("Empty value skipped for numeric parameter.");
                var measurable = dataType is not null && !dataType.Empty() && UnitUtils.IsMeasurableSpec(dataType);
                double internalValue;
                if (value is not double && measurable && UnitFormatUtils.TryParse(doc.GetUnits(), dataType!, text, out double parsed))
                    internalValue = parsed; // text with unit suffix, e.g. "1250 mm"
                else
                {
                    internalValue = Number(value, text, culture);
                    if (measurable)
                        internalValue = UnitUtils.ConvertToInternalUnits(internalValue, doc.GetUnits().GetFormatOptions(dataType!).GetUnitTypeId());
                }
                ok = dryRun || p.Set(internalValue);
                break;

            case StorageType.ElementId:
                if (bip is BuiltInParameter.PHASE_CREATED && string.IsNullOrWhiteSpace(text))
                    throw new InvalidOperationException("Phase Created can't be empty. Choose a phase from the dropdown.");
                var id = RevitNames.Resolve(doc, p, text);
                ok = dryRun || p.Set(id);
                break;

            default:
                ok = dryRun || p.SetValueString(text);
                break;
        }

        if (!ok) throw new InvalidOperationException($"Revit rejected value '{text}'.");
    }

    private static ElementType FindType(Element e, string typeName)
    {
        var current = ParamResolver.GetType(e) as ElementType ?? throw new InvalidOperationException("Element has no type.");
        return e.GetValidTypes().Select(id => e.Document.GetElement(id)).OfType<ElementType>()
            .FirstOrDefault(t => t.FamilyName == current.FamilyName && t.Name == typeName)
            ?? throw new InvalidOperationException($"Type '{typeName}' not found in family '{current.FamilyName}'.");
    }

    /// <summary>Renaming a type: the new name must be free within its family (system families: within the category).</summary>
    private static void CheckTypeName(ElementType? type, string name)
    {
        if (type is null) return;
        if (string.IsNullOrWhiteSpace(name)) throw new InvalidOperationException("Type Name can't be empty.");
        if (name == type.Name) return;
        var clash = new FilteredElementCollector(type.Document).WhereElementIsElementType()
            .OfCategoryId(type.Category?.Id ?? ElementId.InvalidElementId)
            .Cast<ElementType>()
            .Any(t => t.Id != type.Id && t.FamilyName == type.FamilyName && t.Name == name);
        if (clash) throw new InvalidOperationException($"A type named '{name}' already exists in '{type.FamilyName}'.");
    }

    private static bool YesNo(string text)
    {
        if (text.Equals("Yes", StringComparison.OrdinalIgnoreCase) || text == "1"
            || text.Equals("True", StringComparison.OrdinalIgnoreCase) || text.Equals("Evet", StringComparison.OrdinalIgnoreCase)) return true;
        if (text.Equals("No", StringComparison.OrdinalIgnoreCase) || text == "0" || text.Length == 0
            || text.Equals("False", StringComparison.OrdinalIgnoreCase) || text.Equals("Hayır", StringComparison.OrdinalIgnoreCase)) return false;
        throw new InvalidOperationException($"'{text}' is not Yes or No.");
    }

    private static string Text(object? v, CultureInfo c) => v switch
    {
        null => "",
        double d => d.ToString(c),
        IFormattable f => f.ToString(null, c),
        _ => v.ToString() ?? "",
    };

    private static double Number(object? raw, string text, CultureInfo culture)
    {
        if (raw is double d) return d;
        if (raw is long l) return l;
        if (double.TryParse(text, NumberStyles.Float, culture, out var x)) return x;
        if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out x)) return x;
        throw new InvalidOperationException($"'{text}' is not a number.");
    }
}
