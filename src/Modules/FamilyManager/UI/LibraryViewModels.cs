using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Families;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.FamilyManager.UI;

/// <summary>Libraries and export settings shared by the Library Export and Library Import tabs; saved per user (docs/09 #37).</summary>
public sealed partial class LibraryState : ObservableObject
{
    public ObservableCollection<LibraryRoot> Libraries { get; } = new();
    public int[] Depths { get; } = { 0, 1, 2, 3 };
    public string[] Policies => ExistingPolicy.All;

    [ObservableProperty] private LibraryRoot? _selected;
    [ObservableProperty] private bool _groupByCategory = true;
    [ObservableProperty] private int _subfolderDepth;
    [ObservableProperty] private int _keepBackups = 10;
    [ObservableProperty] private bool _deleteRevitBackups = true;
    [ObservableProperty] private string _existing = ExistingPolicy.Backup;

    public Func<Window?>? Owner { get; set; }
    /// <summary>Raised when anything that changes target paths changes.</summary>
    public event Action? Changed;

    public LibraryState() => Apply(SettingsStore.Current.FamilyLibrary);

    public LibrarySettings ToSettings() => new()
    {
        Roots = Libraries.Select(l => new LibraryRoot { Name = l.Name, Folder = l.Folder }).ToList(),
        GroupByCategory = GroupByCategory, SubfolderDepth = SubfolderDepth, KeepBackups = Math.Max(0, KeepBackups),
        DeleteRevitBackups = DeleteRevitBackups, Existing = Existing,
    };

    private bool _loading;

