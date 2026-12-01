using System.Text.Json;

namespace DocumentLink.Core.Families;

/// <summary>Conditions of a workset rule (FamilyReviser: equals / not equals / contains; we add begins / ends with).</summary>
public static class RuleOp
{
    public const string Equals_ = "equals", NotEquals = "not equals", Contains = "contains", BeginsWith = "begins with", EndsWith = "ends with";
    public static readonly string[] All = { Equals_, NotEquals, Contains, BeginsWith, EndsWith };
}

/// <summary>
/// One rule: <c>category ∈ Categories</c> (empty = any) AND <c>Field Op Value</c> → <see cref="Workset"/>
/// (docs/suite/40 cl. 2). Field = "Family name", "Type name" or a parameter name. Text compare ignores case.
/// </summary>
public sealed class WorksetRule
{
    public const string FamilyField = "Family name", TypeField = "Type name";
    public List<string> Categories { get; set; } = new();
    public string Field { get; set; } = FamilyField;
    public string Op { get; set; } = RuleOp.Contains;
    public string Value { get; set; } = "";
    public string Workset { get; set; } = "";
    /// <summary>Empty field/value = the rule matches every element of its categories.</summary>
    public bool Matches(string category, Func<string, string?> field)
    {
        if (Categories.Count > 0 && !Categories.Contains(category, StringComparer.OrdinalIgnoreCase)) return false;
        if (Value.Length == 0 && Op is RuleOp.Contains or RuleOp.BeginsWith or RuleOp.EndsWith) return true;
        var v = field(Field) ?? "";
        var cmp = StringComparison.OrdinalIgnoreCase;
        return Op switch
        {
            RuleOp.Equals_ => string.Equals(v, Value, cmp),
            RuleOp.NotEquals => !string.Equals(v, Value, cmp),
            RuleOp.Contains => v.IndexOf(Value, cmp) >= 0,
            RuleOp.BeginsWith => v.StartsWith(Value, cmp),
            RuleOp.EndsWith => v.EndsWith(Value, cmp),
            _ => false,
        };
    }

    public override string ToString() =>
        $"{(Categories.Count == 0 ? "any category" : string.Join(", ", Categories))}: {Field} {Op} \"{Value}\" → {Workset}";
}

/// <summary>An ordered rule list; the first matching rule wins. Saved as JSON (our format) to reuse across projects.</summary>
public sealed class WorksetRuleSet
{
    public int Format { get; set; } = 1;
    public string Name { get; set; } = "";
    public List<WorksetRule> Rules { get; set; } = new();

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Index of the first rule that matches, or -1.</summary>
    public int FirstMatch(string category, Func<string, string?> field)
    {
        for (var i = 0; i < Rules.Count; i++) if (Rules[i].Matches(category, field)) return i;
        return -1;
    }

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));

    public static WorksetRuleSet Load(string path)
    {
        try
        {
            var set = JsonSerializer.Deserialize<WorksetRuleSet>(File.ReadAllText(path), Json);
            if (set is null || set.Rules.Any(r => r.Workset.Length == 0 || !RuleOp.All.Contains(r.Op)))
                throw new InvalidDataException("The file is not a DocumentLink workset rule set.");
            return set;
        }
        catch (JsonException ex) { throw new InvalidDataException("The file is not a DocumentLink workset rule set.", ex); }
    }
}
