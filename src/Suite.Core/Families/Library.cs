using System.Globalization;
using System.Text.RegularExpressions;

namespace DocumentLink.Core.Families;

/// <summary>A family library: a name and a root folder (local or a network share).</summary>
public sealed class LibraryRoot
{
    public string Name { get; set; } = "";
    public string Folder { get; set; } = "";
}

/// <summary>What happens when the target .rfa exists (docs/09 #36: default = overwrite with backup).</summary>
public static class ExistingPolicy
{
    public const string Backup = "Overwrite (backup old file)";
    public const string Overwrite = "Overwrite";
    public const string KeepBoth = "Keep both";
    public const string Skip = "Skip";
    public static readonly string[] All = { Backup, Overwrite, KeepBoth, Skip };
}

/// <summary>How a library family is loaded when the model already has a family with that name (docs/suite/40 cl. 4).</summary>
public static class LoadPolicy
{
    public const string KeepExisting = "Keep existing";
    public const string OverwriteFamily = "Overwrite family (keep project values)";
    public const string OverwriteValues = "Overwrite family and parameter values";
    public static readonly string[] All = { KeepExisting, OverwriteFamily, OverwriteValues };
}

/// <summary>Library settings, stored per user and in module profiles (docs/09 #37).</summary>
public sealed class LibrarySettings
{
    public List<LibraryRoot> Roots { get; set; } = new();
    public bool GroupByCategory { get; set; } = true;
    /// <summary>Leading parts of the family name ("ARC_Door_Single", split at _ - space) used as sub-folders; 0 = none.</summary>
    public int SubfolderDepth { get; set; }
    /// <summary>Backups kept per family (in &lt;folder&gt;\_backup\&lt;date time&gt;\); 0 = no backups.</summary>
    public int KeepBackups { get; set; } = 10;
    /// <summary>Delete Revit's own "Name.0001.rfa" backup files next to exported families.</summary>
    public bool DeleteRevitBackups { get; set; } = true;
    public string Existing { get; set; } = ExistingPolicy.Backup;
}

/// <summary>The planned file operation for one family.</summary>
public sealed record ExportPlan(string Target, string Action, string? BackupOf = null, string? BackupTo = null, string Problem = "");

/// <summary>Target paths, existing-file policy, backups and cleanup for library export. Pure file-system logic, no Revit.</summary>
public static class LibraryPaths
{
    public const string BackupFolder = "_backup";
    /// <summary>Windows' classic MAX_PATH less the terminating null; Revit still fails on longer paths.</summary>
    public const int MaxPath = 259;
    private static readonly char[] NameSplit = { '_', '-', ' ' };

    /// <summary>Replaces characters Windows forbids in file and folder names.</summary>
    public static string Safe(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim().TrimEnd('.');
        return s.Length == 0 ? "_" : s;
    }

    /// <summary>Folder of a family in a library: root \ [category] \ [first N name parts].</summary>
    public static string Folder(string root, string category, string familyName, LibrarySettings s)
    {
        var parts = new List<string> { root };
        if (s.GroupByCategory && category.Length > 0) parts.Add(Safe(category));
        if (s.SubfolderDepth > 0)
        {
            var tokens = familyName.Split(NameSplit, StringSplitOptions.RemoveEmptyEntries);
            // The last token always stays in the file name, so a short name never becomes only folders.
            parts.AddRange(tokens.Take(Math.Min(s.SubfolderDepth, tokens.Length - 1)).Select(Safe));
        }
        return Path.Combine(parts.ToArray());
    }

    public static string Target(string root, string category, string familyName, LibrarySettings s) =>
        Path.Combine(Folder(root, category, familyName, s), Safe(familyName) + ".rfa");

    /// <summary>Decides what to do with <paramref name="target"/>; <paramref name="exists"/> is injectable for tests.</summary>
    public static ExportPlan Plan(string target, LibrarySettings s, DateTime now, Func<string, bool>? exists = null)
    {
        exists ??= File.Exists;
        if (target.Length > MaxPath) return new ExportPlan(target, "skip", Problem: $"path is {target.Length} characters (max {MaxPath})");
        if (!exists(target)) return new ExportPlan(target, "new");
        switch (s.Existing)
        {
            case ExistingPolicy.Skip: return new ExportPlan(target, "skip", Problem: "file exists");
            case ExistingPolicy.Overwrite: return new ExportPlan(target, "overwrite");
            case ExistingPolicy.KeepBoth:
                var dir = Path.GetDirectoryName(target)!;
                var stem = Path.GetFileNameWithoutExtension(target);
                for (var i = 2; ; i++)
                {
                    var p = Path.Combine(dir, $"{stem} ({i}).rfa");
                    if (!exists(p)) return new ExportPlan(p, "new copy");
                }
            default:
                if (s.KeepBackups <= 0) return new ExportPlan(target, "overwrite");
                var to = Path.Combine(Path.GetDirectoryName(target)!, BackupFolder, now.ToString("yyyy-MM-dd HHmmss", CultureInfo.InvariantCulture), Path.GetFileName(target));
                return new ExportPlan(target, "overwrite + backup", target, to);
        }
    }

