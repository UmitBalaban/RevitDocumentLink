using DocumentLink.Core.Excel;
using Xunit;

namespace DocumentLink.Tests;

public class ScheduleExcelTests
{
    [Theory]
    [InlineData("3000 mm", 3000)]
    [InlineData("12.5 m²", 12.5)]
    [InlineData("1,250.5", 1250.5)]
    [InlineData("12,5", 12.5)]
    [InlineData("-4 kPa", -4)]
    public void Number_drops_unit_symbols(string text, double expected) => Assert.Equal(expected, ScheduleExcel.Number(text));

    [Theory]
    [InlineData("Level 1")]
    [InlineData("W-01")]
    [InlineData("")]
    public void Number_leaves_text_alone(string text) => Assert.Null(ScheduleExcel.Number(text));
}
