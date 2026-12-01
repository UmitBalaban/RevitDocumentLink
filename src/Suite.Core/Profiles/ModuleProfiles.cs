using System.Text.Json;
using DocumentLink.Core.Naming;

namespace DocumentLink.Infrastructure;

/// <summary>
/// Saved settings of a module window (Sheets, Placeholders, Views …): chosen columns, name recipes, options.
/// Generic so every module stores what it needs under its own keys (docs/suite/50, comparison 2026-12-01).
/// </summary>
public sealed class ModuleProfile
{
    public const int CurrentFormat = 1;
    public int Format { get; set; } = CurrentFormat;
    /// <summary>Module key, e.g. "Sheets"; a profile only loads into its own module.</summary>
    public string Module { get; set; } = "";
    public string Name { get; set; } = "";
    public Dictionary<string, List<string>> Lists { get; set; } = new();
    public Dictionary<string, string> Values { get; set; } = new();
    public Dictionary<string, NameRecipe> Recipes { get; set; } = new();

    public List<string> List(string key) => Lists.TryGetValue(key, out var l) ? l : new List<string>();
    public string Get(string key, string fallback = "") => Values.TryGetValue(key, out var v) ? v : fallback;
    public bool GetBool(string key, bool fallback) => Values.TryGetValue(key, out var v) && bool.TryParse(v, out var b) ? b : fallback;
    public NameRecipe? Recipe(string key) => Recipes.TryGetValue(key, out var r) ? r : null;
    /// <summary>Shown by combo boxes whose template ignores DisplayMemberPath (the ProfileBar selection box).</summary>
    public override string ToString() => Name;
}

/// <summary>One JSON file per profile in %AppData%\DocumentLink\Profiles\Modules\&lt;module&gt;; import / export to any folder (e.g. a team share).</summary>
public static class ModuleProfileStore
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Settable for tests.</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DocumentLink", "Profiles", "Modules");

    private static string Dir(string module) => Path.Combine(Folder, module);
    private static string PathFor(string module, string name) => Path.Combine(Dir(module), name + ".json");

    public static bool Exists(string module, string name) => File.Exists(PathFor(module, name));

    public static string? Validate(string module, string name, bool mustBeNew) =>
        ProfileStore.CheckName(name) ?? (mustBeNew && Exists(module, name) ? $"A profile named '{name}' already exists." : null);

    public static string UniqueName(string module, string name)
    {
        if (!Exists(module, name)) return name;
        for (var i = 2; ; i++) if (!Exists(module, $"{name} ({i})")) return $"{name} ({i})";
    }

    public static List<ModuleProfile> LoadAll(string module)
    {
        var result = new List<ModuleProfile>();
        if (!Directory.Exists(Dir(module))) return result;
        foreach (var file in Directory.EnumerateFiles(Dir(module), "*.json"))
        {
            try
            {
                var p = JsonSerializer.Deserialize<ModuleProfile>(File.ReadAllText(file), Json);
                if (p is null) continue;
                p.Name = Path.GetFileNameWithoutExtension(file); // the file name is the identity
                p.Module = module;
                result.Add(p);
            }
            catch (Exception ex) when (ex is JsonException or IOException) { Log.Info($"Profile {file} skipped: {ex.Message}"); }
        }
        return result.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void Save(ModuleProfile p)
    {
        if (Validate(p.Module, p.Name, mustBeNew: false) is { } error) throw new ArgumentException(error);
        Directory.CreateDirectory(Dir(p.Module));
        File.WriteAllText(PathFor(p.Module, p.Name), JsonSerializer.Serialize(p, Json));
    }

    public static void Delete(string module, string name)
    {
        var path = PathFor(module, name);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Reads a profile file from anywhere; it must belong to <paramref name="module"/>. Not saved yet.</summary>
    public static ModuleProfile Import(string module, string file)
    {
        ModuleProfile? p;
        try { p = JsonSerializer.Deserialize<ModuleProfile>(File.ReadAllText(file), Json); }
        catch (JsonException ex) { throw new InvalidDataException("The selected file is not a DocumentLink profile.", ex); }
        if (p is null || p.Module.Length == 0) throw new InvalidDataException("The selected file is not a DocumentLink profile.");
        if (p.Module != module) throw new InvalidDataException($"This profile is for the {p.Module} window, not {module}.");
        if (ProfileStore.CheckName(p.Name) is not null) p.Name = Path.GetFileNameWithoutExtension(file);
        if (ProfileStore.CheckName(p.Name) is not null) p.Name = "Imported profile";
        return p;
    }

    public static void Export(ModuleProfile p, string file) => File.WriteAllText(file, JsonSerializer.Serialize(p, Json));
}
