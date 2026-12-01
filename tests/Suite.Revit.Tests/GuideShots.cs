using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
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
        var dir = new DirectoryInfo(Path.GetDirectoryName(typeof(GuideShots).Assembly.Location)!);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "docs", "guide"))) dir = dir.Parent;
        Assert.That(dir, Is.Not.Null, "docs/guide not found above the test assembly");
        _out = Path.Combine(dir!.FullName, "docs", "guide", "images");
        Directory.CreateDirectory(_out);
        RevitTask.RunInline(uiapp);
    }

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
        w.Left = -20000; w.Top = 0; w.Width = 1360; w.Height = 800; w.ShowActivated = false; w.ShowInTaskbar = false;
        w.Show();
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

    [Test, Order(1)]
    public void Guide_ArchitectureModel_ExcelSyncViewsSheetsParameters()
    {
        var doc = Activate(Fixtures.BasicArch(_uiapp.Application));
        using (var t = new Transaction(doc, "Guide sheets"))
        {
            t.Start();
            var tb = new FilteredElementCollector(doc).OfCategory(BuiltInCategory.OST_TitleBlocks).WhereElementIsElementType().FirstElementId();
            var plans = new FilteredElementCollector(doc).OfClass(typeof(ViewPlan)).Cast<ViewPlan>().Where(v => !v.IsTemplate).Take(3).ToList();
            for (var i = 0; i < 3; i++)
            {
                var s = ViewSheet.Create(doc, tb);
                s.SheetNumber = $"A-10{i + 1}";
                s.Name = $"Level {i + 1} Plan";
                if (i < plans.Count && Viewport.CanAddViewToSheet(doc, s.Id, plans[i].Id)) Viewport.Create(doc, s.Id, plans[i].Id, new XYZ(1, 0.7, 0));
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

        shots.AddRange(ShootTabs(Open(new DocumentLink.ViewManager.UI.ViewWindow()), "views"));
        shots.AddRange(ShootTabs(Open(new DocumentLink.SheetBuilder.UI.SheetWindow()), "sheets"));
        shots.AddRange(ShootTabs(Open(new DocumentLink.ParamManager.UI.ParamWindow()), "parameters"));
        foreach (Window w in Application.Current?.Windows.OfType<Window>().Where(x => x.Left < -10000).ToList() ?? new List<Window>()) w.Close();
        TestContext.Out.WriteLine(string.Join("\n", shots));
    }

    [Test, Order(2)]
    public void Guide_FamiliesModel_FamiliesWindow()
    {
        Activate(FamilyFixtures.Project(_uiapp.Application));
        var w = Open(new DocumentLink.FamilyManager.UI.FamilyWindow());
        var shots = ShootTabs(w, "families");
        w.Close();
        TestContext.Out.WriteLine(string.Join("\n", shots));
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
}