    public void Apply(LibrarySettings s)
    {
        _loading = true;
        Libraries.Clear();
        foreach (var r in s.Roots) Libraries.Add(r);
        Selected = Libraries.FirstOrDefault();
        GroupByCategory = s.GroupByCategory;
        SubfolderDepth = Depths.Contains(s.SubfolderDepth) ? s.SubfolderDepth : 0;
        KeepBackups = s.KeepBackups;
        DeleteRevitBackups = s.DeleteRevitBackups;
        Existing = ExistingPolicy.All.Contains(s.Existing) ? s.Existing : ExistingPolicy.Backup;
        _loading = false;
        Save();
    }

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (!_loading) Save();
    }

    private void Save()
    {
        SettingsStore.Current.FamilyLibrary = ToSettings();
        SettingsStore.Save();
        Changed?.Invoke();
    }

    [RelayCommand]
    private void AddLibrary()
    {
        var folder = FolderPicker.Pick(Owner?.Invoke(), "Family library folder", Selected?.Folder);
        if (folder is null) return;
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "Add library", "Name of the library:", Path.GetFileName(folder.TrimEnd('\\')), "Add",
            s => s.Trim().Length == 0 ? "Enter a name." : Libraries.Any(l => l.Name == s.Trim()) ? "A library with this name exists." : null);
        if (name is null) return;
        var root = new LibraryRoot { Name = name.Trim(), Folder = folder };
        Libraries.Add(root);
        Selected = root;
        Save();
    }

    [RelayCommand]
    private void RemoveLibrary()
    {
        if (Selected is null) return;
        if (MessageBox.Show(Owner?.Invoke(), $"Remove library '{Selected.Name}' from the list?\n\nNo files are deleted.", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        Libraries.Remove(Selected);
        Selected = Libraries.FirstOrDefault();
        Save();
    }

    [RelayCommand]
    private void OpenFolder()
    {
        if (Selected is not null && Directory.Exists(Selected.Folder)) Process.Start("explorer.exe", $"\"{Selected.Folder}\"");
    }

    public void CaptureProfile(ModuleProfile p) => p.Values["Library.Settings"] = JsonSerializer.Serialize(ToSettings());

    public void ApplyProfile(ModuleProfile p)
    {
        if (p.Get("Library.Settings") is not { Length: > 0 } json) return;
        try { if (JsonSerializer.Deserialize<LibrarySettings>(json) is { } s) Apply(s); }
        catch (JsonException) { /* broken profile value: keep current settings */ }
    }
}

public sealed partial class ExportRow : ObservableObject
{
    public LibraryFamily Info { get; }
    public ExportRow(LibraryFamily info) => Info = info;
    public string Source => Info.Source.Length == 0 ? "This model" : Info.Source;
    public string Category => Info.Category;
    public string Name => Info.Name;
    public int Types => Info.Types;
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private string _target = "";
    [ObservableProperty] private string _action = "";
    [ObservableProperty] private string _result = "";
    public ExportPlan? Plan { get; set; }
}

/// <summary>Library Export tab (docs/suite/40 cl. 3).</summary>
public sealed partial class LibraryExportViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    public LibraryState Library { get; }
    public ObservableCollection<ExportRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<string> Categories { get; } = new();

    [ObservableProperty] private bool _includeLinks;
    [ObservableProperty] private bool _checkedOnly;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _categoryFilter = "All categories";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isRunning;

    public Func<Window?>? Owner { get; set; }

    public LibraryExportViewModel(LibraryState library)
    {
        Library = library;
        Library.Changed += Plan;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is ExportRow r && (!CheckedOnly || r.IsChecked)
            && (CategoryFilter == "All categories" || r.Category == CategoryFilter)
            && (Search.Length == 0 || r.Name.ContainsIgnoreCase(Search) || r.Source.ContainsIgnoreCase(Search));
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnCategoryFilterChanged(string value) => RowsView.Refresh();
    partial void OnCheckedOnlyChanged(bool value) => RowsView.Refresh();
    partial void OnIncludeLinksChanged(bool value) => _ = LoadAsync();

    public int CheckedCount => Rows.Count(r => r.IsChecked);

    [RelayCommand]
    public async Task LoadAsync()
    {
        var links = IncludeLinks;
        Status = "Reading families…";
        try
        {
            var families = await RevitTask.RunAsync(app => LibraryService.ListFamilies(app.ActiveUIDocument.Document, links));
            Load(families);
        }
        catch (Exception ex) { Fail("Reading families failed", ex); }
    }

    public void Load(IReadOnlyList<LibraryFamily> families)
    {
        var was = Rows.Where(r => r.IsChecked).Select(r => (r.Info.Source, r.Info.Name)).ToHashSet();
        Rows.Clear();
        foreach (var f in families)
        {
            var row = new ExportRow(f) { IsChecked = was.Contains((f.Source, f.Name)) };
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ExportRow.IsChecked)) OnPropertyChanged(nameof(CheckedCount)); };
            Rows.Add(row);
        }
        var keep = CategoryFilter;
        Categories.Clear();
        Categories.Add("All categories");
        foreach (var c in families.Select(f => f.Category).Distinct().OrderBy(c => c)) Categories.Add(c);
        CategoryFilter = Categories.Contains(keep) ? keep : "All categories";
        Plan();
        OnPropertyChanged(nameof(CheckedCount));
        Status = $"{families.Count} families" + (IncludeLinks ? $" ({families.Count(f => f.Source.Length > 0)} from links)" : "") + ". Tick families and choose a library.";
    }

    /// <summary>Computes target path and action for every row from the current settings.</summary>
    public void Plan()
    {
        var root = Library.Selected;
        var s = Library.ToSettings();
        var now = DateTime.Now;
        foreach (var r in Rows)
        {
            if (root is null) { r.Plan = null; r.Target = ""; r.Action = "choose a library"; continue; }
            var target = LibraryPaths.Target(root.Folder, r.Category, r.Name, s);
            r.Plan = LibraryPaths.Plan(target, s, now);
            r.Target = Path.GetDirectoryName(r.Plan.Target)!.Substring(Math.Min(root.Folder.Length, Path.GetDirectoryName(r.Plan.Target)!.Length)).TrimStart('\\');
            r.Action = r.Plan.Problem.Length > 0 ? $"{r.Plan.Action}: {r.Plan.Problem}" : r.Plan.Action;
        }
    }

    [RelayCommand]
    private void CheckShown(string? on)
    {
        var value = on == "true";
        foreach (var r in RowsView.Cast<ExportRow>().ToList()) r.IsChecked = value;
    }

    [RelayCommand]
    private async Task ExportAsync()
    {
        if (Library.Selected is null) { MessageBox.Show(Owner?.Invoke(), "Add a library folder first.", "DocumentLink"); return; }
        Plan();
        var rows = Rows.Where(r => r.IsChecked && r.Plan is not null).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Tick the families to export.", "DocumentLink"); return; }
        var s = Library.ToSettings();
        var root = Library.Selected!;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        var report = new List<ReportRow>();
        var watch = Stopwatch.StartNew();
        try
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (_cts.IsCancellationRequested)
                {
                    report.AddRange(rows.Skip(i).Select(r => new ReportRow(r.Name, "not exported", ReportResult.Warning, "cancelled")));
                    break;
                }
                var r = rows[i];
                Status = $"[{i + 1}/{rows.Count}] {r.Name}…";
                // Re-plan right before saving: an earlier row may have written the same path.
                var plan = LibraryPaths.Plan(LibraryPaths.Target(root.Folder, r.Category, r.Name, s), s, DateTime.Now);
                var info = r.Info;
                try
                {
                    var row = await RevitTask.RunAsync(app => LibraryService.Export(app.ActiveUIDocument.Document, info, plan, s));
                    report.Add(row);
                    r.Result = row.Result == ReportResult.Ok ? "exported" : row.Action;
                }
                catch (Exception ex) { report.Add(new ReportRow(r.Name, "failed", ReportResult.Error, ex.Message)); r.Result = "failed"; }
            }
        }
        finally
        {
            IsRunning = false;
            _cts = null;
        }
        var ok = report.Count(r => r.Result == ReportResult.Ok);
        Status = $"{ok} of {rows.Count} families exported in {watch.Elapsed.TotalSeconds:0} s.";
        Log.Info($"Library export: {ok}/{rows.Count} families to {root.Folder}, {watch.ElapsedMilliseconds} ms");
        ReportWindow.Open(Owner?.Invoke(), "Families – Library Export", report);
        Plan();
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        Status = "Stopping after the current family…";
    }

    public void CaptureProfile(ModuleProfile p) => p.Values["Library.IncludeLinks"] = IncludeLinks.ToString();
    public void ApplyProfile(ModuleProfile p) => IncludeLinks = p.GetBool("Library.IncludeLinks", IncludeLinks);

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}

