using System.Text.Json;
using System.Text.RegularExpressions;
using DocumentLink.Core.Naming;

namespace DocumentLink.Core.Families;

public static class Severity
{
    public const string Off = "Off";
    public const string Warning = "Warning";
    public const string Error = "Error";
    public static readonly string[] All = { Off, Warning, Error };
}

/// <summary>Status of a checked type, worst message wins.</summary>
public static class HealthStatus
{
    public const string NotChecked = "";
    public const string Ok = "OK";
    public const string Warning = "Warning";
    public const string Error = "Error";
    public const string CouldNotCheck = "Could not check";
}

/// <summary>One configurable check (docs/suite/40 cl. 5 "our extra checks"). <see cref="Value"/> is the limit / regex / list.</summary>
public sealed class HealthRule
{
    public string Key { get; set; } = "";
    public string Severity { get; set; } = Families.Severity.Warning;
    public string Value { get; set; } = "";
}

/// <summary>The health rules of a company standard; saved in module profiles.</summary>
public sealed class HealthRuleSet
{
    public const string RevitWarnings = "RevitWarnings";
    public const string SourceMissing = "SourceMissing";
    public const string NoParameters = "NoParameters";
    public const string NestedCount = "NestedCount";
    public const string ImportedCad = "ImportedCad";
    public const string InPlace = "InPlace";
    public const string UnusedType = "UnusedType";
    public const string RequiredShared = "RequiredShared";
    public const string Naming = "Naming";
    public const string FileSize = "FileSize";

    /// <summary>Key → (label, value hint) in display order.</summary>
    public static readonly (string Key, string Label, string Hint)[] Catalog =
    {
        (RevitWarnings, "Revit warnings in the family", ""),
        (SourceMissing, "Source file path missing / not found", ""),
        (NoParameters, "Family has no own parameters", ""),
        (NestedCount, "Nested families more than", "number"),
        (ImportedCad, "Imported CAD in the family", ""),
        (InPlace, "In-place families in the project", ""),
        (UnusedType, "Type without instances", ""),
        (RequiredShared, "Required shared parameters missing", "names, comma separated"),
        (Naming, "Family name does not match", "regular expression"),
        (FileSize, "File size over (MB)", "number"),
    };

    public List<HealthRule> Rules { get; set; } = new();

    public static HealthRuleSet Default() => new()
    {
        Rules =
        {
            new() { Key = RevitWarnings, Severity = Severity.Warning },
            new() { Key = SourceMissing, Severity = Severity.Off },
            new() { Key = NoParameters, Severity = Severity.Warning },
            new() { Key = NestedCount, Severity = Severity.Warning, Value = "10" },
            new() { Key = ImportedCad, Severity = Severity.Error },
            new() { Key = InPlace, Severity = Severity.Warning },
            new() { Key = UnusedType, Severity = Severity.Off },
            new() { Key = RequiredShared, Severity = Severity.Off },
            new() { Key = Naming, Severity = Severity.Off },
            new() { Key = FileSize, Severity = Severity.Warning, Value = "5" },
        },
    };

    public HealthRule Get(string key) => Rules.FirstOrDefault(r => r.Key == key) ?? Default().Rules.First(r => r.Key == key);

    /// <summary>Fills in rules a saved set does not know yet (older profile).</summary>
    public HealthRuleSet Complete()
    {
        foreach (var d in Default().Rules) if (Rules.All(r => r.Key != d.Key)) Rules.Add(d);
        return this;
    }

    public string ToJson() => JsonSerializer.Serialize(this);
    public static HealthRuleSet FromJson(string json) => (JsonSerializer.Deserialize<HealthRuleSet>(json) ?? Default()).Complete();
}

/// <summary>What a run read from one family document (filled in Revit, evaluated here).</summary>
public sealed class FamilyFacts
{
    public string Name { get; set; } = "";
    public string Category { get; set; } = "";
    public bool IsInPlace { get; set; }
    /// <summary>Set when the family could not be opened; nothing else is valid then.</summary>
    public string OpenError { get; set; } = "";
    public List<string> Warnings { get; set; } = new();
    public string StoredPath { get; set; } = "";
    public bool StoredPathExists { get; set; }
    public long FileSize { get; set; } = -1;
    public int OwnParameters { get; set; }
    public List<string> SharedParameters { get; set; } = new();
    public int NestedFamilies { get; set; }
    public int ImportedCad { get; set; }
    public bool CategoryValid { get; set; } = true;
}

