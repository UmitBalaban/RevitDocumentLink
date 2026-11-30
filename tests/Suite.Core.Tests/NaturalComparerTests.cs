using DocumentLink.Core.Naming;
using Xunit;

namespace DocumentLink.Tests;

public class NaturalComparerTests
{
    [Fact]
    public void Sheet_numbers_sort_like_people_read_them()
    {
        var list = new List<string> { "A-10", "A-1", "B-01", "A-002a", "A-002", "100", "20" };
        list.Sort(NaturalComparer.Instance);
        Assert.Equal(new[] { "20", "100", "A-1", "A-002", "A-002a", "A-10", "B-01" }, list);
    }
}
