using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Core.SharedParams;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Shared File Editor (P3): spec tokens, 500-definition round trip that Revit reads back after edits.</summary>
public class SharedFileTests
{
    private Application _app = null!;
    private string _dir = "";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        _dir = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    [OneTimeTearDown]
    public void TearDown()
    {
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    [Test]
    public void SharedFile_SpecTokens_AreLearnedFromRevit()
    {
        var tokens = Timing.Measure(nameof(SharedFile_SpecTokens_AreLearnedFromRevit), "tokens", () => SharedFileService.SpecTokens(_app));
        Assert.That(tokens.Count, Is.GreaterThan(50));
        Assert.That(tokens[SpecTypeId.String.Text.TypeId], Is.EqualTo("TEXT"));
        Assert.That(tokens[SpecTypeId.Length.TypeId], Is.EqualTo("LENGTH"));
    }

    [Test]
    public void SharedFile_500Definitions_EditedFileIsReadByRevit()
    {
        var tokens = SharedFileService.SpecTokens(_app).Values.Distinct().Take(20).ToList();
        var f = new SharedParamFile();
        for (var g = 1; g <= 5; g++) f.Groups.Add(new SpGroup { Id = g, Name = $"DL Group {g}" });
        for (var i = 0; i < 500; i++)
            f.Params.Add(new SpParam { Guid = Guid.NewGuid(), Name = $"DL_Def_{i:000}", DataType = tokens[i % tokens.Count], GroupId = i % 5 + 1, Description = $"d{i}" });
        var path = Path.Combine(_dir, "big.txt");
        Timing.Measure(nameof(SharedFile_500Definitions_EditedFileIsReadByRevit), "save", () => { f.Save(path); return 0; });
        Assert.That(SharedFileService.RevitCanRead(_app, path), Is.EqualTo(500), "Revit reads the written file");

        // Edits the API can't do: rename, move to another group, new GUID, delete.
        var e = SharedParamFile.Load(path);
        for (var i = 0; i < 10; i++) e.Params[i].Name += "_renamed";
        var moved = e.GetOrAddGroup("DL Moved");
        for (var i = 10; i < 20; i++) e.Params[i].GroupId = moved.Id;
        for (var i = 20; i < 25; i++) e.Params[i].Guid = Guid.NewGuid();
        e.Params.RemoveRange(25, 5);
        e.Save(path);
        Assert.That(SharedFileService.RevitCanRead(_app, path), Is.EqualTo(495));

        var previous = _app.SharedParametersFilename;
        try
        {
            _app.SharedParametersFilename = path;
            var file = _app.OpenSharedParameterFile();
            Assert.That(file.Groups.get_Item("DL Moved").Definitions.Size, Is.EqualTo(10));
            Assert.That(file.Groups.Cast<DefinitionGroup>().SelectMany(g => g.Definitions.Cast<Definition>()).Count(d => d.Name.EndsWith("_renamed")), Is.EqualTo(10));
        }
        finally { _app.SharedParametersFilename = previous ?? ""; }
    }

    [Test]
    public void SharedFile_BrokenFile_IsRefusedByRevitCheck()
    {
        var path = Path.Combine(_dir, "broken.txt");
        File.WriteAllText(path, "this is not a shared parameter file\r\nPARAM\tx\r\n");
        Assert.That(SharedFileService.RevitCanRead(_app, path), Is.Null.Or.EqualTo(0));
    }
}
