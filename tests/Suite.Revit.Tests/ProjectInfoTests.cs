using System.Globalization;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using NUnit.Framework;
using Application = Autodesk.Revit.ApplicationServices.Application;

namespace DocumentLink.Tests.Revit;

/// <summary>Project Information round trip on the Model tab: read, edit in the "workbook", diff, apply.</summary>
public class ProjectInfoTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ProjectInfo_EditNameAndNumber_DiffAndApply()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var info = doc.ProjectInformation;
            Assert.That(info.Category.Id.Id(), Is.EqualTo((long)(int)BuiltInCategory.OST_ProjectInformation));
            var name = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.PROJECT_NAME));
            var number = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.PROJECT_NUMBER));
            var req = new ExportRequest { Tab = SourceTab.Model, CategoryIds = new() { info.Category.Id.Id() }, Parameters = new() { name, number } };
            var columns = ValueReader.Columns(req, new Dictionary<string, ParamInfo>());
            var sheet = new SheetData { Name = "Project Information", Columns = columns };
            sheet.Rows.AddRange(ValueReader.ReadRows(doc, new[] { info.Id.Id() }, columns));
            Assert.That(sheet.Rows, Has.Count.EqualTo(1));
            var row = sheet.Rows[0];
            int ci(ParamKey k) => columns.FindIndex(c => c.Key == k);
            Assert.That(row.Kinds[ci(name)], Is.EqualTo(CellKind.Editable));
            row.Values[ci(name)] = "DL Project";
            row.Values[ci(number)] = "DL-001";

            var changes = DiffEngine.Diff(doc, new[] { sheet }, CultureInfo.InvariantCulture);
            Assert.That(changes.Count(c => c.Status == ChangeStatus.WillApply), Is.EqualTo(2), string.Join("\n", changes.Select(c => c.Reason)));
            ChangeApplier.Apply(doc, changes, CultureInfo.InvariantCulture);
            Assert.That(doc.ProjectInformation.Name, Is.EqualTo("DL Project"));
            Assert.That(doc.ProjectInformation.Number, Is.EqualTo("DL-001"));
        }
        finally { doc.Close(false); }
    }
}
