using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Elements tab (types) and Schedules tab (schedules, fields, one sheet per schedule).</summary>
public class SourceListTests
{
    private Application _app = null!;
    private Document _doc = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        _doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
    }

    [OneTimeTearDown]
    public void TearDown() => _doc?.Close(false);

    [Test]
    public void Elements_ListTypes_GroupsTypesByCategoryWithInstanceCounts()
    {
        var items = Timing.Measure(nameof(Elements_ListTypes_GroupsTypesByCategoryWithInstanceCounts), "list",
            () => ElementSource.ListTypes(_doc, new FilteredElementCollector(_doc).WhereElementIsNotElementType()));

        var wallsName = Category.GetCategory(_doc, BuiltInCategory.OST_Walls).Name;
        var walls = items.Where(i => i.Group == wallsName).ToList();
        Assert.That(walls.Count, Is.EqualTo(1), "one wall type");
        Assert.That(walls[0].Count, Is.EqualTo(Fixtures.Levels * Fixtures.WallsPerLevel), "instances of the wall type");
        Assert.That(walls[0].Name, Does.Contain(": "), "shown as 'Family: Type'");
        Assert.That(items.Select(i => i.Group), Is.Ordered.Using((IComparer<string>)StringComparer.CurrentCultureIgnoreCase));
    }

    [Test]
    public void Schedules_ListSchedules_FindsTheWallScheduleAndItsRows()
    {
        var items = Timing.Measure(nameof(Schedules_ListSchedules_FindsTheWallScheduleAndItsRows), "list",
            () => ElementSource.ListSchedules(_doc, null));
        var item = items.SingleOrDefault(i => i.Name == Fixtures.WallScheduleName);
        Assert.That(item, Is.Not.Null, "wall schedule listed");

        var ids = Timing.Measure(nameof(Schedules_ListSchedules_FindsTheWallScheduleAndItsRows), "rows",
            () => ElementSource.ScheduleElementIds(_doc, item!.Id));
        Assert.That(ids.Count, Is.EqualTo(Fixtures.Levels * Fixtures.WallsPerLevel), "walls in the schedule");
    }

    [Test]
    public void Schedules_ScheduleFields_FollowColumnOrder()
    {
        var id = ElementSource.ListSchedules(_doc, null).Single(i => i.Name == Fixtures.WallScheduleName).Id;
        var fields = ElementSource.ScheduleFields(_doc, new[] { id });
        Assert.That(fields.Select(f => f.BuiltIn), Is.EqualTo(Fixtures.WallScheduleFields.Select(b => b.ToString())));
    }
}
