using DocumentLink.Core.Families;
using Xunit;

namespace DocumentLink.Tests;

public class WorksetRulesTests
{
    private static Func<string, string?> Fields(string family, string type, string mark = "") => f => f switch
    {
        WorksetRule.FamilyField => family, WorksetRule.TypeField => type, "Mark" => mark, _ => null,
    };

    private static WorksetRuleSet Set() => new()
    {
        Rules =
        {
            new() { Categories = { "Doors" }, Field = WorksetRule.FamilyField, Op = RuleOp.BeginsWith, Value = "fire", Workset = "Fire doors" },
            new() { Categories = { "Doors", "Windows" }, Workset = "Openings" },                 // any door / window
            new() { Field = "Mark", Op = RuleOp.Equals_, Value = "X1", Workset = "Marked" },
            new() { Field = WorksetRule.TypeField, Op = RuleOp.NotEquals, Value = "Generic", Workset = "Other" },
        },
    };

    [Theory]
    [InlineData("Doors", "FIRE Door 60", "900", "", 0)]       // first rule wins, case-insensitive
    [InlineData("Doors", "Single", "900", "", 1)]
    [InlineData("Windows", "Fixed", "1200", "", 1)]
    [InlineData("Walls", "Basic Wall", "W1", "X1", 2)]          // any category, parameter field
    [InlineData("Walls", "Basic Wall", "W1", "", 3)]
    [InlineData("Walls", "Basic Wall", "generic", "", -1)]      // not equals is case-insensitive too
    public void First_matching_rule_wins(string category, string family, string type, string mark, int expected) =>
        Assert.Equal(expected, Set().FirstMatch(category, Fields(family, type, mark)));

    [Fact]
    public void Ends_with_and_contains()
    {
        var r = new WorksetRule { Field = WorksetRule.TypeField, Op = RuleOp.EndsWith, Value = "mm", Workset = "W" };
        Assert.True(r.Matches("Walls", Fields("", "200mm")));
        Assert.False(r.Matches("Walls", Fields("", "200 m")));
        r.Op = RuleOp.Contains; r.Value = "00";
        Assert.True(r.Matches("Walls", Fields("", "200 m")));
    }

    [Fact]
    public void Save_and_load_round_trip_and_reject_foreign_files()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_rules_{Guid.NewGuid():N}.json");
        try
        {
            var set = Set();
            set.Name = "Office";
            set.Save(path);
            var back = WorksetRuleSet.Load(path);
            Assert.Equal("Office", back.Name);
            Assert.Equal(4, back.Rules.Count);
            Assert.Equal(new[] { "Doors", "Windows" }, back.Rules[1].Categories);
            File.WriteAllText(path, "{\"Rules\":[{\"Op\":\"bogus\",\"Workset\":\"A\"}]}");
            Assert.Throws<InvalidDataException>(() => WorksetRuleSet.Load(path));
            File.WriteAllText(path, "no json");
            Assert.Throws<InvalidDataException>(() => WorksetRuleSet.Load(path));
        }
        finally { File.Delete(path); }
    }
}