public sealed partial class ImportRow : ObservableObject
{
    public LibraryFile File { get; }
    public ImportRow(LibraryFile file) => File = file;
    public string Library => File.Library;
    public string Folder => File.RelativeFolder;
    /// <summary>Tree group: "Library / folder".</summary>
    public string Group => File.RelativeFolder.Length == 0 ? File.Library : $"{File.Library} \\ {File.RelativeFolder}";
    public string Name => File.Name;
    public string Size => $"{File.Size / 1024.0:0} KB";
    public string Modified => File.Modified.ToString("yyyy-MM-dd HH:mm");
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private string _savedIn = "";
    [ObservableProperty] private bool _inModel;
    [ObservableProperty] private string _result = "";
}

/// <summary>Library Import tab (docs/suite/40 cl. 4).</summary>
public sealed partial class LibraryImportViewModel : ObservableObject
{
    private CancellationTokenSource? _cts;
    public LibraryState Library { get; }
    public ObservableCollection<ImportRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<string> LibraryNames { get; } = new();
    public string[] Policies => LoadPolicy.All;

    [ObservableProperty] private string _libraryFilter = "All libraries";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _checkedOnly;
    [ObservableProperty] private string _policy = LoadPolicy.KeepExisting;
    /// <summary>Show the library as a tree: groups per library  folder (collapsible).</summary>
    [ObservableProperty] private bool _groupByFolder = true;
    [ObservableProperty] private string _status = "Press Refresh to read the libraries.";
    [ObservableProperty] private bool _isRunning;

    public Func<Window?>? Owner { get; set; }

