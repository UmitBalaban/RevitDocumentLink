using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Revisions (S3): editor create/edit/issue/reorder/delete; 3 revisions assigned to 60 sheets through Excel.</summary>
public class RevisionTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    private static string Errors(IEnumerable<ReportRow> report) =>
        string.Join("\n", report.Where(r => r.Result != ReportResult.Ok).Select(r => $"{r.Item} {r.Action}: {r.Message}"));

    [Test]
    public void Revisions_Editor_CreateEditIssueReorderDelete()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            var start = RevisionService.ReadRevisions(doc);
            var list = start.ToList();
            list.AddRange(new[] { "DL A", "DL B", "DL C" }.Select(d => new RevisionInfo { Id = -1, Description = d, Date = "2026-12-01", IssuedBy = "UB" }));
            var r1 = RevisionService.ApplyRevisions(doc, new RevisionEdit { Revisions = list });
            Assert.That(Errors(r1), Is.Empty);
            var revs = RevisionService.ReadRevisions(doc);
            Assert.That(revs.Select(r => r.Description).TakeLast(3), Is.EqualTo(new[] { "DL A", "DL B", "DL C" }));
            Assert.That(revs.Last().IssuedBy, Is.EqualTo("UB"));

            // Issue A, rename B, move C before B.
            var a = revs.Single(r => r.Description == "DL A");
            var b = revs.Single(r => r.Description == "DL B");
            var c = revs.Single(r => r.Description == "DL C");
            var edit = revs.Where(r => !r.Description.StartsWith("DL ")).ToList();
            edit.Add(a with { Issued = true });
            edit.Add(c);
            edit.Add(b with { Description = "DL B2" });
            Assert.That(Errors(RevisionService.ApplyRevisions(doc, new RevisionEdit { Revisions = edit })), Is.Empty);
            revs = RevisionService.ReadRevisions(doc);
            Assert.That(revs.Select(r => r.Description).TakeLast(3), Is.EqualTo(new[] { "DL A", "DL C", "DL B2" }), "reordered");
            Assert.That(revs.Single(r => r.Description == "DL A").Issued, Is.True);

            // Change the issued one (un-issue, change, issue again) and delete B2.
            var issued = revs.Single(r => r.Description == "DL A");
            var final = revs.Where(r => r.Description != "DL B2").Select(r => r.Id == issued.Id ? r with { Description = "DL A2" } : r).ToList();
            var r3 = RevisionService.ApplyRevisions(doc, new RevisionEdit { Revisions = final, Deleted = { revs.Single(r => r.Description == "DL B2").Id } });
            Assert.That(Errors(r3), Is.Empty);
            revs = RevisionService.ReadRevisions(doc);
            Assert.That(revs.Any(r => r.Description == "DL B2"), Is.False, "deleted");
            var a2 = revs.Single(r => r.Description == "DL A2");
            Assert.That(a2.Issued, Is.True, "still issued after the change");
        }
        finally { doc.Close(false); }
    }

    /// <summary>Projects numbered per sheet: Revit has no project-wide revision number (reading it throws) – user report 2026-12-01.</summary>
    [Test]
    public void Revisions_PerSheetNumbering_ReadsAndAssigns()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        try
        {
            long sheetId;
            using (var t = new Transaction(doc, "per sheet"))
            {
                t.Start();
                var settings = RevisionSettings.GetRevisionSettings(doc);
                settings.RevisionNumbering = RevisionNumbering.PerSheet;
                var s = ViewSheet.Create(doc, ElementId.InvalidElementId);
                s.SheetNumber = "PS-1";
                sheetId = s.Id.Id();
                t.Commit();
            }
            Assert.That(RevisionService.PerSheet(doc), Is.True);
            var list = RevisionService.ReadRevisions(doc).ToList();
            // A revision without a numbering sequence has no number on the sheet, so give it the first sequence.
            list.Add(new RevisionInfo { Id = -1, Description = "DL per sheet", Numbering = RevisionService.Numberings(doc).Skip(1).First().Id });
            Assert.That(Errors(RevisionService.ApplyRevisions(doc, new RevisionEdit { Revisions = list })), Is.Empty);
            var revs = RevisionService.ReadRevisions(doc);
            Assert.That(revs.All(r => r.Number == "per sheet"), Is.True);
            var sheet = RevisionService.ReadSheets(doc).Single(s => s.SheetId == sheetId);
            sheet.Additional = new List<long> { revs.Single(r => r.Description == "DL per sheet").Id };
            Assert.That(Errors(RevisionService.ApplySheets(doc, new[] { sheet })), Is.Empty);
            var after = RevisionService.ReadSheets(doc).Single(s => s.SheetId == sheetId);
            Assert.That(after.CurrentNumber, Is.Not.Empty, "number on the sheet");
            Assert.That(SheetService.ReadSheets(doc, Array.Empty<string>()).Single(s => s.Id == sheetId).Revisions, Is.Not.Empty);
        }
        finally { doc.Close(false); }
    }

    [Test]
    public void Revisions_Excel_Assign3RevisionsTo60Sheets()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        var path = Path.Combine(Path.GetTempPath(), $"dl_revisions_{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var t = new Transaction(doc, "sheets"))
            {
                t.Start();
                for (var i = 1; i <= 60; i++) { var s = ViewSheet.Create(doc, ElementId.InvalidElementId); s.SheetNumber = $"R-{i:000}"; }
                t.Commit();
            }
            var add = RevisionService.ReadRevisions(doc).ToList();
            add.AddRange(new[] { "Rev 1", "Rev 2", "Rev 3" }.Select(d => new RevisionInfo { Id = -1, Description = d }));
            Assert.That(Errors(RevisionService.ApplyRevisions(doc, new RevisionEdit { Revisions = add })), Is.Empty);
            var revs = RevisionService.ReadRevisions(doc);
            var three = revs.Where(r => r.Description.StartsWith("Rev ")).ToList();

            var sheets = RevisionService.ReadSheets(doc).Where(s => s.Number.StartsWith("R-")).ToList();
            SheetRevisionsExcel.Write(path, sheets, revs);
            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet(SheetRevisionsExcel.SheetName);
                var cols = Enumerable.Range(3, revs.Count).Where(c => ws.Cell(1, c).GetString().Contains("· Rev ")).ToList();
                Assert.That(cols, Has.Count.EqualTo(3));
                for (var row = 2; row <= 61; row++) foreach (var c in cols) ws.Cell(row, c).Value = "x";
                wb.Save();
            }
            var fresh = RevisionService.ReadSheets(doc).Where(s => s.Number.StartsWith("R-")).ToList();
            Assert.That(SheetRevisionsExcel.Import(path, fresh, revs), Is.Empty);
            var changed = fresh.Where(s => s.IsChanged).ToList();
            Assert.That(changed, Has.Count.EqualTo(60));
            var report = Timing.Measure(nameof(Revisions_Excel_Assign3RevisionsTo60Sheets), "apply", () => RevisionService.ApplySheets(doc, changed));
            Assert.That(Errors(report), Is.Empty);

            foreach (var s in RevisionService.ReadSheets(doc).Where(s => s.Number.StartsWith("R-")))
                Assert.That(s.Original, Is.EquivalentTo(three.Select(r => r.Id)), s.Number);
        }
        finally
        {
            doc.Close(false);
            File.Delete(path);
        }
    }
}
