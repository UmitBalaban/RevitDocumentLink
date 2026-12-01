using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Families window, Rename tab (docs/suite/40 cl. 1): list types by kind and scope, rename families and types in one Undo. API context.</summary>
public static class FamilyService
{
    /// <summary>
    /// Types of the four kinds with their instance count in <paramref name="scope"/>. Whole model lists every type (also unused ones);
    /// active view / selection list only the types used there.
    /// </summary>
    public static List<FamilyTypeInfo> ReadTypes(UIDocument uidoc, ElementScope scope)
    {
        var doc = uidoc.Document;
        IEnumerable<Element> instances = scope switch
        {
            ElementScope.ActiveView => new FilteredElementCollector(doc, doc.ActiveView.Id).WhereElementIsNotElementType(),
            ElementScope.Selection => uidoc.Selection.GetElementIds().Count == 0 ? Enumerable.Empty<Element>()
                : new FilteredElementCollector(doc, uidoc.Selection.GetElementIds()).WhereElementIsNotElementType(),
            _ => new FilteredElementCollector(doc).WhereElementIsNotElementType(),
        };
        var counts = new Dictionary<long, int>();
        foreach (var e in instances)
        {
            var t = e.GetTypeId();
            if (t == ElementId.InvalidElementId) continue;
            counts[t.Id()] = counts.TryGetValue(t.Id(), out var n) ? n + 1 : 1;
        }

        var result = new List<FamilyTypeInfo>();
        foreach (var t in new FilteredElementCollector(doc).WhereElementIsElementType().Cast<ElementType>())
        {
            var kind = KindOf(t);
            if (kind is null) continue;
            counts.TryGetValue(t.Id.Id(), out var count);
            if (scope != ElementScope.WholeModel && count == 0) continue;
            var family = (t as FamilySymbol)?.Family;
            result.Add(new FamilyTypeInfo
            {
                TypeId = t.Id.Id(), UniqueId = t.UniqueId, Kind = kind, CategoryId = t.Category?.Id.Id() ?? -1, Category = t.Category?.Name ?? "",
                FamilyId = family is { IsInPlace: false } && family.IsEditable ? family.Id.Id() : -1,
                FamilyName = family?.Name ?? t.FamilyName ?? "", TypeName = t.Name, Count = count,
            });
        }
        return result.OrderBy(r => r.Category).ThenBy(r => r.FamilyName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.TypeName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static string? KindOf(ElementType t)
    {
        if (t is FamilySymbol fs) return fs.Family.IsInPlace || t.Category is null ? null : TypeKind.Loadable;
        if (t is GroupType) return t.Category?.BuiltInCategory == BuiltInCategory.OST_IOSModelGroups ? TypeKind.ModelGroup : null;
        if (t is AssemblyType) return TypeKind.Assembly;
        var c = t.Category;
        if (c is null || c.BuiltInCategory == BuiltInCategory.INVALID || c.CategoryType is not (CategoryType.Model or CategoryType.Annotation)) return null;
        if (t is ViewFamilyType) return null;
        return TypeKind.System;
    }

    /// <summary>
    /// Renames families, then types, each in two passes (temporary unique names first) so swaps like A↔B work.
    /// One TransactionGroup = one Undo. Item = the new name.
    /// </summary>
    public static List<ReportRow> Rename(Document doc, IReadOnlyList<FamilyRename> renames)
    {
        var report = new List<ReportRow>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var group = new TransactionGroup(doc, "DocumentLink: rename families and types");
        group.Start();
        var families = renames.Where(r => r.FamilyId > 0 && r.NewFamilyName is not null)
            .GroupBy(r => r.FamilyId).Select(g => (Element: doc.GetElement(g.Key.ToElementId()), Name: g.First().NewFamilyName!))
            .Where(x => x.Element is Family f && f.Name != x.Name).ToList();
        var types = renames.Where(r => r.NewTypeName is not null)
            .Select(r => (Element: doc.GetElement(r.TypeId.ToElementId()), Name: r.NewTypeName!))
            .Where(x => x.Element is not null && x.Element.Name != x.Name).ToList();
        TwoPass(doc, "DocumentLink: rename families", families!, "family renamed", report);
        TwoPass(doc, "DocumentLink: rename types", types!, "type renamed", report);
        group.Assimilate();
        report.Add(new ReportRow("Timing", "rename", ReportResult.Ok, $"{families.Count} families, {types.Count} types {watch.Elapsed.TotalSeconds:0.0} s"));
        return report;
    }

    private static void TwoPass(Document doc, string name, List<(Element Element, string Name)> items, string done, List<ReportRow> report)
    {
        if (items.Count == 0) return;
        using var t = new Transaction(doc, name);
        t.Start();
        var tmp = $"DL tmp {DateTime.Now:HHmmssfff} ";
        var olds = items.Select(x => x.Element.Name).ToList();
        for (var i = 0; i < items.Count; i++) { try { items[i].Element.Name = tmp + i; } catch { /* reported below */ } }
        for (var i = 0; i < items.Count; i++)
        {
            var (e, newName) = items[i];
            try { e.Name = newName; report.Add(new ReportRow(newName, done, ReportResult.Ok, $"was {olds[i]}", e.Id.Id())); }
            catch (Exception ex)
            {
                try { e.Name = olds[i]; } catch { /* keeps the temporary name; reported */ }
                report.Add(new ReportRow(newName, done.Replace("renamed", "not renamed"), ReportResult.Error, $"{olds[i]}: {ex.Message}", e.Id.Id()));
            }
        }
        if (t.Commit() != TransactionStatus.Committed) report.Add(new ReportRow(name, "rolled back", ReportResult.Error, "Revit rolled this step back."));
    }

    /// <summary>Element ids of the instances of the given types (for "Element IDs to CSV" and selecting in Revit).</summary>
    /// <summary>Instances of the given families (all their types).</summary>
    public static List<Element> InstancesOfFamilies(Document doc, IReadOnlyCollection<long> familyIds)
    {
        var set = new HashSet<long>(familyIds);
        return new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .Where(e => e.Symbol?.Family is { } f && set.Contains(f.Id.Id())).Cast<Element>().ToList();
    }

    public static List<long> InstancesOf(Document doc, IReadOnlyCollection<long> typeIds)
    {
        var set = new HashSet<long>(typeIds);
        return new FilteredElementCollector(doc).WhereElementIsNotElementType()
            .Where(e => set.Contains(e.GetTypeId().Id())).Select(e => e.Id.Id()).ToList();
    }
}
