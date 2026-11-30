using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Sheets;
using Xunit;

namespace DocumentLink.Tests;

public class AssignmentsTests
{
    private static readonly List<PlaceableView> Views = Assignments.WithLabels(new[]
    {
        new PlaceableView(1, "Level 1", "Floor Plan", ViewKind.View),
        new PlaceableView(2, "Level 1", "Ceiling Plan", ViewKind.View),
        new PlaceableView(3, "Section A", "Section", ViewKind.View),
        new PlaceableView(4, "Key", "Legend", ViewKind.Legend),
        new PlaceableView(5, "Doors", "Schedule", ViewKind.Schedule),
    });
    private static Dictionary<long, PlaceableView> ById => Views.ToDictionary(v => v.Id);

    private static List<SheetAssignment> Sheets() => new()
    {
        new() { SheetId = 10, Number = "A-101", Original = new() { 1, 4 }, Views = new() { 1, 4 } },
        new() { SheetId = 11, Number = "A-102", Original = new() { 3 }, Views = new() { 3 } },
        new() { SheetId = 12, Number = "A-103" },
    };

    [Fact]
    public void Shared_names_get_the_view_type_in_the_label()
    {
        Assert.Equal(new[] { "Floor Plan: Level 1", "Ceiling Plan: Level 1", "Section A", "Key", "Doors" }, Views.Select(v => v.Label));
    }

    [Fact]
    public void Legends_and_schedules_repeat_views_do_not()
    {
        var s = Sheets();
        s[2].Views = new() { 4, 5, 3 };   // legend + schedule fine, Section A is on A-102
        s[1].Views.Add(5);
        var c = Assignments.Conflicts(s, ById, duplicateIfPlaced: false);
        Assert.Equal(new[] { 12L }, c.Keys);
        Assert.Contains("Section A is also on A-102", c[12]);
        Assert.Empty(Assignments.Conflicts(s, ById, duplicateIfPlaced: true));
    }

    [Fact]
    public void Moving_a_view_is_not_a_conflict()
    {
        var s = Sheets();
        s[1].Views.Remove(3);
        s[2].Views.Add(3);
        Assert.Empty(Assignments.Conflicts(s, ById, false));
        Assert.Equal(new[] { 3L }, s[2].Added);
        Assert.Equal(new[] { 3L }, s[1].Removed);
    }

    [Fact]
    public void Import_reads_labels_unique_names_and_reports_unknown_rows()
    {
        var s = Sheets();
        var errors = Assignments.Import(new[]
        {
            ("A-103", "Ceiling Plan: Level 1; Key;Doors"),
            ("A-101", ""),
            ("A-102", "Level 1; Section A"),   // ambiguous name
            ("Z-999", "Key"),
        }, s, Views);
        Assert.Equal(new long[] { 2, 4, 5 }, s[2].Views);
        Assert.Empty(s[0].Views);
        Assert.Equal(new long[] { 3 }, s[1].Views);   // skipped row stays
        Assert.Equal(2, errors.Count);
        Assert.Contains(errors, e => e.StartsWith("A-102") && e.Contains("'Level 1'"));
        Assert.Contains(errors, e => e.StartsWith("Z-999"));
    }

    [Fact]
    public void Excel_round_trip_keeps_the_assignments()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_sv_{Guid.NewGuid():N}.xlsx");
        try
        {
            var s = Sheets();
            SheetViewsExcel.Write(path, s, Views);
            var rows = SheetViewsExcel.Read(path);
            Assert.Equal(("A-101", "Floor Plan: Level 1; Key"), rows[0]);
            var fresh = Sheets();
            fresh.ForEach(x => x.Views = new());
            Assert.Empty(Assignments.Import(rows, fresh, Views));
            Assert.Equal(s.Select(x => x.Views), fresh.Select(x => x.Views));
        }
        finally { File.Delete(path); }
    }
}
