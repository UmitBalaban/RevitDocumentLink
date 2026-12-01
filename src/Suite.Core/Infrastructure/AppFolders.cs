namespace DocumentLink.Infrastructure;

/// <summary>
/// The add-in was called DocumentLink before 1.0 (now Tessera). On first start the old %AppData%\DocumentLink folder
/// (settings, profiles, logs) is copied to %AppData%\Tessera, so nothing the user set up is lost. The old folder stays.
/// </summary>
public static class AppFolders
{
    public static string Root => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Tessera");
    private static string OldRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DocumentLink");

    /// <summary>Copies the old folder once (only when the new one does not exist yet). Never throws.</summary>
    public static void MigrateOldFolder() => MigrateOldFolder(OldRoot, Root);

    public static bool MigrateOldFolder(string oldRoot, string newRoot)
    {
        try
        {
            if (Directory.Exists(newRoot) || !Directory.Exists(oldRoot)) return false;
            foreach (var dir in Directory.GetDirectories(oldRoot, "*", SearchOption.AllDirectories))
                Directory.CreateDirectory(dir.Replace(oldRoot, newRoot));
            Directory.CreateDirectory(newRoot);
            foreach (var file in Directory.GetFiles(oldRoot, "*", SearchOption.AllDirectories))
                File.Copy(file, file.Replace(oldRoot, newRoot), overwrite: false);
            return true;
        }
        catch (Exception) { return false; } // a failed copy only means default settings
    }
}
