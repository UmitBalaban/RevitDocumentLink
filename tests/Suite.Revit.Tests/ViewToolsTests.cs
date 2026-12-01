using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Excel Sync view tools: temporary isolate, section box and reset (restores the old box).</summary>
public class ViewToolsTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ViewTools_IsolateWalls_SectionBox_ResetRestores()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            View3D view;
            using (var t = new Transaction(doc, "3D"))
            {
                t.Start();
                var type = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().First(v => v.ViewFamily == ViewFamily.ThreeDimensional);
                view = View3D.CreateIsometric(doc, type.Id);
                t.Commit();
            }
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType().ToList();
            Assert.That(walls, Is.Not.Empty);

            var n = ViewTools.Isolate(view, walls);
            Assert.That(n, Is.EqualTo(walls.Count));
            Assert.That(view.IsTemporaryHideIsolateActive());
            Assert.That(view.IsInTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate));

            Assert.That(view.IsSectionBoxActive, Is.False);
            Assert.That(ViewTools.SectionBox(view, walls.Take(1)), Is.EqualTo(1));
            Assert.That(view.IsSectionBoxActive);
            var box = view.GetSectionBox();
            var wb = walls[0].get_BoundingBox(null);
            Assert.That(box.Min.X, Is.LessThan(wb.Min.X).And.GreaterThan(wb.Min.X - 2));

            var msg = ViewTools.Reset(view);
            Assert.That(msg, Does.Contain("isolation ended").And.Contain("section box removed"));
            Assert.That(view.IsTemporaryHideIsolateActive(), Is.False);
            Assert.That(view.IsSectionBoxActive, Is.False);
            Assert.That(ViewTools.Reset(view), Does.StartWith("Nothing"));
        }
        finally { doc.Close(false); }
    }
}
