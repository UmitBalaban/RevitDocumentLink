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

/// <summary>Excel Sync "Include linked files": linked walls get encoded ids, a Source column, Linked cells and are not imported.</summary>
public class LinkedRowsTests
{
    private Application _app = null!;

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp) => _app = uiapp.Application;

    [Test]
    public void LinkedRows_WallsFromLink_ReadOnlyAndSkippedOnImport()
    {
        var host = _app.NewProjectDocument(UnitSystem.Metric);
        try
        {
            using (var t = new Transaction(host, "Link + wall"))
            {
                t.Start();
                var path = ModelPathUtils.ConvertUserVisiblePathToModelPath(Fixtures.BasicArch(_app));
                var type = RevitLinkType.Create(host, path, new RevitLinkOptions(false));
                RevitLinkInstance.Create(host, type.ElementId);
                var level = new FilteredElementCollector(host).OfClass(typeof(Level)).Cast<Level>().First();
                Wall.Create(host, Line.CreateBound(XYZ.Zero, new XYZ(10, 0, 0)), level.Id, false);
                t.Commit();
            }
            var wallCat = (long)(int)BuiltInCategory.OST_Walls;
            var linked = ElementSource.LinkedElements(host, ElementScope.WholeModel, new[] { wallCat }).ToList();
            Assert.That(linked, Has.Count.EqualTo(Fixtures.Levels * Fixtures.WallsPerLevel));
            Assert.That(ElementSource.LinkedElements(host, ElementScope.Selection, new[] { wallCat }), Is.Empty);

            var hostWall = new FilteredElementCollector(host).OfClass(typeof(Wall)).First();
            var refs = linked.Select(e => ElementSource.RefOf(host, e)).ToList();
            Assert.That(refs, Is.All.LessThan(0));
            Assert.That(ElementSource.Resolve(host, refs[0])!.UniqueId, Is.EqualTo(linked[0].UniqueId));
            Assert.That(ElementSource.RefOf(host, hostWall), Is.EqualTo(hostWall.Id.Id()));

            var req = new ExportRequest
            {
                Tab = SourceTab.Model, IncludeLinks = true, CategoryIds = new() { wallCat },
                Parameters = new() { new ParamKey(ParamScope.Instance, ParamOrigin.BuiltIn, nameof(BuiltInParameter.ALL_MODEL_INSTANCE_COMMENTS)) },
            };
            var columns = ValueReader.Columns(req, new Dictionary<string, ParamInfo>());
            Assert.That(columns.Select(c => c.Name).Take(2), Is.EqualTo(new[] { "Element Id", "Source" }));

            var plan = ValueReader.PlanSheets(new Element[] { hostWall }.Concat(linked), false, host);
            Assert.That(plan, Has.Count.EqualTo(1));
            var sheet = new SheetData { Name = plan[0].Name, Columns = columns };
            sheet.Rows.AddRange(ValueReader.ReadRows(host, plan[0].Ids, columns));
            Assert.That(sheet.Rows, Has.Count.EqualTo(linked.Count + 1));

            var linkRows = sheet.Rows.Where(r => LinkedRows.Is(r.UniqueId)).ToList();
            Assert.That(linkRows, Has.Count.EqualTo(linked.Count));
            Assert.That(linkRows.SelectMany(r => r.Kinds), Is.All.EqualTo(CellKind.Linked));
            Assert.That(linkRows.Select(r => r.Values[1]), Is.All.EqualTo(ElementSource.LinkName(linked[0].Document)));
            var hostRow = sheet.Rows.Single(r => !LinkedRows.Is(r.UniqueId));
            Assert.That(hostRow.Values[1], Is.EqualTo(""));
            Assert.That(hostRow.Kinds.Last(), Is.EqualTo(CellKind.Editable));

            var changes = DiffEngine.Diff(host, new[] { sheet }, CultureInfo.InvariantCulture);
            Assert.That(changes, Has.Count.EqualTo(1), string.Join("\n", changes.Select(c => c.Reason)));
            Assert.That(changes[0].Status, Is.EqualTo(ChangeStatus.Error));
            Assert.That(changes[0].Reason, Does.Contain($"{linked.Count} rows from linked models"));
        }
        finally { host.Close(false); }
    }
}
