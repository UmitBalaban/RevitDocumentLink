using DocumentLink.Core.Naming;
using Xunit;

namespace DocumentLink.Tests;

public class SheetNumbersTests
{
    [Theory]
    [InlineData("A-101", 2, "A-102|A-103")]
    [InlineData("A-099", 1, "A-100")]
    [InlineData("A-101a", 1, "A-102a")]
    [InlineData("GA", 2, "GA-1|GA-2")]
    [InlineData("", 1, "1")]
    public void Next_counts_the_last_digit_run(string source, int count, string expected) =>
        Assert.Equal(expected.Split('|'), SheetNumbers.Next(source, count, new HashSet<string> { source }));

    [Fact]
    public void Next_skips_taken_numbers_and_reserves_its_own()
    {
        var taken = new HashSet<string> { "A-101", "A-102", "A-104" };
        Assert.Equal(new[] { "A-103", "A-105" }, SheetNumbers.Next("A-101", 2, taken));
        Assert.Equal(new[] { "A-106" }, SheetNumbers.Next("A-101", 1, taken));
    }
}