public sealed record HealthMessage(string Severity, string Text);

public static class HealthEvaluator
{
    /// <summary>Messages for one type of <paramref name="f"/>. Built-in checks (category, type name, open) are always errors.</summary>
    public static List<HealthMessage> Evaluate(FamilyFacts f, string typeName, int instances, HealthRuleSet rules)
    {
        var m = new List<HealthMessage>();
        if (f.OpenError.Length > 0) return new() { new(Severity.Error, "Could not open the family: " + f.OpenError) };
        void Add(string key, string text) { var s = rules.Get(key).Severity; if (s != Severity.Off) m.Add(new(s, text)); }

        if (!f.CategoryValid) m.Add(new(Severity.Error, "Family category is not valid"));
        if (NameRules.Check(typeName) is { Length: > 0 } bad) m.Add(new(Severity.Error, $"Type name: {bad}"));
        if (f.IsInPlace) { Add(HealthRuleSet.InPlace, "In-place family"); return m; }

        foreach (var w in f.Warnings) Add(HealthRuleSet.RevitWarnings, "Revit warning: " + w);
        if (f.StoredPath.Length == 0) Add(HealthRuleSet.SourceMissing, "No source file path stored");
        else if (!f.StoredPathExists) Add(HealthRuleSet.SourceMissing, "Source file not found: " + f.StoredPath);
        if (f.OwnParameters == 0) Add(HealthRuleSet.NoParameters, "Family has no own parameters");
        if (Number(rules.Get(HealthRuleSet.NestedCount).Value) is { } nested && f.NestedFamilies > nested)
            Add(HealthRuleSet.NestedCount, $"{f.NestedFamilies} nested families (limit {nested:0})");
        if (f.ImportedCad > 0) Add(HealthRuleSet.ImportedCad, $"{f.ImportedCad} imported CAD instance(s)");
        if (instances == 0) Add(HealthRuleSet.UnusedType, "Type has no instances in the project");

        var required = rules.Get(HealthRuleSet.RequiredShared).Value.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        var missing = required.Where(r => !f.SharedParameters.Contains(r, StringComparer.OrdinalIgnoreCase)).ToList();
        if (missing.Count > 0) Add(HealthRuleSet.RequiredShared, "Missing shared parameters: " + string.Join(", ", missing));

        var pattern = rules.Get(HealthRuleSet.Naming).Value;
        if (pattern.Length > 0 && rules.Get(HealthRuleSet.Naming).Severity != Severity.Off)
        {
            try { if (!Regex.IsMatch(f.Name, pattern, RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1))) Add(HealthRuleSet.Naming, $"Family name does not match {pattern}"); }
            catch (ArgumentException) { m.Add(new(Severity.Warning, $"Naming rule is not a valid regular expression: {pattern}")); }
        }
        if (Number(rules.Get(HealthRuleSet.FileSize).Value) is { } mb && f.FileSize > mb * 1024 * 1024)
            Add(HealthRuleSet.FileSize, $"File size {f.FileSize / 1048576.0:0.0} MB (limit {mb:0.#} MB)");
        return m;
    }

    public static string Status(IReadOnlyCollection<HealthMessage> messages, bool couldNotOpen = false) =>
        couldNotOpen ? HealthStatus.CouldNotCheck
        : messages.Any(x => x.Severity == Severity.Error) ? HealthStatus.Error
        : messages.Any(x => x.Severity == Severity.Warning) ? HealthStatus.Warning
        : HealthStatus.Ok;

    private static double? Number(string s) =>
        double.TryParse(s.Trim().Replace(',', '.'), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : null;
}

/// <summary>A type row of the Health tab (Revit-free).</summary>
public sealed record HealthTypeInfo(long FamilyId, long TypeId, string Category, string FamilyName, string TypeName, int Instances, bool IsInPlace);
