using DocumentLink.Core;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using Xunit;

namespace DocumentLink.Tests;

public sealed class ChangeRulesTests
{
    private static readonly ParamKey FireRating = new(ParamScope.Type, ParamOrigin.BuiltIn, "FIRE_RATING");
    private static readonly ParamKey Mark = new(ParamScope.Instance, ParamOrigin.BuiltIn, "ALL_MODEL_MARK");

    private static CellChange Change(ParamKey key, long typeId, long elementId, string newValue, ChangeStatus status = ChangeStatus.WillApply) => new()
    {
        Sheet = "Doors", UniqueId = $"u{elementId}", ElementId = elementId, TypeName = $"Door: T{typeId}",
        Key = key, ParameterName = key.Id, OldValue = "", NewValue = newValue, TargetTypeId = typeId,
        Status = status, IsSelected = status == ChangeStatus.WillApply,
    };

    private static TypeCell Cell(long typeId, string value) => new(FireRating.ToString(), typeId, value);

    [Fact]
    public void All_rows_of_a_type_agree_gives_one_type_change()
    {
        var changes = new[] { Change(FireRating, 1, 10, "60"), Change(FireRating, 1, 11, "60"), Change(FireRating, 1, 12, "60") };
        var cells = new[] { Cell(1, "60"), Cell(1, "60"), Cell(1, "60") };

        var result = ChangeRules.ApplyTypeRule(changes, cells);

        var only = Assert.Single(result);
        Assert.Equal(ChangeStatus.WillApply, only.Status);
        Assert.Equal(3, only.ElementCount);
        Assert.Equal("type · 3 elements", only.Reason);
    }

    [Fact]
    public void One_row_of_a_type_edited_is_a_conflict()
    {
        // 3 doors of type 2, only one was edited – the others still carry the old value
        var changes = new[] { Change(FireRating, 2, 20, "90") };
        var cells = new[] { Cell(2, "90"), Cell(2, "30"), Cell(2, "30") };

        var result = ChangeRules.ApplyTypeRule(changes, cells);

        var c = Assert.Single(result);
        Assert.Equal(ChangeStatus.Error, c.Status);
        Assert.False(c.IsSelected);
        Assert.Contains("different values", c.Reason);
    }

    [Fact]
    public void Types_are_judged_separately_and_instance_changes_pass_through()
    {
        var changes = new[]
        {
            Change(FireRating, 1, 10, "60"), Change(FireRating, 1, 11, "60"),
            Change(FireRating, 2, 20, "90"),
            Change(Mark, 2, 20, "D-01"),
        };
        var cells = new[] { Cell(1, "60"), Cell(1, "60"), Cell(2, "90"), Cell(2, "30") };

        var result = ChangeRules.ApplyTypeRule(changes, cells);

        Assert.Equal(3, result.Count);
        Assert.Equal(ChangeStatus.WillApply, result.Single(c => c.TargetTypeId == 1).Status);
        Assert.Equal(ChangeStatus.Error, result.Single(c => c.Key == FireRating && c.TargetTypeId == 2).Status);
        Assert.Equal(ChangeStatus.WillApply, result.Single(c => c.Key == Mark).Status);
    }

    [Fact]
    public void Errors_found_earlier_are_kept_as_they_are()
    {
        var bad = Change(FireRating, 3, 30, "x", ChangeStatus.Error);
        bad.Reason = "read-only parameter";

        var result = ChangeRules.ApplyTypeRule(new[] { bad }, Array.Empty<TypeCell>());

        Assert.Equal("read-only parameter", Assert.Single(result).Reason);
    }

    [Theory]
    [InlineData("A", "A ", "leading or trailing space")]
    [InlineData("A", " A", "leading or trailing space")]
    [InlineData("A", "", "value will be cleared")]
    [InlineData("A", "B", null)]
    [InlineData("", "B", null)]
    public void Suspicious_values_are_flagged(string oldValue, string newValue, string? expected)
    {
        Assert.Equal(expected, ChangeRules.Suspicious(oldValue, newValue));
    }

    [Fact]
    public void Report_marks_applied_skipped_failed_and_blocked()
    {
        var applied = Change(Mark, 1, 1, "A");
        var skipped = Change(Mark, 1, 2, "B", ChangeStatus.Warning);
        var failed = Change(Mark, 1, 3, "C");
        failed.Status = ChangeStatus.Error; // Revit refused it during apply
        var blocked = Change(Mark, 1, 4, "D", ChangeStatus.Error);

        var text = ReportWriter.ToText(new[] { applied, skipped, failed, blocked }, "summary");

        var lines = text.Split(Environment.NewLine);
        Assert.Contains("\tApplied\t", lines[3]);
        Assert.Contains("\tSkipped\t", lines[4]);
        Assert.Contains("\tFailed\t", lines[5]);
        Assert.Contains("\tNot applied\t", lines[6]);
    }

    [Fact]
    public void Ticking_a_change_raises_property_changed()
    {
        var c = Change(Mark, 1, 1, "A");
        var raised = new List<string?>();
        c.PropertyChanged += (_, e) => raised.Add(e.PropertyName);

        c.IsSelected = false;
        c.Status = ChangeStatus.Error;

        Assert.Contains(nameof(CellChange.IsSelected), raised);
        Assert.Contains(nameof(CellChange.StatusText), raised);
        Assert.Contains(nameof(CellChange.CanSelect), raised);
    }
}
