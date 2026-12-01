using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using NUnit.Framework;
using Window = System.Windows.Window;

namespace DocumentLink.Tests.Revit;

/// <summary>
/// Screenshots for the user guide (docs/guide/images): every module window, every tab, filled with the test fixtures'
/// data (no client data). Run on demand: ./tools/run-tests.ps1 -Filter GuideShots
/// </summary>
[Explicit("Writes the user guide screenshots into docs/guide/images")]
public class GuideShots
{
    private UIApplication _uiapp = null!;
    private string _out = "";

    [OneTimeSetUp]
    public void Setup(UIApplication uiapp)
    {
        _uiapp = uiapp;
        // The adapter runs a copy of the test assembly elsewhere: find the repo from this source file (compile-time path).
        var dir = new DirectoryInfo(Path.GetDirectoryName(SourceFile())!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "guide"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "docs/guide not found above the test assembly");
        _out = Path.Combine(dir!.FullName, "docs", "guide", "images");
        if (Directory.Exists(_out)) foreach (var old in Directory.GetFiles(_out, "*.png")) File.Delete(old);
        Directory.CreateDirectory(_out);
        RevitTask.RunInline(uiapp);
    }

    private static string SourceFile([System.Runtime.CompilerServices.CallerFilePath] string path = "") => path;

    [OneTimeTearDown]
    public void TearDown() => RevitTask.RunInline(null);