    /// <summary>Moves the old file into its backup folder (before the new one is saved).</summary>
    public static void MoveToBackup(ExportPlan plan)
    {
        if (plan.BackupOf is null || plan.BackupTo is null || !File.Exists(plan.BackupOf)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(plan.BackupTo)!);
        if (File.Exists(plan.BackupTo)) File.Delete(plan.BackupTo);
        File.Move(plan.BackupOf, plan.BackupTo);
    }

    /// <summary>Keeps the newest <paramref name="keep"/> backups of one family file; returns the deleted paths. Empty date folders are removed.</summary>
    public static List<string> PruneBackups(string target, int keep)
    {
        var deleted = new List<string>();
        var root = Path.Combine(Path.GetDirectoryName(target)!, BackupFolder);
        if (!Directory.Exists(root)) return deleted;
        var name = Path.GetFileName(target);
        var copies = Directory.GetDirectories(root)
            .Select(d => Path.Combine(d, name)).Where(File.Exists)
            .OrderByDescending(p => Path.GetFileName(Path.GetDirectoryName(p)), StringComparer.Ordinal) // folder names sort by time
            .ToList();
        foreach (var old in copies.Skip(Math.Max(keep, 0)))
        {
            File.Delete(old);
            deleted.Add(old);
            var dir = Path.GetDirectoryName(old)!;
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        return deleted;
    }

    private static readonly Regex RevitBackup = new(@"\.\d{4}\.rfa$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool IsRevitBackup(string path) => RevitBackup.IsMatch(path);

    /// <summary>Deletes "Name.0001.rfa"-style files Revit wrote next to <paramref name="target"/>; returns how many.</summary>
    public static int DeleteRevitBackups(string target)
    {
        var dir = Path.GetDirectoryName(target)!;
        if (!Directory.Exists(dir)) return 0;
        var stem = Path.GetFileNameWithoutExtension(target);
        var n = 0;
        foreach (var f in Directory.GetFiles(dir, stem + ".????.rfa"))
            if (IsRevitBackup(f) && Path.GetFileName(f).Length == stem.Length + 9) { File.Delete(f); n++; }
        return n;
    }
}

/// <summary>A family file found in a library.</summary>
public sealed record LibraryFile(string Library, string Path, string RelativeFolder, string Name, long Size, DateTime Modified);

/// <summary>Scans library folders for .rfa files (skips _backup folders and Revit's .0001 backups).</summary>
public static class LibraryScanner
{
    public static List<LibraryFile> Scan(IEnumerable<LibraryRoot> roots, int maxDepth = 12)
    {
        var result = new List<LibraryFile>();
        foreach (var root in roots.Where(r => Directory.Exists(r.Folder)))
            Walk(root, root.Folder, "", 0, maxDepth, result);
        return result.OrderBy(f => f.Library, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.RelativeFolder, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    private static void Walk(LibraryRoot root, string dir, string rel, int depth, int maxDepth, List<LibraryFile> result)
    {
        try
        {
            foreach (var f in Directory.GetFiles(dir, "*.rfa"))
            {
                if (LibraryPaths.IsRevitBackup(f)) continue;
                var fi = new FileInfo(f);
                result.Add(new LibraryFile(root.Name, f, rel, Path.GetFileNameWithoutExtension(f), fi.Length, fi.LastWriteTime));
            }
            if (depth >= maxDepth) return;
            foreach (var d in Directory.GetDirectories(dir))
            {
                var name = Path.GetFileName(d);
                if (string.Equals(name, LibraryPaths.BackupFolder, StringComparison.OrdinalIgnoreCase)) continue;
                Walk(root, d, rel.Length == 0 ? name : Path.Combine(rel, name), depth + 1, maxDepth, result);
            }
        }
        catch (UnauthorizedAccessException) { /* folder without rights: skip */ }
        catch (IOException) { /* share gone: skip */ }
    }
}

/// <summary>A loadable family of the model or of a linked model (Source = link title, "" = this model).</summary>
public sealed record LibraryFamily(string Source, long FamilyId, string Name, string Category, int Types);
