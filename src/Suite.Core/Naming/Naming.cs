using System.Text.RegularExpressions;

namespace DocumentLink.Core.Naming;

/// <summary>Prefix / suffix / find → replace (plain or regex, match case) for batch renames (docs/suite/50 cl. 3).</summary>
public sealed class RenameRule
{
    public string Prefix { get; init; } = "";
    public string Suffix { get; init; } = "";
    public string Find { get; init; } = "";
    public string Replace { get; init; } = "";
    public bool UseRegex { get; init; }
    public bool MatchCase { get; init; }

    /// <summary>Applies the rule. Prefix / suffix are not added twice. Throws <see cref="ArgumentException"/> for an invalid regex.</summary>
    public string Apply(string name)
    {
        var result = name ?? "";
        if (Find.Length > 0)
        {
            var options = MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase;
            result = UseRegex
                ? Regex.Replace(result, Find, Replace, options)
                : Regex.Replace(result, Regex.Escape(Find), Replace.Replace("$", "$$"), options);
        }
        if (Prefix.Length > 0 && !result.StartsWith(Prefix, StringComparison.Ordinal)) result = Prefix + result;
        if (Suffix.Length > 0 && !result.EndsWith(Suffix, StringComparison.Ordinal)) result += Suffix;
        return result;
    }
}

/// <summary>Name checks shared by every module: forbidden characters, empty, duplicates.</summary>
public static class NameRules
{
    /// <summary>Characters Revit refuses in names of views, sheets, families, types and parameters.</summary>
    public const string Forbidden = "\\:{}[]|;<>?`~";

    /// <summary>Returns an error message, or "" when the name is valid.</summary>
    public static string Check(string? name)
    {
        if (name is null || name.Trim().Length == 0) return "name is empty";
        if (name != name.Trim()) return "name starts or ends with a space";
        var bad = name.Where(c => Forbidden.IndexOf(c) >= 0).Distinct().ToArray();
        return bad.Length == 0 ? "" : $"name contains {string.Join(" ", bad.Select(c => c.ToString()))}";
    }

    /// <summary>Names that occur more than once in <paramref name="names"/> or also in <paramref name="taken"/> (case-insensitive, like Revit).</summary>
    public static HashSet<string> Duplicates(IEnumerable<string> names, IEnumerable<string>? taken = null)
    {
        var seen = new HashSet<string>(taken ?? Enumerable.Empty<string>(), StringComparer.OrdinalIgnoreCase);
        var counts = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var n in names) counts[n] = counts.TryGetValue(n, out var c) ? c + 1 : 1;
        return new HashSet<string>(counts.Where(kv => kv.Value > 1 || seen.Contains(kv.Key)).Select(kv => kv.Key),
            StringComparer.OrdinalIgnoreCase);
    }
}