    /// <summary>Lets bindings, async loads and debounce timers (200 ms) finish.</summary>
    private static void Pump(int ms = 600)
    {
        var until = DateTime.Now.AddMilliseconds(ms);
        do
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() => frame.Continue = false));
            Dispatcher.PushFrame(frame);
            Thread.Sleep(15);
        } while (DateTime.Now < until);
    }

    private static Window Open(Window w)
    {
        w.WindowStartupLocation = WindowStartupLocation.Manual;
        w.WindowState = WindowState.Normal;
        w.Left = -20000; w.Top = 0; w.Width = 1520; w.Height = 860; w.ShowActivated = false; w.ShowInTaskbar = false;
        w.Show();
        w.WindowState = WindowState.Normal; w.Left = -20000; w.Width = 1520; w.Height = 860; // saved window sizes are restored on load
        Pump(1500);
        return w;
    }

    private string Save(Window w, string name)
    {
        w.UpdateLayout();
        Pump(400);
        var root = (FrameworkElement)w.Content;
        var bmp = new RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(bmp));
        var file = Path.Combine(_out, name + ".png");
        using (var fs = File.Create(file)) enc.Save(fs);
        return file;
    }

    /// <summary>One PNG per tab: &lt;name&gt;-&lt;tab header&gt;.png.</summary>
    private List<string> ShootTabs(Window w, string name)
    {
        var files = new List<string>();
        var tabs = (TabControl)w.FindName("Tabs");
        for (var i = 0; i < tabs.Items.Count; i++)
        {
            tabs.SelectedIndex = i;
            Pump(900);
            var header = tabs.Items[i] is TabItem ti ? ti.Header?.ToString() ?? i.ToString() : i.ToString();
            files.Add(Save(w, $"{name}-{Slug(header)}"));
        }
        return files;
    }

    private static string Slug(string s) => new string(s.ToLowerInvariant().Select(c => char.IsLetterOrDigit(c) ? c : '-').ToArray()).Trim('-');

    private Document Activate(string path)
    {
        var ui = _uiapp.OpenAndActivateDocument(path);
        Pump(300);
        return ui.Document;
    }

    /// <summary>An A3 title block made from Revit's own template (empty, enough for sheets to show a title block).</summary>
    private string MakeTitleBlock()
    {
        var app = _uiapp.Application;
        var path = Path.Combine(Fixtures.Folder, "DL A3 Title Block.rfa");
        if (File.Exists(path)) return path;
        var rft = new[] { app.FamilyTemplatePath, $@"C:\ProgramData\Autodesk\RVT {app.VersionNumber}\Family Templates" }
            .Where(r => !string.IsNullOrEmpty(r) && Directory.Exists(r))
            .SelectMany(r => Directory.GetFiles(r, "A3 metric.rft", SearchOption.AllDirectories)).FirstOrDefault();
        if (rft is null) Assert.Inconclusive("No 'A3 metric.rft' title block template.");
        var fam = app.NewFamilyDocument(rft);
        try { fam.SaveAs(path, new SaveAsOptions { OverwriteExistingFile = true }); }
        finally { fam.Close(false); }
        return path;
    }

    /// <summary>A shared parameter file with a few office parameters in Public Documents (no user or client path).</summary>
    private static string NeutralSharedFile()
    {
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "Tessera Guide", "Office Shared Parameters.txt");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, string.Join("\r\n", new[]
        {
            "# This is a Revit shared parameter file.", "# Do not edit manually.",
            "*META\tVERSION\tMINVERSION", "META\t2\t1",
            "*GROUP\tID\tNAME", "GROUP\t1\tIdentity", "GROUP\t2\tFire",
            "*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE",
            "PARAM\t6f1c1e2a-1b11-4c7a-9a11-000000000001\tOFF_Room Code\tTEXT\t\t1\t1\tRoom code from the brief\t1\t0",
            "PARAM\t6f1c1e2a-1b11-4c7a-9a11-000000000002\tOFF_Zone\tTEXT\t\t1\t1\t\t1\t0",
            "PARAM\t6f1c1e2a-1b11-4c7a-9a11-000000000003\tOFF_Fire Rating\tTEXT\t\t2\t1\tMinutes\t1\t0",
            "PARAM\t6f1c1e2a-1b11-4c7a-9a11-000000000004\tOFF_Clear Width\tLENGTH\t\t1\t1\t\t1\t0",
            "",
        }));
        return path;
    }

    [Test, Order(1)]
    public void Guide_ArchitectureModel_ExcelSyncViewsSheetsParameters()
    {
        var titleBlock = MakeTitleBlock();
        var doc = Activate(Fixtures.BasicArch(_uiapp.Application));
        using (var t = new Transaction(doc, "Guide views and sheets"))
        {
            t.Start();
            // The fixture has levels but no plan views: one floor plan and one ceiling plan per level, a 3D view, a template.
            var types = new FilteredElementCollector(doc).OfClass(typeof(ViewFamilyType)).Cast<ViewFamilyType>().ToList();
            var floor = types.First(v => v.ViewFamily == ViewFamily.FloorPlan);
            var ceiling = types.FirstOrDefault(v => v.ViewFamily == ViewFamily.CeilingPlan);
            var levels = new FilteredElementCollector(doc).OfClass(typeof(Level)).Cast<Level>().OrderBy(l => l.Elevation).ToList();
            var plans = new List<ViewPlan>();
            foreach (var l in levels)
            {
                var p = ViewPlan.Create(doc, floor.Id, l.Id);
                p.Name = $"{l.Name} - Floor Plan";
                plans.Add(p);
                if (ceiling is not null) ViewPlan.Create(doc, ceiling.Id, l.Id).Name = $"{l.Name} - Ceiling Plan";
            }
            View3D.CreateIsometric(doc, types.First(v => v.ViewFamily == ViewFamily.ThreeDimensional).Id).Name = "3D - Overview";
            var template = plans[0].CreateViewTemplate();
            plans[0].CreateViewTemplate().Name = "DL Presentation Plan";
            template.Name = "DL Architectural Plan";
            foreach (var p in plans.Skip(1)) p.ViewTemplateId = template.Id;
            doc.LoadFamily(titleBlock, out Family tbFamily);
            var tb = tbFamily?.GetFamilySymbolIds().FirstOrDefault() ?? ElementId.InvalidElementId;
            for (var i = 0; i < 3; i++)
            {
                var s = ViewSheet.Create(doc, tb);
                s.SheetNumber = $"A-10{i + 1}";
                s.Name = $"Level {i + 1} Plan";
                if (i < 2 && Viewport.CanAddViewToSheet(doc, s.Id, plans[i].Id)) Viewport.Create(doc, s.Id, plans[i].Id, new XYZ(1, 0.7, 0));
            }
            t.Commit();
        }
        var shots = new List<string>();

        // Excel Sync: Model tab with Walls and a few parameters, the Schedules tab, then Preview / Edit.
        var excel = Open(new DocumentLink.UI.MainWindow());
        var vm = (DocumentLink.UI.ViewModels.MainViewModel)excel.DataContext;
        vm.Categories.FirstOrDefault(c => c.Item.BuiltInName == nameof(BuiltInCategory.OST_Walls))!.IsChecked = true;
        Pump(1500);
        var wanted = new[] { "Mark", "Comments", "Base Constraint", "Length", "Unconnected Height" };
        vm.AddCommand.Execute(vm.Available.Where(r => wanted.Contains(r.Name)).GroupBy(r => r.Name).Select(g => g.First()).ToList());
        Pump();
        shots.Add(Save(excel, "excel-sync-model"));
        vm.SelectedTabIndex = 3;
        Pump(1200);
        var schedule = vm.Categories.FirstOrDefault();
        if (schedule is not null) { schedule.IsChecked = true; Pump(1500); }
        shots.Add(Save(excel, "excel-sync-schedules"));
        vm.SelectedTabIndex = 0;
        Pump(1200);
        vm.SelectedTabIndex = DocumentLink.UI.ViewModels.MainViewModel.PreviewTabIndex;
        Pump(2500);
        shots.Add(Save(excel, "excel-sync-preview"));
        excel.Close();

        var views = Open(new DocumentLink.ViewManager.UI.ViewWindow());
        var tvm = ((DocumentLink.ViewManager.UI.ViewsViewModel)views.DataContext).Templates;
        tvm.Source = tvm.Sources.FirstOrDefault();
        Pump();
        foreach (var s in tvm.Settings.Take(4)) s.IsChecked = true;
        foreach (var d in tvm.Destinations) d.IsChecked = true;
        shots.AddRange(ShootTabs(views, "views"));
        shots.AddRange(ShootTabs(Open(new DocumentLink.SheetBuilder.UI.SheetWindow()), "sheets"));
        // Never show the machine's own shared parameter file (client paths): a neutral one while the window is open.
        var app = _uiapp.Application;
        var userShared = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = NeutralSharedFile();
            shots.AddRange(ShootTabs(Open(new DocumentLink.ParamManager.UI.ParamWindow()), "parameters"));
        }
        finally { app.SharedParametersFilename = userShared; }
        foreach (Window w in Application.Current?.Windows.OfType<Window>().Where(x => x.Left < -10000).ToList() ?? new List<Window>()) w.Close();
        TestContext.Out.WriteLine(string.Join("\n", shots));
    }

    [Test, Order(2)]
    public void Guide_FamiliesModel_FamiliesWindow()
    {
        var doc = Activate(FamilyFixtures.Project(_uiapp.Application));
        // Worksets tab needs a workshared model (in memory only, not saved).
        try { if (!doc.IsWorkshared) doc.EnableWorksharing("Shared Levels and Grids", "Architecture"); }
        catch (Exception ex) { TestContext.Out.WriteLine("worksharing: " + ex.Message); }
        if (doc.IsWorkshared)
            using (var t = new Transaction(doc, "Guide worksets"))
            {
                t.Start();
                foreach (var n in new[] { "Interior", "Furniture" }) if (WorksetTable.IsWorksetNameUnique(doc, n)) Workset.Create(doc, n);
                // A few instances, so Rename and Worksets show element counts.
                var i = 0;
                foreach (var sym in new FilteredElementCollector(doc).OfClass(typeof(FamilySymbol)).Cast<FamilySymbol>().Where(x => x.FamilyName.StartsWith("DL_")).Take(8))
                {
                    sym.Activate();
                    for (var k = 0; k < 1 + i % 3; k++) doc.Create.NewFamilyInstance(new XYZ(4 * i, 4 * k, 0), sym, Autodesk.Revit.DB.Structure.StructuralType.NonStructural);
                    i++;
                }
                t.Commit();
            }

        // A small library so Library Import has content, and Health results from reading every family once.
        var saved = SettingsStore.Current.FamilyLibrary;
        var lib = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments), "Tessera Guide", "Office Library");
        try
        {
            if (Directory.Exists(lib)) Directory.Delete(lib, true);
            var families = LibraryService.ListFamilies(doc, false);
            var s = new Core.Families.LibrarySettings { GroupByCategory = true, SubfolderDepth = 2 };
            foreach (var f in families.Take(6))
                LibraryService.Export(doc, f, Core.Families.LibraryPaths.Plan(Core.Families.LibraryPaths.Target(lib, f.Category, f.Name, s), s, DateTime.Now), s);

            var w = Open(new DocumentLink.FamilyManager.UI.FamilyWindow());
            var vm = (DocumentLink.FamilyManager.UI.FamiliesViewModel)w.DataContext;
            vm.Library.Apply(new Core.Families.LibrarySettings { Roots = { new Core.Families.LibraryRoot { Name = "Office library", Folder = lib } }, GroupByCategory = true, SubfolderDepth = 2 });
            vm.LibraryExport.Load(families);
            foreach (var r in vm.LibraryExport.Rows.Take(4)) r.IsChecked = true;
            var files = Core.Families.LibraryScanner.Scan(vm.Library.ToSettings().Roots);
            vm.LibraryImport.Load(files, files.Select(x => LibraryService.SavedIn(x.Path)).ToList(), LibraryService.FamilyNames(doc));
            var types = HealthService.ListTypes(doc);
            vm.Health.Load(types);
            var temp = Path.Combine(Path.GetTempPath(), "TesseraGuide", "health");
            var facts = types.GroupBy(x => x.FamilyId).ToDictionary(g => g.Key, g => HealthService.Read(doc, g.Key, temp));
            typeof(DocumentLink.FamilyManager.UI.HealthViewModel).GetField("_facts", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!
                .SetValue(vm.Health, facts);
            vm.Health.Evaluate();
            Pump();
            var shots = ShootTabs(w, "families");
            w.Close();
            TestContext.Out.WriteLine(string.Join("\n", shots));
        }
        finally
        {
            SettingsStore.Current.FamilyLibrary = saved;
            SettingsStore.Save();
        }
    }

    [Test, Order(3)]
    public void Guide_ElectricalModel_PanelsTab()
    {
        Activate(ElectricalFixtures.Project(_uiapp.Application));
        var excel = Open(new DocumentLink.UI.MainWindow());
        var vm = (DocumentLink.UI.ViewModels.MainViewModel)excel.DataContext;
        vm.SelectedTabIndex = (int)Core.Models.SourceTab.Panels;
        Pump(1500);
        foreach (var c in vm.Categories) c.IsChecked = true;
        Pump(1500);
        var file = Save(excel, "excel-sync-panels");
        excel.Close();
        TestContext.Out.WriteLine(file);
    }

    [Test, Order(4)]
    public void Guide_FamilyDocument_FamilyParametersAndNested()
    {
        var app = _uiapp.Application;
        Activate(FamilyFixtures.HostFamily(app));
        var userShared = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = NeutralSharedFile();
            var w = Open(new DocumentLink.ParamManager.UI.ParamWindow());
            foreach (var f in ShootTabs(w, "familydoc"))
            {
                var name = Path.GetFileNameWithoutExtension(f);
                var keep = name is "familydoc-family-parameters" or "familydoc-nested";
                if (keep) File.Copy(f, Path.Combine(_out, name.Replace("familydoc-", "parameters-") + ".png"), true);
                File.Delete(f);
            }
            w.Close();
        }
        finally { app.SharedParametersFilename = userShared; }
    }
}
