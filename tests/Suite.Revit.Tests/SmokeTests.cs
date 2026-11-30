using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>T0 smoke test: Revit opens, the suite assemblies load, a fixture opens and ValueReader follows the value rules.</summary>
public class SmokeTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Smoke_BasicArch_CountsWallsAndReadsLevelName()
    {
        var path = Timing.Measure(nameof(Smoke_BasicArch_CountsWallsAndReadsLevelName), "fixture", () => Fixtures.BasicArch(_app));
        var doc = Timing.Measure(nameof(Smoke_BasicArch_CountsWallsAndReadsLevelName), "open", () => _app.OpenDocumentFile(path));
        try
        {
            var walls = Timing.Measure(nameof(Smoke_BasicArch_CountsWallsAndReadsLevelName), "collect",
                () => new FilteredElementCollector(doc).OfClass(typeof(Wall)).Cast<Wall>().ToList());
            Assert.That(walls.Count, Is.EqualTo(Fixtures.Levels * Fixtures.WallsPerLevel), "wall count");

            // Value rule (docs/08): an element-id parameter is exported as the element's name, not its id.
            var key = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.WALL_BASE_CONSTRAINT));
            var names = Timing.Measure(nameof(Smoke_BasicArch_CountsWallsAndReadsLevelName), "read",
                () => walls.Select(w => ValueReader.Read(w, key).value as string).Distinct().OrderBy(n => n).ToList());
            Assert.That(names, Is.EqualTo(Fixtures.LevelNames), "Base Constraint values");
        }
        finally
        {
            doc.Close(false);
        }
    }
}
