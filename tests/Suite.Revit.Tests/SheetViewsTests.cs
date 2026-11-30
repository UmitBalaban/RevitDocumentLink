using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Sheets;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Views on Sheets (S2): 40 views assigned through an Excel import, 2 seeded conflicts flagged, layout positions, duplicate-if-placed.</summary>
public class SheetViewsTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void SheetViews_ExcelImport_40Views_TwoConflictsFlagged_LayoutAndDuplicate()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        var path = Path.Combine(Path.GetTempPath(), $"dl_sheetviews_{Guid.NewGuid():N}.xlsx");
        try
        {
            XYZ layoutCenter;
            long layoutId;
            using (var t = new Transaction(doc, "sheets"))
            {
                t.Start();
                ViewSheet Sheet(string n) { var s = ViewSheet.Create(doc, ElementId.InvalidElementId); s.SheetNumber = n; s.Name = n; return s; }
                for (var i = 1; i <= 10; i++) Sheet($"S-{i:00}");
                var layout = Sheet("L-00");
                layoutId = layout.Id.Id();
                var plan = Plan(doc, 200);
                layoutCenter = new XYZ(1.1, 0.9, 0);
                Viewport.Create(doc, layout.Id, plan.Id, layoutCenter);
                Viewport.Create(doc, doc.GetElement(SheetIdOf(doc, "S-10")).Id, Plan(doc, 199).Id, new XYZ(1, 1, 0));
                t.Commit();
            }

            // Fill the workbook: S-01..S-10 get DL View 001..040 (4 each); S-10 keeps DL View 199.
            // Seeded conflicts: S-02 also lists DL View 199 (on S-10), S-03 and S-04 both list DL View 041.
            var (views, sheets) = SheetViewsService.Read(doc);
            var byName = views.ToDictionary(v => v.Name);
            long Id(int n) => byName[$"DL View {n:000}"].Id;
            for (var i = 1; i <= 10; i++)
            {
                var s = sheets.Single(x => x.Number == $"S-{i:00}");
                s.Views.AddRange(Enumerable.Range((i - 1) * 4 + 1, 4).Select(Id));
            }
            sheets.Single(x => x.Number == "S-02").Views.Add(Id(199));
            sheets.Single(x => x.Number == "S-03").Views.Add(Id(41));
            sheets.Single(x => x.Number == "S-04").Views.Add(Id(41));
            SheetViewsExcel.Write(path, sheets, views);

            var (views2, fresh) = SheetViewsService.Read(doc);
            var errors = Assignments.Import(SheetViewsExcel.Read(path), fresh, views2);
            Assert.That(errors, Is.Empty, string.Join("\n", errors));
            var byId = views2.ToDictionary(v => v.Id);
            var conflicts = Assignments.Conflicts(fresh, byId, duplicateIfPlaced: false);
            var conflictSheets = fresh.Where(s => conflicts.ContainsKey(s.SheetId)).Select(s => s.Number).OrderBy(n => n).ToList();
            Assert.That(conflictSheets, Is.EqualTo(new[] { "S-02", "S-04" }), string.Join("\n", conflicts.Values));
            Assert.That(fresh.Where(s => s.IsChanged).SelectMany(s => s.Added).Count(), Is.EqualTo(43), "40 views + 2 x DL View 041 + DL View 199 on S-02");

            var changes = fresh.Where(s => s.IsChanged && !conflicts.ContainsKey(s.SheetId))
                .Select(s => new SheetViewsChange { SheetId = s.SheetId, Add = s.Added.ToList(), Remove = s.Removed.ToList(), LayoutSheetId = layoutId }).ToList();
            // S-02 with "duplicate if placed": its 4 views + a copy of DL View 199.
            var s02 = fresh.Single(s => s.Number == "S-02");
            changes.Add(new SheetViewsChange { SheetId = s02.SheetId, Add = s02.Added.ToList(), LayoutSheetId = layoutId, DuplicateIfPlaced = true });
            var report = Timing.Measure(nameof(SheetViews_ExcelImport_40Views_TwoConflictsFlagged_LayoutAndDuplicate), "apply", () => SheetViewsService.Apply(doc, changes));
            Assert.That(report.Where(r => r.Result != ReportResult.Ok), Is.Empty, string.Join("\n", report.Where(r => r.Result != ReportResult.Ok).Select(r => $"{r.Item} {r.Action}: {r.Message}")));

            var (_, after) = SheetViewsService.Read(doc);
            int Count(string n) => after.Single(s => s.Number == n).Original.Count;
            Assert.That(Count("S-01"), Is.EqualTo(4));
            Assert.That(Count("S-02"), Is.EqualTo(5), "4 views + copy of DL View 199");
            Assert.That(Count("S-03"), Is.EqualTo(5));
            Assert.That(Count("S-04"), Is.EqualTo(0), "conflicting sheet not applied");
            Assert.That(Count("S-10"), Is.EqualTo(5), "keeps DL View 199");
            Assert.That(after.Where(s => s.Number.StartsWith("S-")).Sum(s => s.Original.Count), Is.EqualTo(4 * 8 + 1 + 5 + 1), "S-04 skipped");

            // The first floor plan on a sheet takes the layout sheet's floor plan position; the others are inside the sheet.
            var s01 = (ViewSheet)doc.GetElement(SheetIdOf(doc, "S-01"));
            var vp1 = s01.GetAllViewports().Select(id => (Viewport)doc.GetElement(id)).Single(vp => doc.GetElement(vp.ViewId).Name == "DL View 001");
            var c = vp1.GetBoxCenter();
            Assert.That(Math.Abs(c.X - layoutCenter.X) + Math.Abs(c.Y - layoutCenter.Y), Is.LessThan(1e-6), "layout position");
        }
        finally
        {
            doc.Close(false);
            File.Delete(path);
        }
    }

    private static ViewPlan Plan(Document doc, int n) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().First(v => !v.IsTemplate && v.Name == $"DL View {n:000}");

    private static ElementId SheetIdOf(Document doc, string number) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().First(s => s.SheetNumber == number).Id;
}
