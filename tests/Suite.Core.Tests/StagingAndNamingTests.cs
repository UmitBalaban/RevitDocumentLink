using DocumentLink.Core.Naming;
using DocumentLink.Core.Staging;
using Xunit;

namespace DocumentLink.Tests;

public class StagingAndNamingTests
{
    private sealed class Row : StagedRow
    {
        public Row(RowState s, string name) : base(s) => Init(nameof(Name), name);
        public string? Name { get => Get<string>(); set => Set(value); }
    }

    [Fact]
    public void Existing_row_becomes_modified_and_reverts()
    {
        var r = new Row(RowState.Existing, "A");
        Assert.Equal(RowState.Existing, r.State);
        r.Name = "B";
        Assert.Equal(RowState.Modified, r.State);
        r.Name = "A";
        Assert.Equal(RowState.Existing, r.State);
        r.Name = "C";
        r.RevertEdits();
        Assert.Equal("A", r.Name);
        Assert.Equal(RowState.Existing, r.State);
    }

    [Fact]
    public void New_row_stays_to_create_when_edited()
    {
        var r = new Row(RowState.ToCreate, "New");
        r.Name = "Other";
        Assert.Equal(RowState.ToCreate, r.State);
    }

    [Fact]
    public void Error_wins_and_clears()
    {
        var r = new Row(RowState.Existing, "A") { Error = "bad" };
        Assert.Equal(RowState.Error, r.State);
        r.Error = "";
        Assert.Equal(RowState.Existing, r.State);
    }

    [Fact]
    public void Delete_mark_and_accept_changes()
    {
        var r = new Row(RowState.Existing, "A");
        r.MarkDelete(true);
        Assert.Equal(RowState.ToDelete, r.State);
        r.MarkDelete(false);
        var n = new Row(RowState.ToCreate, "N");
        n.AcceptChanges();
        Assert.Equal(RowState.Existing, n.State);
        Assert.False(n.IsModified);
    }

    [Theory]
    [InlineData("Wall", "DL_", "", "", "", false, false, "DL_Wall")]
    [InlineData("DL_Wall", "DL_", "", "", "", false, false, "DL_Wall")]          // prefix not doubled
    [InlineData("Wall", "", "_x", "", "", false, false, "Wall_x")]
    [InlineData("Wall_x", "", "_x", "", "", false, false, "Wall_x")]             // suffix not doubled
    [InlineData("wall wall", "", "", "WALL", "Duct", false, false, "Duct Duct")] // case-insensitive
    [InlineData("wall", "", "", "WALL", "Duct", false, true, "wall")]            // match case
    [InlineData("Level 01", "", "", @"(\d+)", "L$1", true, false, "Level L01")]   // regex group
    [InlineData("a.b", "", "", ".", "$", false, false, "a$b")]                   // plain: no regex meaning
    public void Rename_rule(string name, string prefix, string suffix, string find, string replace, bool regex, bool matchCase, string expected)
    {
        var rule = new RenameRule { Prefix = prefix, Suffix = suffix, Find = find, Replace = replace, UseRegex = regex, MatchCase = matchCase };
        Assert.Equal(expected, rule.Apply(name));
    }

    [Theory]
    [InlineData("Good name", "")]
    [InlineData("", "name is empty")]
    [InlineData(" x", "name starts or ends with a space")]
    [InlineData("a:b{c}", "name contains : { }")]
    public void Name_check(string name, string expected) => Assert.Equal(expected, NameRules.Check(name));

    [Fact]
    public void Duplicates_inside_table_and_against_model()
    {
        var d = NameRules.Duplicates(new[] { "A", "a", "B", "C" }, new[] { "c" });
        Assert.True(d.SetEquals(new[] { "A", "C" }));
    }
}
