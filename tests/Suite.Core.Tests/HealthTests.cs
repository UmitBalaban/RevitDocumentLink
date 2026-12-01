using DocumentLink.Core.Families;
using Xunit;

namespace DocumentLink.Tests;

public class HealthTests
{
    private static FamilyFacts Good() => new()
    {
        Name = "ARC_Door", Category = "Doors", StoredPath = @"C:\lib\ARC_Door.rfa", StoredPathExists = true, FileSize = 400_000,
        OwnParameters = 3, SharedParameters = { "Fire Rating" },
    };

    [Fact]
    public void Clean_family_is_ok()
    {
        var m = HealthEvaluator.Evaluate(Good(), "900", 2, HealthRuleSet.Default());
        Assert.Empty(m);
        Assert.Equal(HealthStatus.Ok, HealthEvaluator.Status(m));
    }

    [Fact]
    public void Warnings_cad_and_size_follow_rule_severity()
    {
        var f = Good();
        f.Warnings.Add("Highlighted lines overlap.");
        f.ImportedCad = 1;
        f.FileSize = 6 * 1024 * 1024;
        var m = HealthEvaluator.Evaluate(f, "900", 1, HealthRuleSet.Default());
        Assert.Equal(3, m.Count);
        Assert.Equal(HealthStatus.Error, HealthEvaluator.Status(m)); // imported CAD is an error by default

        var rules = HealthRuleSet.Default();
        rules.Get(HealthRuleSet.ImportedCad).Severity = Severity.Off;
        Assert.Equal(HealthStatus.Warning, HealthEvaluator.Status(HealthEvaluator.Evaluate(f, "900", 1, rules)));
    }

    [Fact]
    public void Configurable_rules_naming_required_shared_unused_nested()
    {
        var rules = HealthRuleSet.Default();
        rules.Get(HealthRuleSet.Naming).Severity = Severity.Error;
        rules.Get(HealthRuleSet.Naming).Value = "^(ARC|STR)_";
        rules.Get(HealthRuleSet.RequiredShared).Severity = Severity.Warning;
        rules.Get(HealthRuleSet.RequiredShared).Value = "Fire Rating, Manufacturer";
        rules.Get(HealthRuleSet.UnusedType).Severity = Severity.Warning;
        rules.Get(HealthRuleSet.NestedCount).Value = "2";
        var f = Good();
        f.Name = "Door_X";
        f.NestedFamilies = 3;
        var m = HealthEvaluator.Evaluate(f, "900", 0, rules).Select(x => x.Text).ToList();
        Assert.Contains(m, t => t.StartsWith("Family name does not match"));
        Assert.Contains("Missing shared parameters: Manufacturer", m);
        Assert.Contains("Type has no instances in the project", m);
        Assert.Contains("3 nested families (limit 2)", m);
    }

    [Fact]
    public void Open_error_bad_type_name_and_in_place()
    {
        Assert.Equal(HealthStatus.Error, HealthEvaluator.Status(HealthEvaluator.Evaluate(new FamilyFacts { OpenError = "x" }, "T", 1, HealthRuleSet.Default())));
        Assert.Contains(HealthEvaluator.Evaluate(Good(), "A:B", 1, HealthRuleSet.Default()), x => x.Severity == Severity.Error);
        var inPlace = HealthEvaluator.Evaluate(new FamilyFacts { Name = "IP", IsInPlace = true }, "IP", 1, HealthRuleSet.Default());
        Assert.Equal(new[] { "In-place family" }, inPlace.Select(x => x.Text).ToArray());
    }

    [Fact]
    public void Rule_set_round_trips_and_completes_old_sets()
    {
        var json = new HealthRuleSet { Rules = { new() { Key = HealthRuleSet.Naming, Severity = Severity.Error, Value = "^X" } } }.ToJson();
        var back = HealthRuleSet.FromJson(json);
        Assert.Equal("^X", back.Get(HealthRuleSet.Naming).Value);
        Assert.Equal(HealthRuleSet.Catalog.Length, back.Rules.Count);
    }
}
