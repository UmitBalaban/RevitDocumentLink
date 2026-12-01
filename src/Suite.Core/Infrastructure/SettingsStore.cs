using System.Text.Json;

namespace DocumentLink.Infrastructure;

public sealed class RecentFile
{
    public string Path { get; set; } = "";
    public DateTime When { get; set; }
}

/// <summary>Per-user UI settings (07_UI_V2 §4 "Remember layout", "Recent files").</summary>
public sealed class UiSettings
{
    public double? Left { get; set; }
    public double? Top { get; set; }
    public double? Width { get; set; }
    public double? Height { get; set; }
    public bool Maximized { get; set; }
    public double CategoriesWidth { get; set; } = 280;
    /// <summary>Index of the tab opened on start (0 = Model … 5 = Preview / Edit).</summary>
    public int DefaultTab { get; set; }
    /// <summary>"Revit" (follow Revit's theme), "Light" or "Dark".</summary>
    public string Theme { get; set; } = "Revit";
    public string? LastExportFolder { get; set; }
    /// <summary>Export popup options (01 §5.1, 07 §9).</summary>
    public bool ExportOpenFile { get; set; } = true;
    public bool ExportInstructions { get; set; } = true;
    public bool ExportProtect { get; set; }
    public bool ExportSingleSheet { get; set; }
    public List<RecentFile> RecentFiles { get; set; } = new();
    /// <summary>Last profile per module window (module → profile name), loaded when the window opens.</summary>
    public Dictionary<string, string> LastProfile { get; set; } = new();
    /// <summary>Family library export / import settings (docs/09 #37).</summary>
    public DocumentLink.Core.Families.LibrarySettings FamilyLibrary { get; set; } = new();
}

/// <summary>Loads and saves %AppData%\DocumentLink\settings.json. A broken file falls back to defaults.</summary>
public static class SettingsStore
{
    public const int MaxRecent = 5;
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    private static string FilePath { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DocumentLink", "settings.json");

    private static UiSettings? _current;
    public static UiSettings Current => _current ??= Load();

    private static UiSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
                return JsonSerializer.Deserialize<UiSettings>(File.ReadAllText(FilePath), Json) ?? new UiSettings();
        }
        catch (Exception ex) { Log.Error("Settings file could not be read; using defaults", ex); }
        return new UiSettings();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(Current, Json));
        }
        catch (Exception ex) { Log.Error("Settings file could not be saved", ex); }
    }

    /// <summary>Moves the file to the top of the recent list (max 5) and saves.</summary>
    public static void AddRecent(string path)
    {
        var list = Current.RecentFiles;
        list.RemoveAll(r => string.Equals(r.Path, path, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, new RecentFile { Path = path, When = DateTime.Now });
        if (list.Count > MaxRecent) list.RemoveRange(MaxRecent, list.Count - MaxRecent);
        Save();
    }
}
