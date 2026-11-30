using System.Globalization;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.DB.Mechanical;
using Autodesk.Revit.UI;
using DocumentLink.Core;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Spatial tab: list, new rows create unplaced rooms / spaces in one Apply, template scan. Fixture is never saved.</summary>
public class SpatialTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    private static ParamInfo Col(BuiltInParameter bip, string name) =>
        new() { Key = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, bip.ToString()), Name = name };

    private static SheetData Sheet(string name, params object?[][] rows)
    {
        var sheet = new SheetData
        {
            Name = name,
            Columns = new List<ParamInfo>
            {
                new() { Key = ParamKey.ElementId, Name = "Element Id" },
                Col(BuiltInParameter.ROOM_NUMBER, "Number"),
                Col(BuiltInParameter.ROOM_NAME, "Name"),
                Col(BuiltInParameter.ROOM_PHASE, "Phase"),
                Col(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS, "Comments"),
            },
        };
        foreach (var r in rows)
            sheet.Rows.Add(new RowData { UniqueId = "", ElementId = 0, Values = r, Kinds = new CellKind[r.Length] });
        return sheet;
    }

    [Test]
    public void Spatial_ListSpatial_ListsRoomsSpacesAndAreasWithCounts()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var items = ElementSource.ListSpatial(doc, new FilteredElementCollector(doc).WhereElementIsNotElementType());
            Assert.That(items.Select(i => i.BuiltInName),
                Is.EqualTo(new[] { "OST_Rooms", "OST_MEPSpaces", "OST_Areas" }));
            Assert.That(items[0].Count, Is.EqualTo(Fixtures.Levels), "one room per level");
            Assert.That(items[1].Count, Is.EqualTo(0), "no spaces, still listed");
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Spatial_NewRows_CreateUnplacedRoomsAndSpacesInOneApply()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var culture = CultureInfo.InvariantCulture;
            var roomsName = Category.GetCategory(doc, BuiltInCategory.OST_Rooms).Name;
            var spacesName = Category.GetCategory(doc, BuiltInCategory.OST_MEPSpaces).Name;
            var rooms = Sheet(roomsName,
                new object?[] { null, "101", "Office", null, "from Excel" },
                new object?[] { null, "102", null, null, null },             // no Name → error
                new object?[] { null, "103", "Store", "No such phase", null }); // bad phase → error
            var spaces = Sheet(spacesName, new object?[] { null, "S-01", "Plant", null, null });
            var other = Sheet("Walls", new object?[] { null, "1", "x", null, null }); // not a spatial sheet → error

            var changes = Timing.Measure(nameof(Spatial_NewRows_CreateUnplacedRoomsAndSpacesInOneApply), "diff",
                () => DiffEngine.Diff(doc, new[] { rooms, spaces, other }, culture));
            var creates = changes.Where(SpatialCreate.IsCreate).ToList();
            Assert.That(creates.Count, Is.EqualTo(5), "one create change per new row");
            Assert.That(creates.Count(c => c.Status != ChangeStatus.Error), Is.EqualTo(2), "101 Office + S-01 Plant");
            Assert.That(changes.Any(c => c.ParameterName == "Comments" && c.NewValue == "from Excel"), "extra cell of the new row");

            var roomsBefore = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).GetElementCount();
            var result = Timing.Measure(nameof(Spatial_NewRows_CreateUnplacedRoomsAndSpacesInOneApply), "apply",
                () => ChangeApplier.Apply(doc, changes, culture));
            Assert.That(result.Failed, Is.EqualTo(0), string.Join("\n", result.Messages));

            var roomsAfter = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Rooms).Cast<Room>().ToList();
            Assert.That(roomsAfter.Count, Is.EqualTo(roomsBefore + 1));
            var office = roomsAfter.Single(r => r.Number == "101");
            Assert.That(office.Name, Does.StartWith("Office"));
            Assert.That(office.Location, Is.Null, "unplaced");
            Assert.That(office.get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString(), Is.EqualTo("from Excel"));

            var space = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MEPSpaces).Cast<Space>().Single();
            Assert.That(space.Number, Is.EqualTo("S-01"));
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Spatial_ScanTemplate_OffersSpaceParametersWithoutLeavingAnElement()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var infos = SpatialCreate.ScanTemplate(doc, BuiltInCategory.OST_MEPSpaces);
            Assert.That(infos.Any(i => i.Key.Id == nameof(BuiltInParameter.ROOM_NUMBER)), "Number offered");
            Assert.That(new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_MEPSpaces).GetElementCount(), Is.EqualTo(0));
        }
        finally { doc.Close(false); }
    }
}
