using System.Diagnostics;
using System.Windows;
using Window = System.Windows.Window;
using Color = System.Windows.Media.Color;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Application = Autodesk.Revit.ApplicationServices.Application;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Families;
using DocumentLink.Core.Revit;
using DocumentLink.FamilyManager.UI;
using DocumentLink.Infrastructure;
using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>
/// The owner's manual test lists, run as far as possible without clicks: window view models are filled with real model data,
/// the windows are rendered to PNG (%LocalAppData%\DocumentLink\TestShots) and WPF binding errors are collected.
/// </summary>
public class ScenarioTests
{
    private Application _app = null!;
    public static string ShotFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "DocumentLink", "TestShots");

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _app = uiapp.Application;
        Directory.CreateDirectory(ShotFolder);
    }

    /// <summary>Collects "System.Windows.Data Error" messages (wrong binding paths) while a window is shown.</summary>
    private sealed class BindingErrors : TraceListener
    {
        public List<string> Errors { get; } = new();
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message is not null) Errors.Add(message); }
    }

    private static BindingErrors Listen()
    {
        PresentationTraceSources.Refresh();
        PresentationTraceSources.DataBindingSource.Switch.Level = SourceLevels.Error;
        var l = new BindingErrors();
        PresentationTraceSources.DataBindingSource.Listeners.Add(l);
        return l;
    }

    private static void Pump()
    {
        var frame = new System.Windows.Threading.DispatcherFrame();
        System.Windows.Threading.Dispatcher.CurrentDispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background,
            new Action(() => frame.Continue = false));
        System.Windows.Threading.Dispatcher.PushFrame(frame);
    }

    /// <summary>Shows the window off screen, selects each tab and saves a PNG per tab.</summary>
    private static List<string> Shoot(Window w, string name, int a, int b = -1, int c = -1, bool keep = false)
    {
        var files = new List<string>();
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.Left = -20000; w.Top = 0; w.Width = 1400; w.Height = 820; w.ShowActivated = false; w.ShowInTaskbar = false;
        w.Show();
        var tc = (TabControl)w.FindName("Tabs");
        foreach (var t in new[] { a, b, c }.Where(x => x >= 0))
        {
            tc.SelectedIndex = t;
            Pump(); w.UpdateLayout(); Pump();
            var root = (FrameworkElement)w.Content;
            var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(root);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            var file = Path.Combine(ShotFolder, $"{name}_{t}.png");
            using (var fs = File.Create(file)) enc.Save(fs);
            files.Add(file);
        }
        if (!keep) w.Close();
        return files;
    }

    [Test]
    public void Scenario_Families_LibraryAndHealth_WithModelData()
    {
        var saved = SettingsStore.Current.FamilyLibrary; // the window saves library settings; put the user's back afterwards
        var lib = Path.Combine(Path.GetTempPath(), "DocumentLinkTests", "scn_" + Guid.NewGuid().ToString("N"));
        var doc = _app.OpenDocumentFile(FamilyFixtures.Project(_app));
        var errors = Listen();
        try
        {
            var families = LibraryService.ListFamilies(doc, false);
            var types = HealthService.ListTypes(doc);
            var temp = Path.Combine(lib, "_tmp");
            var facts = types.GroupBy(t => t.FamilyId).ToDictionary(g => g.Key, g => HealthService.Read(doc, g.Key, temp));

            // Export two families with the service so the import tab has a real library (with a sub-folder tree).
            var s = new LibrarySettings { GroupByCategory = true, SubfolderDepth = 2 };
            foreach (var f in families.Take(3))
                LibraryService.Export(doc, f, LibraryPaths.Plan(LibraryPaths.Target(lib, f.Category, f.Name, s), s, DateTime.Now), s);

            var w = new FamilyWindow();
            var vm = (FamiliesViewModel)w.DataContext;
            vm.Library.Apply(new LibrarySettings { Roots = { new LibraryRoot { Name = "Test library", Folder = lib } }, GroupByCategory = true, SubfolderDepth = 2 });
            vm.LibraryExport.Load(families);
            vm.LibraryExport.Rows[0].IsChecked = true;
            vm.LibraryExport.Rows[1].IsChecked = true;
            // 1. Library Export: every row has a target folder and an action; existing files are "overwrite + backup".
            Assert.That(vm.LibraryExport.Rows.Select(r => r.Action), Is.All.Not.Empty);
            Assert.That(vm.LibraryExport.Rows.Take(3).Select(r => r.Action), Is.All.EqualTo("overwrite + backup"));
            Assert.That(vm.LibraryExport.Rows[0].Target, Is.EqualTo(Path.Combine("Generic Models", "DL")).Or.EqualTo(Path.Combine("Generic Models", "DL", "Fam")));
            Assert.That(vm.LibraryExport.CheckedCount, Is.EqualTo(2));

            // 2. Library Import: tree by library / folder, Revit version and "in model".
            var files = LibraryScanner.Scan(vm.Library.ToSettings().Roots);
            vm.LibraryImport.Load(files, files.Select(f => LibraryService.SavedIn(f.Path)).ToList(), LibraryService.FamilyNames(doc));
            Assert.That(vm.LibraryImport.Rows, Has.Count.EqualTo(3));
            Assert.That(vm.LibraryImport.Rows.Select(r => r.SavedIn), Is.All.EqualTo(_app.VersionNumber));
            Assert.That(vm.LibraryImport.Rows.Select(r => r.InModel), Is.All.True);
            Assert.That(vm.LibraryImport.RowsView.Groups, Is.Not.Null.And.Count.GreaterThanOrEqualTo(1), "tree groups");
            vm.LibraryImport.GroupByFolder = false;
            Assert.That(vm.LibraryImport.RowsView.Groups, Is.Null.Or.Empty);
            vm.LibraryImport.GroupByFolder = true;

            // 3. Health: results appear once facts are in; changing a rule re-evaluates at once.
            vm.Health.Load(types);
            typeof(HealthViewModel).GetField("_facts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(vm.Health, facts);
            vm.Health.Evaluate();
            Assert.That(vm.Health.Rows.Select(r => r.Status), Has.No.Member(HealthStatus.NotChecked));
            var noParams = vm.Health.Rule(HealthRuleSet.NoParameters);
            var warnings = vm.Health.Rows.Count(r => r.Status == HealthStatus.Warning);
            noParams.Severity = Severity.Error;
            Assert.That(vm.Health.Rows.Count(r => r.Status == HealthStatus.Error), Is.EqualTo(FamilyFixtures.Targets), "20 empty families become errors live");
            noParams.Severity = Severity.Off;
            Assert.That(vm.Health.Rows.Count(r => r.Status == HealthStatus.Warning), Is.LessThan(warnings));
            noParams.Severity = Severity.Warning;
            vm.Health.SetSelection(vm.Health.Rows.Take(1));
            Assert.That(vm.Health.Details, Does.Contain(vm.Health.Rows[0].Family));

            var shots = Shoot(w, "families", 2, 4, 3, keep: true);
            var grid = (DataGrid)w.FindName("ImportGrid");
            var narrow = grid.Columns.Where(c => c.Width.IsAbsolute && c.ActualWidth < c.Width.Value - 1).Select(c => $"{c.Header}: {c.ActualWidth:0}").ToList();
            w.Close();
            Assert.That(narrow, Is.Empty, "import columns keep their widths");
            TestContext.Out.WriteLine(string.Join("\n", shots));
            Assert.That(errors.Errors, Is.Empty, string.Join("\n", errors.Errors.Take(10)));
        }
        finally
        {
            PresentationTraceSources.DataBindingSource.Listeners.Remove(errors);
            SettingsStore.Current.FamilyLibrary = saved;
            SettingsStore.Save();
            doc.Close(false);
            try { Directory.Delete(lib, true); } catch (IOException) { }
        }
    }

    [Test]
    public void Scenario_Windows_NewControls_NoBindingErrors()
    {
        var errors = Listen();
        try
        {
            var shots = new List<string>();
            shots.AddRange(Shoot(new DocumentLink.ViewManager.UI.ViewWindow(), "views", 0, 2));
            shots.AddRange(Shoot(new DocumentLink.SheetBuilder.UI.SheetWindow(), "sheets", 0, 1));
            shots.AddRange(Shoot(new DocumentLink.ParamManager.UI.ParamWindow(), "params", 2));
            TestContext.Out.WriteLine(string.Join("\n", shots));
            Assert.That(errors.Errors, Is.Empty, string.Join("\n", errors.Errors.Take(10)));
        }
        finally { PresentationTraceSources.DataBindingSource.Listeners.Remove(errors); }
    }
}
