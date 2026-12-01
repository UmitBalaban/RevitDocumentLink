using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using ClosedXML.Excel;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.ViewManager.UI;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Views Excel round-trip (comparison P1): export, edit names / detail level / template in Excel, import, Apply.</summary>
public class ViewExcelTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Views_Excel_RoundTrip_RenameDetailTemplate_WarnsOnBadValues()
    {
        var doc = _app.OpenDocumentFile(new ViewTestsFixture(_app).Path);
        var path = Path.Combine(Path.GetTempPath(), $"dl_views_{Guid.NewGuid():N}.xlsx");
        try
        {
            var vm = new ViewsViewModel { Lookups = ViewService.Lookups(doc) };
            foreach (var info in ViewService.ReadViews(doc))
                vm.Rows.Add(new ViewRow(RowState.Existing, info, vm.Lookups.Templates.Where(t => t.Id == "-1" || t.Extra == info.ViewType).ToList()));
            var (cols, rows) = vm.ExcelTable();
            GridExcel.Write(path, ViewsViewModel.ExcelSheet, cols, rows);

            using (var wb = new XLWorkbook(path))
            {
                var ws = wb.Worksheet(ViewsViewModel.ExcelSheet);
                int Col(string h) => ws.Row(1).CellsUsed().First(c => c.GetString() == h).Address.ColumnNumber;
                var byName = ws.RowsUsed().Skip(1).ToDictionary(r => r.Cell(Col("Name")).GetString(), r => r.RowNumber());
                for (var i = 1; i <= 10; i++) ws.Cell(byName[$"DL View {i:000}"], Col("Name")).Value = $"XL Plan {i:000}";
                for (var i = 11; i <= 15; i++) ws.Cell(byName[$"DL View {i:000}"], Col("Detail Level")).Value = "Fine";
                for (var i = 16; i <= 18; i++) ws.Cell(byName[$"DL View {i:000}"], Col("View Template")).Value = "DL Template B";
                ws.Cell(byName["DL View 019"], Col("Scope Box")).Value = "No Such Box";
                ws.Cell(byName["DL View 020"], Col("Scale")).Value = "abc";
                wb.Save();
            }

            var report = vm.ImportExcelRows(GridExcel.Read(path, ViewsViewModel.ExcelSheet));
            Assert.That(report.Count(r => r.Result == ReportResult.Warning), Is.EqualTo(2), string.Join("\n", report.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            Assert.That(report.Where(r => r.Result == ReportResult.Error), Is.Empty);
            var pending = vm.Rows.Where(r => r.State == RowState.Modified).ToList();
            Assert.That(pending, Has.Count.EqualTo(18));

            var applied = ViewService.Apply(doc, pending.Select(r => r.ToChange()).ToList());
            Assert.That(applied.Where(r => r.Result == ReportResult.Error), Is.Empty, string.Join("\n", applied.Select(r => $"{r.Item} {r.Action}: {r.Message}")));
            var after = ViewService.ReadViews(doc).ToDictionary(v => v.Name);
            Assert.That(after.ContainsKey("XL Plan 001") && after.ContainsKey("XL Plan 010"), Is.True);
            Assert.That(after["DL View 013"].DetailLevel, Is.EqualTo("Fine"));
            var templateB = long.Parse(vm.Lookups.Templates.Single(t => t.Label == "DL Template B").Id);
            Assert.That(after["DL View 017"].TemplateId, Is.EqualTo(templateB));
        }
        finally
        {
            doc.Close(false);
            File.Delete(path);
        }
    }
}
