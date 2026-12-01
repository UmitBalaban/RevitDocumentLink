using System.Diagnostics;
using Autodesk.Revit.DB;
using DocumentLink.Core.Families;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>
/// Library export / import (docs/suite/40 cl. 3-4). One family per call so the window can show progress and cancel.
/// API context, no open transaction.
/// </summary>
public static class LibraryService
{
    /// <summary>Editable loadable families of the model and, when asked, of its loaded links (read-only sources).</summary>
    public static List<LibraryFamily> ListFamilies(Document doc, bool includeLinks)
    {
        var result = List(doc, "");
        if (includeLinks)
            foreach (var link in LinkDocuments(doc))
                result.AddRange(List(link, link.Title));
        return result;
    }

    private static List<LibraryFamily> List(Document doc, string source) =>
        new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
            .Where(f => f.IsEditable && !f.IsInPlace)
            .Select(f => new LibraryFamily(source, f.Id.Id(), f.Name, f.FamilyCategory?.Name ?? "", f.GetFamilySymbolIds().Count))
            .OrderBy(f => f.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    private static IEnumerable<Document> LinkDocuments(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(RevitLinkInstance)).Cast<RevitLinkInstance>()
            .Select(l => l.GetLinkDocument()).Where(d => d is not null)
            .GroupBy(d => d.PathName, StringComparer.OrdinalIgnoreCase).Select(g => g.First());

    private static Document? SourceDocument(Document doc, string source) =>
        source.Length == 0 ? doc : LinkDocuments(doc).FirstOrDefault(d => d.Title == source);

    /// <summary>
    /// Saves one family to <paramref name="plan"/>.Target: old file to its backup first (restored when the save fails),
    /// then Revit's .0001 files deleted and old backups pruned as <paramref name="s"/> says.
    /// </summary>
    public static ReportRow Export(Document doc, LibraryFamily fam, ExportPlan plan, LibrarySettings s)
    {
        var label = fam.Source.Length == 0 ? fam.Name : $"{fam.Name} ({fam.Source})";
        if (plan.Action == "skip") return new ReportRow(label, "skipped", ReportResult.Warning, plan.Problem);
        var watch = Stopwatch.StartNew();
        var src = SourceDocument(doc, fam.Source);
        if (src?.GetElement(fam.FamilyId.ToElementId()) is not Family family)
            return new ReportRow(label, "failed", ReportResult.Error, fam.Source.Length == 0 ? "family not found" : $"link '{fam.Source}' not loaded");

        Document famDoc;
        try { famDoc = src.EditFamily(family); }
        catch (Exception ex) { return new ReportRow(label, "failed", ReportResult.Error, "could not open the family: " + ex.Message); }
        var movedToBackup = false;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(plan.Target)!);
            LibraryPaths.MoveToBackup(plan);
            movedToBackup = plan.BackupTo is not null && File.Exists(plan.BackupTo);
            famDoc.SaveAs(plan.Target, new SaveAsOptions { OverwriteExistingFile = true, MaximumBackups = 1 });
        }
        catch (Exception ex)
        {
            if (movedToBackup && !File.Exists(plan.Target)) File.Move(plan.BackupTo!, plan.Target);
            return new ReportRow(label, "failed", ReportResult.Error, ex.Message);
        }
        finally { famDoc.Close(false); }

        var notes = new List<string>();
        if (s.DeleteRevitBackups && LibraryPaths.DeleteRevitBackups(plan.Target) is var n and > 0) notes.Add($"{n} .000x deleted");
        if (plan.BackupTo is not null)
        {
            var pruned = LibraryPaths.PruneBackups(plan.Target, s.KeepBackups).Count;
            notes.Add(pruned > 0 ? $"old file backed up, {pruned} old backups removed" : "old file backed up");
        }
        var size = new FileInfo(plan.Target).Length;
        notes.Insert(0, $"{size / 1024.0:0} KB, {watch.ElapsedMilliseconds} ms");
        return new ReportRow(label, plan.Action, ReportResult.Ok, $"{plan.Target} · {string.Join(", ", notes)}");
    }

    /// <summary>Revit version the .rfa was saved in ("2024"), or "" when the file can't be read.</summary>
    public static string SavedIn(string path)
    {
        try { return BasicFileInfo.Extract(path).Format; }
        catch (Exception) { return ""; }
    }

    /// <summary>Names of the loadable families in the model (to show "in model" in the import table).</summary>
    public static HashSet<string> FamilyNames(Document doc) =>
        new(new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>().Select(f => f.Name), StringComparer.OrdinalIgnoreCase);

    /// <summary>Loads one library family in its own transaction with <paramref name="policy"/> (one of <see cref="LoadPolicy"/>).</summary>
    public static ReportRow Load(Document doc, string path, string policy)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        if (!File.Exists(path)) return new ReportRow(name, "failed", ReportResult.Error, "file not found: " + path);
        var exists = FamilyNames(doc).Contains(name);
        if (exists && policy == LoadPolicy.KeepExisting) return new ReportRow(name, "skipped", ReportResult.Warning, "family exists in the model");
        var watch = Stopwatch.StartNew();
        using var t = new Transaction(doc, $"DocumentLink: load family {name}");
        try
        {
            t.Start();
            var loaded = doc.LoadFamily(path, new LoadOptions(policy == LoadPolicy.OverwriteValues), out _);
            t.Commit();
            if (!exists) return new ReportRow(name, "loaded", ReportResult.Ok, $"{watch.ElapsedMilliseconds} ms");
            return loaded
                ? new ReportRow(name, "updated", ReportResult.Ok, (policy == LoadPolicy.OverwriteValues ? "parameter values overwritten" : "project values kept") + $", {watch.ElapsedMilliseconds} ms")
                : new ReportRow(name, "unchanged", ReportResult.Warning, "Revit did not reload it (same family already in the model)");
        }
        catch (Exception ex)
        {
            if (t.HasStarted() && !t.HasEnded()) t.RollBack();
            return new ReportRow(name, "failed", ReportResult.Error, ex.Message);
        }
    }

    private sealed class LoadOptions(bool overwriteValues) : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = overwriteValues;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = overwriteValues;
            return true;
        }
    }
}
