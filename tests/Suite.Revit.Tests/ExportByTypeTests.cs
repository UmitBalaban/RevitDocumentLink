using System.Globalization;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Excel Sync "Export by type" (comparison P1): one row per wall type, type parameters only, edits go to the type.</summary>
public class ExportByTypeTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void ExportByType_OneRowPerType_TypeParamsOnly_EditWritesTheType()
    {
        var doc = _app.OpenDocumentFile(Fixtures.BasicArch(_app));
        try
        {
            var walls = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_Walls).WhereElementIsNotElementType().ToElements();
            Assert.That(walls, Is.Not.Empty);
            var types = ElementSource.TypesOf(walls);
            Assert.That(types, Has.Count.EqualTo(walls.Select(w => w.GetTypeId()).Distinct().Count()), "one row per type");
            Assert.That(types.All(t => t is ElementType), Is.True);

            var typeComments = new ParamKey(ParamScope.Type, ParamOrigin.BuiltIn, nameof(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS));
            var instComments = new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS));
            var info = ParameterScanner.Scan(doc, walls.ToList()).ToDictionary(i => i.Key.ToString());
            var req = new ExportRequest { Tab = SourceTab.Model, ByType = true, Parameters = { typeComments, instComments } };
            var columns = ValueReader.Columns(req, info);
            Assert.That(columns.Any(c => c.Key.Equals(instComments)), Is.False, "instance parameters are left out");
            var col = columns.FindIndex(c => c.Key.Equals(typeComments));
            Assert.That(col, Is.GreaterThanOrEqualTo(0));

            var rows = ValueReader.ReadRows(doc, types.Select(t => t.Id.Id()), columns);
            Assert.That(rows.Select(r => r.UniqueId), Is.EquivalentTo(types.Select(t => t.UniqueId)), "rows are the types");
            var famCol = columns.FindIndex(c => c.Key.Equals(ParamKey.TypeName));
            Assert.That(rows[0].Values[famCol]?.ToString(), Is.EqualTo(types[0].Name), "Type column shows the type's own name");

            rows[0].Values[col] = "DL by type";
            var sheet = new SheetData { Name = "Walls", Columns = columns };
            sheet.Rows.AddRange(rows);
            var culture = CultureInfo.InvariantCulture;
            var changes = DiffEngine.Diff(doc, new[] { sheet }, culture);
            var change = changes.Single(c => c.Key.Equals(typeComments));
            Assert.That(change.Status, Is.Not.EqualTo(ChangeStatus.Error), change.Reason);
            Assert.That(change.TargetTypeId, Is.EqualTo(types[0].Id.Id()), "the change targets the type itself");

            var result = ChangeApplier.Apply(doc, changes, culture);
            Assert.That(result.Failed, Is.EqualTo(0), string.Join("\n", result.Messages));
            Assert.That(types[0].get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS).AsString(), Is.EqualTo("DL by type"));
            var wallOfType = walls.First(w => w.GetTypeId() == types[0].Id);
            Assert.That(doc.GetElement(wallOfType.GetTypeId()).get_Parameter(BuiltInParameter.ALL_MODEL_TYPE_COMMENTS).AsString(), Is.EqualTo("DL by type"));
        }
        finally { doc.Close(false); }
    }
}