    public LibraryImportViewModel(LibraryState library)
    {
        Library = library;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is ImportRow r && (!CheckedOnly || r.IsChecked)
            && (LibraryFilter == "All libraries" || r.Library == LibraryFilter)
            && (Search.Length == 0 || r.Name.ContainsIgnoreCase(Search) || r.Folder.ContainsIgnoreCase(Search));
        ApplyGrouping();
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnLibraryFilterChanged(string value) => RowsView.Refresh();
    partial void OnCheckedOnlyChanged(bool value) => RowsView.Refresh();
    partial void OnGroupByFolderChanged(bool value) => ApplyGrouping();

    private void ApplyGrouping()
    {
        RowsView.GroupDescriptions.Clear();
        if (GroupByFolder) RowsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ImportRow.Group)));
    }

    public int CheckedCount => Rows.Count(r => r.IsChecked);

    [RelayCommand]
    public async Task RefreshAsync()
    {
        var roots = Library.ToSettings().Roots;
        if (roots.Count == 0) { Status = "No libraries yet – add one on the Library Export tab."; return; }
        Status = "Reading libraries…";
        try
        {
            var watch = Stopwatch.StartNew();
            var files = await Task.Run(() => LibraryScanner.Scan(roots));
            var paths = files.Select(f => f.Path).ToList();
            var (names, versions) = await RevitTask.RunAsync(app =>
                (LibraryService.FamilyNames(app.ActiveUIDocument.Document), paths.Select(LibraryService.SavedIn).ToList()));
            Load(files, versions, names);
            Log.Info($"Library scan: {files.Count} families in {roots.Count} libraries, {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception ex) { Fail("Reading the libraries failed", ex); }
    }

    public void Load(IReadOnlyList<LibraryFile> files, IReadOnlyList<string> versions, ISet<string> inModel)
    {
        var was = Rows.Where(r => r.IsChecked).Select(r => r.File.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Rows.Clear();
        for (var i = 0; i < files.Count; i++)
        {
            var row = new ImportRow(files[i]) { SavedIn = versions[i], InModel = inModel.Contains(files[i].Name), IsChecked = was.Contains(files[i].Path) };
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(ImportRow.IsChecked)) OnPropertyChanged(nameof(CheckedCount)); };
            Rows.Add(row);
        }
        var keep = LibraryFilter;
        LibraryNames.Clear();
        LibraryNames.Add("All libraries");
        foreach (var n in files.Select(f => f.Library).Distinct()) LibraryNames.Add(n);
        LibraryFilter = LibraryNames.Contains(keep) ? keep : "All libraries";
        OnPropertyChanged(nameof(CheckedCount));
        Status = $"{files.Count} families in {files.Select(f => f.Library).Distinct().Count()} libraries, {Rows.Count(r => r.InModel)} already in the model.";
    }

    [RelayCommand]
    private void CheckShown(string? on)
    {
        var value = on == "true";
        foreach (var r in RowsView.Cast<ImportRow>().ToList()) r.IsChecked = value;
    }

    [RelayCommand]
    private async Task LoadFamiliesAsync()
    {
        var rows = Rows.Where(r => r.IsChecked).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Tick the families to load.", "DocumentLink"); return; }
        var policy = Policy;
        _cts = new CancellationTokenSource();
        IsRunning = true;
        var report = new List<ReportRow>();
        var watch = Stopwatch.StartNew();
        try
        {
            for (var i = 0; i < rows.Count; i++)
            {
                if (_cts.IsCancellationRequested)
                {
                    report.AddRange(rows.Skip(i).Select(r => new ReportRow(r.Name, "not loaded", ReportResult.Warning, "cancelled")));
                    break;
                }
                var r = rows[i];
                Status = $"[{i + 1}/{rows.Count}] {r.Name}…";
                var path = r.File.Path;
                try
                {
                    var row = await RevitTask.RunAsync(app => LibraryService.Load(app.ActiveUIDocument.Document, path, policy));
                    report.Add(row);
                    r.Result = row.Action;
                    if (row.Result == ReportResult.Ok) r.InModel = true;
                }
                catch (Exception ex) { report.Add(new ReportRow(r.Name, "failed", ReportResult.Error, ex.Message)); r.Result = "failed"; }
            }
        }
        finally
        {
            IsRunning = false;
            _cts = null;
        }
        Status = $"{report.Count(r => r.Action == "loaded")} loaded, {report.Count(r => r.Action == "updated")} updated, " +
                 $"{report.Count(r => r.Result != ReportResult.Ok)} skipped or failed – {watch.Elapsed.TotalSeconds:0} s.";
        Log.Info($"Library import ({policy}): {Status}");
        ReportWindow.Open(Owner?.Invoke(), "Families – Library Import", report);
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        Status = "Stopping after the current family…";
    }

    public void CaptureProfile(ModuleProfile p) => p.Values["Library.LoadPolicy"] = Policy;
    public void ApplyProfile(ModuleProfile p) { if (Policies.Contains(p.Get("Library.LoadPolicy"))) Policy = p.Get("Library.LoadPolicy"); }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
