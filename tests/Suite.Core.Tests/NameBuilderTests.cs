using DocumentLink.Core.Naming;
using Xunit;

namespace DocumentLink.Tests;

public class NameBuilderTests
{
    private static readonly NameRecipe Recipe = new()
    {
        Tokens =
        {
            new NameToken { Kind = TokenKind.Field, Value = "Level" },
            new NameToken { Kind = TokenKind.Text, Value = " - " },
            new NameToken { Kind = TokenKind.Field, Value = "Discipline" },
            new NameToken { Kind = TokenKind.Text, Value = " " },
            new NameToken { Kind = TokenKind.Counter, Start = 10, Step = 5, Digits = 3 },
        },
    };

    [Fact]
    public void Builds_fields_text_and_padded_counter()
    {
        var row = new Dictionary<string, string> { ["Level"] = "L01", ["Discipline"] = "Mechanical" };
        Assert.Equal("L01 - Mechanical 010", Recipe.Build(f => row.TryGetValue(f, out var v) ? v : null, 0));
        Assert.Equal("L01 - Mechanical 025", Recipe.Build(f => row.TryGetValue(f, out var v) ? v : null, 3));
    }

    [Fact]
    public void Missing_field_is_empty_and_result_trimmed()
    {
        var r = new NameRecipe { Tokens = { new NameToken { Kind = TokenKind.Field, Value = "X" }, new NameToken { Kind = TokenKind.Text, Value = " A " } } };
        Assert.Equal("A", r.Build(_ => null, 0));
    }

    [Fact]
    public void Counter_without_padding()
    {
        var r = new NameRecipe { Tokens = { new NameToken { Kind = TokenKind.Counter, Start = 1, Step = 1, Digits = 0 } } };
        Assert.Equal("12", r.Build(_ => null, 11));
    }
}
