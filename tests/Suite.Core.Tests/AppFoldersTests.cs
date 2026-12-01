using DocumentLink.Infrastructure;
using Xunit;

namespace DocumentLink.Tests;

/// <summary>1.0 rename: the old DocumentLink settings folder is copied to the Tessera folder once.</summary>
public class AppFoldersTests
{
    [Fact]
    public void MigrateOldFolder_CopiesOnce_AndNeverOverwrites()
    {
        var root = Path.Combine(Path.GetTempPath(), "TesseraTests", Guid.NewGuid().ToString("N"));
        var oldRoot = Path.Combine(root, "DocumentLink");
        var newRoot = Path.Combine(root, "Tessera");
        try
        {
            Directory.CreateDirectory(Path.Combine(oldRoot, "Profiles", "Modules"));
            File.WriteAllText(Path.Combine(oldRoot, "settings.json"), "{\"a\":1}");
            File.WriteAllText(Path.Combine(oldRoot, "Profiles", "Modules", "p.json"), "{}");

            Assert.True(AppFolders.MigrateOldFolder(oldRoot, newRoot));
            Assert.Equal("{\"a\":1}", File.ReadAllText(Path.Combine(newRoot, "settings.json")));
            Assert.True(File.Exists(Path.Combine(newRoot, "Profiles", "Modules", "p.json")));
            Assert.True(Directory.Exists(oldRoot), "the old folder stays");

            File.WriteAllText(Path.Combine(newRoot, "settings.json"), "{\"a\":2}");
            Assert.False(AppFolders.MigrateOldFolder(oldRoot, newRoot), "second start: nothing to do");
            Assert.Equal("{\"a\":2}", File.ReadAllText(Path.Combine(newRoot, "settings.json")));
            Assert.False(AppFolders.MigrateOldFolder(Path.Combine(root, "missing"), Path.Combine(root, "other")));
        }
        finally { try { Directory.Delete(root, true); } catch (IOException) { } }
    }
}
