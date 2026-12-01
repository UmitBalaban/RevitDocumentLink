using System.Text.Json;
using System.Text.Json.Serialization;
using DocumentLink.Core.Models;

namespace DocumentLink.Infrastructure;

/// <summary>Saves profiles as one JSON file each in %AppData%\DocumentLink\Profiles (01 §4).</summary>
public static class ProfileStore
{
    // 01 §4 plus the characters Windows does not allow in file names
    private static readonly char[] Forbidden = { '\\', ':', '{', '}', '[', ']', '|', ';', '<', '>', '?', '`', '~', '/', '*', '"' };
    private const int MaxNameLength = 80;

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() }, // still reads the numbers older files used
    };

    /// <summary>Settable for tests.</summary>
    public static string Folder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DocumentLink", "Profiles");

    /// <summary>Name rules shared by all profile stores (empty, length, characters Windows and Revit refuse); null = fine.</summary>
    public static string? CheckName(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Profile name can't be empty.";
        if (name != name.Trim()) return "Profile name can't start or end with a space.";
        if (name.Length > MaxNameLength) return $"Profile name can't be longer than {MaxNameLength} characters.";
        if (name.IndexOfAny(Forbidden) >= 0 || name.Any(char.IsControl))
            return "Profile name can't contain \\ / : * ? \" < > | { } [ ] ; ` ~";
        if (name.EndsWith(".")) return "Profile name can't end with a dot.";
        return null;
    }

    /// <param name="except">Name that may be reused (the profile being renamed).</param>
    public static string? Validate(string name, bool mustBeNew, string? except = null)
    {
        if (string.IsNullOrWhiteSpace(name)) return "Profile name can't be empty.";
        if (name != name.Trim()) return "Profile name can't start or end with a space.";
        if (name.Length > MaxNameLength) return $"Profile name can't be longer than {MaxNameLength} characters.";
        if (name.IndexOfAny(Forbidden) >= 0 || name.Any(char.IsControl))
            return "Profile name can't contain \\ / : * ? \" < > | { } [ ] ; ` ~";
        if (name.EndsWith(".")) return "Profile name can't end with a dot.";
        var sameAsExcept = except is not null && string.Equals(name, except, StringComparison.OrdinalIgnoreCase);
        if (mustBeNew && !sameAsExcept && Exists(name)) return $"A profile named '{name}' already exists.";
        return null;
    }

    public static bool Exists(string name) => File.Exists(PathFor(name));

    /// <summary>"Name", or "Name (2)", "Name (3)"… — the first name not taken yet.</summary>
    public static string UniqueName(string name)
    {
        if (!Exists(name)) return name;
        for (int i = 2; ; i++)
        {
            var candidate = $"{name} ({i})";
            if (!Exists(candidate)) return candidate;
        }
    }

    public static IReadOnlyList<Profile> LoadAll()
    {
        if (!Directory.Exists(Folder)) return Array.Empty<Profile>();
        var list = new List<Profile>();
        foreach (var file in Directory.EnumerateFiles(Folder, "*.json"))
        {
            try
            {
                var p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file), Json);
                if (p is null) continue;
                p.Name = Path.GetFileNameWithoutExtension(file); // the file name is the identity
                list.Add(p);
            }
            catch (Exception ex) { Log.Error($"Invalid profile file {file}", ex); }
        }
        return list.OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static void Save(Profile profile)
    {
        var error = Validate(profile.Name, mustBeNew: false);
        if (error is not null) throw new ArgumentException(error);
        Directory.CreateDirectory(Folder);
        profile.Format = Profile.CurrentFormat;
        if (profile.ParameterKeys is not null && profile.Parameters.Count == 0) profile.Parameters = profile.AllParameters().ToList();
        profile.ParameterKeys = null;
        File.WriteAllText(PathFor(profile.Name), JsonSerializer.Serialize(profile, Json));
    }

    /// <summary>Writes the profile under its new name, then removes the old file.</summary>
    public static void Rename(Profile profile, string newName)
    {
        var error = Validate(newName, mustBeNew: true, except: profile.Name);
        if (error is not null) throw new ArgumentException(error);
        var oldPath = PathFor(profile.Name);
        profile.Name = newName;
        Save(profile);
        // case-only rename: same file on Windows, already overwritten
        if (!string.Equals(oldPath, PathFor(newName), StringComparison.OrdinalIgnoreCase) && File.Exists(oldPath)) File.Delete(oldPath);
    }

    public static void Delete(string name)
    {
        var path = PathFor(name);
        if (File.Exists(path)) File.Delete(path);
    }

    /// <summary>Reads a profile file from anywhere. The name comes from the file; an invalid name becomes "Imported profile".</summary>
    public static Profile Import(string file)
    {
        Profile? p;
        try { p = JsonSerializer.Deserialize<Profile>(File.ReadAllText(file), Json); }
        catch (JsonException ex) { throw new InvalidDataException("The selected file is not a valid DocumentLink profile.", ex); }
        if (p is null || (p.Sources.Count == 0 && !p.AllParameters().Any()))
            throw new InvalidDataException("The selected file is not a valid DocumentLink profile.");
        if (Validate(p.Name, mustBeNew: false) is not null) p.Name = "Imported profile";
        return p;
    }

    public static void Export(Profile profile, string file)
    {
        if (profile.Parameters.Count == 0) profile.Parameters = profile.AllParameters().ToList();
        profile.ParameterKeys = null;
        File.WriteAllText(file, JsonSerializer.Serialize(profile, Json));
    }

    private static string PathFor(string name) => Path.Combine(Folder, name + ".json");
}
