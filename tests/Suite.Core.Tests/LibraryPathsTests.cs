using DocumentLink.Core.Families;
using Xunit;

namespace DocumentLink.Tests;

public class LibraryPathsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", "lib_" + Guid.NewGuid().ToString("N"));
    public LibraryPathsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch (IOException) { } }

    [Fact]
    public void Target_groups_by_category_and_name_parts()
    {
        var s = new LibrarySettings { GroupByCategory = true, SubfolderDepth = 2 };
        Assert.Equal(Path.Combine(@"C:\Lib", "Doors", "ARC", "Door", "ARC_Door_Single.rfa"), LibraryPaths.Target(@"C:\Lib", "Doors", "ARC_Door_Single", s));
        // The last part always stays a file name.
        Assert.Equal(Path.Combine(@"C:\Lib", "Doors", "ARC", "ARC_Door.rfa"), LibraryPaths.Target(@"C:\Lib", "Doors", "ARC_Door", s));
        s.GroupByCategory = false; s.SubfolderDepth = 0;
        Assert.Equal(Path.Combine(@"C:\Lib", "Door_x.rfa"), LibraryPaths.Target(@"C:\Lib", "Doors", "Door:x", s));
    }

    [Fact]
    public void Plan_follows_the_existing_file_policy()
    {
        var target = Path.Combine(_dir, "A.rfa");
        var now = new DateTime(2026, 12, 1, 9, 30, 5);
        var s = new LibrarySettings();
        Assert.Equal("new", LibraryPaths.Plan(target, s, now, _ => false).Action);

        var p = LibraryPaths.Plan(target, s, now, _ => true);
        Assert.Equal("overwrite + backup", p.Action);
        Assert.Equal(Path.Combine(_dir, "_backup", "2026-12-01 093005", "A.rfa"), p.BackupTo);

        s.Existing = ExistingPolicy.KeepBoth;
        Assert.Equal(Path.Combine(_dir, "A (3).rfa"), LibraryPaths.Plan(target, s, now, f => !f.EndsWith("(3).rfa")).Target);
        s.Existing = ExistingPolicy.Skip;
        Assert.Equal("skip", LibraryPaths.Plan(target, s, now, _ => true).Action);
        Assert.Equal("skip", LibraryPaths.Plan(@"C:\" + new string('x', 260) + ".rfa", new LibrarySettings(), now, _ => false).Action);
    }

    [Fact]
    public void Backups_are_moved_pruned_and_revit_backups_deleted()
    {
        var target = Path.Combine(_dir, "Fam.rfa");
        for (var i = 0; i < 4; i++)
        {
            File.WriteAllText(target, $"v{i}");
            var plan = LibraryPaths.Plan(target, new LibrarySettings(), new DateTime(2026, 12, 1, 10, 0, i));
            LibraryPaths.MoveToBackup(plan);
            Assert.False(File.Exists(target));
        }
        File.WriteAllText(target, "v4");
        var deleted = LibraryPaths.PruneBackups(target, 2);
        Assert.Equal(2, deleted.Count);
        var left = Directory.GetDirectories(Path.Combine(_dir, "_backup")).Select(Path.GetFileName).OrderBy(n => n).ToArray();
        Assert.Equal(new[] { "2026-12-01 100002", "2026-12-01 100003" }, left);

        File.WriteAllText(Path.Combine(_dir, "Fam.0001.rfa"), "");
        File.WriteAllText(Path.Combine(_dir, "Fam.0002.rfa"), "");
        File.WriteAllText(Path.Combine(_dir, "Fam_B.0001.rfa"), ""); // other family: kept
        Assert.Equal(2, LibraryPaths.DeleteRevitBackups(target));
        Assert.True(File.Exists(Path.Combine(_dir, "Fam_B.0001.rfa")));
    }

    [Fact]
    public void Scan_skips_backup_folders_and_revit_backups()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "Doors", "_backup", "x"));
        File.WriteAllText(Path.Combine(_dir, "Doors", "D1.rfa"), "");
        File.WriteAllText(Path.Combine(_dir, "Doors", "D1.0001.rfa"), "");
        File.WriteAllText(Path.Combine(_dir, "Doors", "_backup", "x", "D1.rfa"), "");
        File.WriteAllText(Path.Combine(_dir, "Top.rfa"), "");
        var files = LibraryScanner.Scan(new[] { new LibraryRoot { Name = "L", Folder = _dir } });
        Assert.Equal(new[] { "Top", "D1" }, files.Select(f => f.Name).ToArray());
        Assert.Equal("Doors", files[1].RelativeFolder);
    }
}
