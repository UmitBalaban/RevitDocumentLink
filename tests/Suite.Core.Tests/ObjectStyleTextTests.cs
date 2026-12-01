using DocumentLink.Core.Models;
using Xunit;

namespace DocumentLink.Tests;

public class ObjectStyleTextTests
{
    [Theory]
    [InlineData("RGB 000-128-255")]
    [InlineData("0,128,255")]
    [InlineData("0 128 255")]
    [InlineData("#0080FF")]
    public void Colors_parse(string text) => Assert.Equal(((byte)0, (byte)128, (byte)255), ObjectStyleText.ParseColor(text));

    [Theory]
    [InlineData("red")]
    [InlineData("300,0,0")]
    [InlineData("1,2")]
    public void Bad_colors_are_null(string text) => Assert.Null(ObjectStyleText.ParseColor(text));

    [Fact]
    public void Color_text_and_weights()
    {
        Assert.Equal("RGB 000-128-255", ObjectStyleText.Color(0, 128, 255));
        Assert.True(ObjectStyleText.TryWeight("16", out var w) && w == 16);
        Assert.True(ObjectStyleText.TryWeight("", out var none) && none is null);
        Assert.False(ObjectStyleText.TryWeight("17", out _));
    }
}

public class ObjectStyleTableTests
{
    [Fact]
    public void Round_trip_through_the_grid()
    {
        var rows = new[]
        {
            new ObjectStyleRow { Id = -2000011, Kind = "Model", Category = "Walls", Projection = 1, Cut = 3, HasCut = true, Color = "RGB 000-000-000", Pattern = "Solid", Material = "Concrete", HasMaterial = true },
            new ObjectStyleRow { Id = 55, Kind = "Annotation", Category = "Grids", Subcategory = "Head", Projection = 2, Color = "RGB 255-000-000", Pattern = "Dash" },
        };
        var (cols, data) = ObjectStyleTable.ToGrid(rows, new[] { "Solid", "Dash" }, new[] { "Concrete" });
        Assert.Equal(9, cols.Count);
        Assert.Equal("", data[1][5]); // no cut
        var dicts = data.Select(d => cols.Select((c, i) => (c.Header, d[i])).ToDictionary(p => p.Header, p => p.Item2)).ToList();
        dicts[0][ObjectStyleTable.HCut] = "20";
        var (back, problems) = ObjectStyleTable.FromGrid(dicts);
        Assert.Equal(2, back.Count);
        Assert.Null(back[0].Cut);
        Assert.Single(problems);
        Assert.Equal("Dash", back[1].Pattern);
    }
}
