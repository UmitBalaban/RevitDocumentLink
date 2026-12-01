using Autodesk.Revit.DB;
using DocumentLink.Core.Families;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Families Health tab (docs/suite/40 cl. 5): list types, read one family document at a time. API context, no open transaction.</summary>
public static class HealthService
{
    /// <summary>Types of editable loadable families and in-place families, with instance counts.</summary>
    public static List<HealthTypeInfo> ListTypes(Document doc)
    {
        var counts = new FilteredElementCollector(doc).OfClass(typeof(FamilyInstance)).WhereElementIsNotElementType()
            .Select(e => e.GetTypeId().Id()).GroupBy(i => i).ToDictionary(g => g.Key, g => g.Count());
        var result = new List<HealthTypeInfo>();
        foreach (var f in new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>())
        {
            if (!f.IsInPlace && !f.IsEditable) continue;
            var category = f.FamilyCategory?.Name ?? "";
            foreach (var id in f.GetFamilySymbolIds())
            {
                if (doc.GetElement(id) is not FamilySymbol s) continue;
                result.Add(new HealthTypeInfo(f.Id.Id(), id.Id(), category, f.Name, s.Name, counts.TryGetValue(id.Id(), out var n) ? n : 0, f.IsInPlace));
            }
        }
        return result.OrderBy(r => r.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.FamilyName, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(r => r.TypeName, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Opens the family and reads what the checks need. Without a stored source file the size comes from a temporary save
    /// in <paramref name="tempDir"/> (deleted afterwards).
    /// </summary>
    public static FamilyFacts Read(Document doc, long familyId, string tempDir)
    {
        var family = doc.GetElement(familyId.ToElementId()) as Family;
        if (family is null) return new FamilyFacts { OpenError = "family not found" };
        var facts = new FamilyFacts { Name = family.Name, Category = family.FamilyCategory?.Name ?? "", IsInPlace = family.IsInPlace, CategoryValid = family.FamilyCategory is not null };
        if (family.IsInPlace) return facts;

        Document famDoc;
        try { famDoc = doc.EditFamily(family); }
        catch (Exception ex) { facts.OpenError = ex.Message; return facts; }
        try
        {
            facts.Warnings = famDoc.GetWarnings().Select(w => w.GetDescriptionText()).Distinct().ToList();
            var path = famDoc.PathName ?? "";
            facts.StoredPath = Path.IsPathRooted(path) ? path : "";
            facts.StoredPathExists = facts.StoredPath.Length > 0 && File.Exists(facts.StoredPath);
            facts.FileSize = facts.StoredPathExists ? new FileInfo(facts.StoredPath).Length : TempSize(famDoc, family.Name, tempDir);

            foreach (FamilyParameter p in famDoc.FamilyManager.GetParameters())
            {
                if (p.Definition is InternalDefinition { BuiltInParameter: not BuiltInParameter.INVALID }) continue;
                facts.OwnParameters++;
                if (p.IsShared) facts.SharedParameters.Add(p.Definition.Name);
            }
            facts.NestedFamilies = new FilteredElementCollector(famDoc).OfClass(typeof(Family)).GetElementCount();
            facts.ImportedCad = new FilteredElementCollector(famDoc).OfClass(typeof(ImportInstance)).GetElementCount();
            if (famDoc.OwnerFamily?.FamilyCategory is null) facts.CategoryValid = false;
        }
        catch (Exception ex) { facts.OpenError = ex.Message; }
        finally { famDoc.Close(false); }
        return facts;
    }

    private static long TempSize(Document famDoc, string name, string tempDir)
    {
        Directory.CreateDirectory(tempDir);
        var path = Path.Combine(tempDir, LibraryPaths.Safe(name) + ".rfa");
        try
        {
            famDoc.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 });
            return new FileInfo(path).Length;
        }
        catch (Exception ex)
        {
            Log.Info($"Health: temporary save of {name} failed: {ex.Message}");
            return -1;
        }
        finally
        {
            try { if (File.Exists(path)) File.Delete(path); LibraryPaths.DeleteRevitBackups(path); }
            catch (IOException) { /* temp folder: best effort */ }
        }
    }
}
