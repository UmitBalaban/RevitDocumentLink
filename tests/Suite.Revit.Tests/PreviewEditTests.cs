using System.Globalization;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using DocumentLink.UI.ViewModels;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Excel Sync Preview / Edit (comparison P1): grid edits go through the import comparison; untouched cells make no changes.</summary>
public class PreviewEditTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void Preview_EditInstanceAndTypeCells_UpdateModelChangesOnlyThose()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType().ToElements().ToList();
            var info = ParameterScanner.Scan(doc, walls).ToDictionary(i => i.Key.ToString());
            var comments = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS));
            var typeComments = new ParamKey(ParamScope.Type, ParamOrigin.BuiltIn, nameof(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS));
            var length = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.CURVE_ELEM_LENGTH));
            var baseOffset = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.WALL_BASE_OFFSET));
            var req = new ExportRequest { Tab = SourceTab.Model, Parameters = { comments, typeComments, length, baseOffset } };
            var columns = ValueReader.Columns(req, info);
            var sheet = new SheetData { Name = "Walls", Columns = columns };
            sheet.Rows.AddRange(ValueReader.ReadRows(doc, walls.Select(w => w.Id.Id()), columns));

            var culture = CultureInfo.CurrentCulture;
            var preview = new PreviewSheet { Data = sheet }.Fill(culture);
            var rows = preview.Rows.ToList();
            int C(ParamKey k) => columns.FindIndex(c => c.Key.Equals(k));

            // Untouched preview: the comparison finds nothing (numbers survive the round trip).
            Assert.That(DiffEngine.Diff(doc, new[] { sheet }, culture), Is.Empty, "an unedited preview makes no changes");

            rows[0][C(comments)] = "DL preview";
            rows[1][C(typeComments)] = "DL preview type";
            var before = rows[2][C(length)];
            rows[2][C(length)] = "999";   // read-only: ignored
            Assert.That(rows[2][C(length)], Is.EqualTo(before), "read-only cells don't take edits");
            var sameType = walls.Count(w => w.GetTypeId() == walls[1].GetTypeId());
            Assert.That(rows.Count(r => r[C(typeComments)] == "DL preview type"), Is.EqualTo(sameType), "a type edit is copied to every row of that type");
            Assert.That(rows.Sum(r => r.EditCount), Is.EqualTo(sameType + 1), "the instance edit plus the type edit on each row of that type");
            foreach (var r in rows) r.CommitEdits();

            var changes = DiffEngine.Diff(doc, new[] { sheet }, culture);
            Assert.That(changes.Select(c => c.Key.ToString()).Distinct(), Is.EquivalentTo(new[] { comments.ToString(), typeComments.ToString() }),
                string.Join("\n", changes.Select(c => $"{c.ParameterName}: {c.OldValue} → {c.NewValue} {c.Reason}")));
            var result = ChangeApplier.Apply(doc, changes, culture);
            Assert.That(result.Failed, Is.EqualTo(0), string.Join("\n", result.Messages));
            Assert.That(walls[0].get_Parameter(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS).AsString(), Is.EqualTo("DL preview"));
            Assert.That(doc.GetElement(walls[1].GetTypeId()).get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS).AsString(), Is.EqualTo("DL preview type"));
        }
        finally { doc.Close(false); }
    }
}
