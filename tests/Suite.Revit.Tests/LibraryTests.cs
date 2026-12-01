using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Families;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Families F3: library export with backups and .0001 cleanup, import policies, export from a linked model.</summary>
public class LibraryTests
{
    private Application _app = null!;
    private string _lib = "";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        _lib = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", "lib_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_lib);
    }

    [OneTimeTearDown]
    public void TearDown() { try { Directory.Delete(_lib, true); } catch (IOException) { } }

    private static string Errors(IEnumerable<ReportRow> rows) =>
        string.Join("\n", rows.Where(r => r.Result == ReportResult.Error).Select(r => $"{r.Item} {r.Action}: {r.Message}"));

    private List<ReportRow> ExportAll(Document doc, IEnumerable<LibraryFamily> families, string root, LibrarySettings s) =>
        families.Select(f => LibraryService.Export(doc, f, LibraryPaths.Plan(LibraryPaths.Target(root, f.Category, f.Name, s), s, DateTime.Now), s)).ToList();

    [Test]
    public void Library_Export21Twice_BackupsAndRevitBackupsCleaned_ThenImportPolicies()
    {
        var root = Path.Combine(_lib, "export");
        var s = new LibrarySettings { GroupByCategory = true, SubfolderDepth = 2, KeepBackups = 10, DeleteRevitBackups = true };
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        List<LibraryFamily> families;
        try
        {
            families = LibraryService.ListFamilies(doc, includeLinks: false);
            Assert.That(families, Has.Count.EqualTo(FamilyFixtures.Targets + 1));

            var first = Timing.Measure(nameof(Library_Export21Twice_BackupsAndRevitBackupsCleaned_ThenImportPolicies), "export21", () => ExportAll(doc, families, root, s));
            Assert.That(Errors(first), Is.Empty);
            Assert.That(first.Select(r => r.Action), Is.All.EqualTo("new"));
            var fam01 = Path.Combine(root, "Generic Models", "DL", "Fam", "DL_Fam_01.rfa");
            Assert.That(File.Exists(fam01), fam01);
            Assert.That(File.Exists(Path.Combine(root, "Generic Models", "DL", "DL_Source.rfa")));

            // A leftover Revit backup must be removed; the second run moves every old file to _backup.
            var leftover = Path.Combine(Path.GetDirectoryName(fam01)!, "DL_Fam_01.0001.rfa");
            File.Copy(fam01, leftover);
            var second = Timing.Measure(nameof(Library_Export21Twice_BackupsAndRevitBackupsCleaned_ThenImportPolicies), "export21again", () => ExportAll(doc, families, root, s));
            Assert.That(Errors(second), Is.Empty);
            Assert.That(second.Select(r => r.Action), Is.All.EqualTo("overwrite + backup"));
            Assert.That(File.Exists(leftover), Is.False, ".0001.rfa not cleaned");
            Assert.That(Directory.GetFiles(root, "*.0???.rfa", SearchOption.AllDirectories).Where(LibraryPaths.IsRevitBackup), Is.Empty);
            var backups = Directory.GetFiles(root, "*.rfa", SearchOption.AllDirectories).Count(p => p.Contains("\\_backup\\"));
            Assert.That(backups, Is.EqualTo(families.Count));
            Assert.That(LibraryService.SavedIn(fam01), Is.EqualTo(_app.VersionNumber));

            // Skip policy leaves files alone.
            var skip = new LibrarySettings { GroupByCategory = true, SubfolderDepth = 2, Existing = ExistingPolicy.Skip };
            Assert.That(ExportAll(doc, families.Take(2), root, skip).Select(r => r.Action), Is.All.EqualTo("skipped"));
        }
        finally { doc.Close(false); }

        // Import into a new project: load 3, again with "keep existing" (skipped), then overwrite.
        var files = LibraryScanner.Scan(new[] { new LibraryRoot { Name = "Test", Folder = root } });
        Assert.That(files, Has.Count.EqualTo(families.Count), "scan must skip _backup and .0001 files");
        var three = files.Where(f => f.Name.StartsWith("DL_Fam_0")).Take(3).Select(f => f.Path).ToList();
        var project = _app.NewProjectDocument(UnitSystem.Metric);
        try
        {
            var load1 = Timing.Measure(nameof(Library_Export21Twice_BackupsAndRevitBackupsCleaned_ThenImportPolicies), "load3",
                () => three.Select(p => LibraryService.Load(project, p, LoadPolicy.KeepExisting)).ToList());
            Assert.That(load1.Select(r => r.Action), Is.All.EqualTo("loaded"), Errors(load1));
            var load2 = three.Select(p => LibraryService.Load(project, p, LoadPolicy.KeepExisting)).ToList();
            Assert.That(load2.Select(r => r.Action), Is.All.EqualTo("skipped"));
            var load3 = three.Select(p => LibraryService.Load(project, p, LoadPolicy.OverwriteValues)).ToList();
            Assert.That(Errors(load3), Is.Empty);
            Assert.That(load3.Select(r => r.Action), Is.All.AnyOf("updated", "unchanged"));
            Assert.That(LibraryService.FamilyNames(project), Is.SupersetOf(three.Select(Path.GetFileNameWithoutExtension)));
        }
        finally { project.Close(false); }
    }

    [Test]
    public void Library_ExportFromLinkedModel()
    {
        var host = _app.NewProjectDocument(UnitSystem.Metric);
        try
        {
            using (var t = new Transaction(host, "Link"))
            {
                t.Start();
                var path = ModelPathUtils.ConvertUserVisiblePathToModelPath(FamilyFixtures.Project(_app));
                var type = RevitLinkType.Create(host, path, new RevitLinkOptions(false));
                RevitLinkInstance.Create(host, type.ElementId);
                t.Commit();
            }
            var all = LibraryService.ListFamilies(host, includeLinks: true);
            var linked = all.Where(f => f.Source.Length > 0).ToList();
            Assert.That(linked, Has.Count.EqualTo(FamilyFixtures.Targets + 1));
            Assert.That(LibraryService.ListFamilies(host, includeLinks: false).Where(f => f.Source.Length > 0), Is.Empty);

            var root = Path.Combine(_lib, "linked");
            var s = new LibrarySettings { GroupByCategory = false };
            var report = ExportAll(host, linked.Take(3), root, s);
            Assert.That(Errors(report), Is.Empty);
            Assert.That(Directory.GetFiles(root, "*.rfa"), Has.Length.EqualTo(3));
        }
        finally { host.Close(false); }
    }
}
