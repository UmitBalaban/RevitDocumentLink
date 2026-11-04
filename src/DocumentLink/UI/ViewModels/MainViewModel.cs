using System.Collections;
using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using DocumentLink.Core;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.UI.ViewModels;

public partial class CategoryRow : ObservableObject
{
    public required CategoryItem Item { get; init; }
    [ObservableProperty] private bool _isChecked;
    public string Label => $"{Item.Name}";
    public int Count => Item.Count;
}

/// <summary>Colour class of a parameter row (07_UI_V2 §2). A read-only type parameter is ReadOnly.</summary>
public enum ParamKind { Instance, Type, ReadOnly }

public partial class ParamRow : ObservableObject
{
    public required ParamInfo Info { get; init; }

    /// <summary>1-based Excel column order in the Selected list.</summary>
    [ObservableProperty] private int _index;
    public string IndexText => $"{Index}. ";
    partial void OnIndexChanged(int value) => OnPropertyChanged(nameof(IndexText));

    public string Name => Info.Name;
    public ParamKind Kind => Info.IsReadOnly ? ParamKind.ReadOnly : Info.Scope == ParamScope.Type ? ParamKind.Type : ParamKind.Instance;
    public bool IsReadOnlyType => Info.IsReadOnly && Info.Scope == ParamScope.Type;
    public string OriginTag => Info.Origin switch
    {
        ParamOrigin.Shared => "SHARED",
        ParamOrigin.ProjectOrFamily when Info.IsProjectParameter => "PROJECT",
        _ => "",
    };
    public string DataType => string.IsNullOrEmpty(Info.Unit) ? Info.DataType : $"{Info.DataType} · {Info.Unit}";
    public string GroupHeader => string.IsNullOrEmpty(Info.Group) ? "OTHER" : Info.Group.ToUpperInvariant();
    public string KindHeader => Kind switch { ParamKind.Instance => "INSTANCE", ParamKind.Type => "TYPE", _ => "READ-ONLY" };
    public string KindLabel => Kind switch
    {
        ParamKind.Instance => "Instance",
        ParamKind.Type => "Type",
        _ => Info.Scope == ParamScope.Type ? "Type · read-only" : "Instance · read-only",
    };

    public bool IsPartial => Info.Total > 0 && Info.Coverage < Info.Total;
    private double CoveragePercent => Info.Total == 0 ? 0 : 100.0 * Info.Coverage / Info.Total;
    // Floor so that 99.9 % never shows as 100 %.
    public string CoverageText => Info.Total == 0 ? "" : $"{Math.Floor(CoveragePercent):0}%";
    public string CoverageDetail => $"{Info.Coverage:N0} / {Info.Total:N0} elements ({Math.Floor(CoveragePercent):0} %)";

    public bool Matches(string search) =>
        Name.ContainsIgnoreCase(search) || Info.Group.ContainsIgnoreCase(search) || Info.Key.Id.ContainsIgnoreCase(search);
}

/// <summary>One entry of the tab strip: five source tabs + Preview / Edit.</summary>
public partial class TabInfo : ObservableObject
{
    public required string Name { get; init; }
    public string Glyph { get; init; } = "";
    /// <summary>Number of checked sources on the tab (0 = no badge).</summary>
    [ObservableProperty] private int _badge;
    /// <summary>★ = tab opened on start.</summary>
    [ObservableProperty] private bool _isDefault;
}

public sealed record DisciplineOption(Discipline Value, string Label)
{
    public override string ToString() => Label;
}

public enum ParamSortColumn { Name, DataType, Coverage }

/// <summary>Main window state. Model / Annotation tabs end-to-end (M1 picker + M2/M3 baseline).</summary>
public partial class MainViewModel : ObservableObject
{
    public const int PreviewTabIndex = 5;

    public static IReadOnlyList<string> GroupModes { get; } = new[] { "Group: parameter group", "Group: none (A–Z)", "Group: kind" };

    public static IReadOnlyList<DisciplineOption> DisciplineOptions { get; } =
        Enum.GetValues(typeof(Discipline)).Cast<Discipline>()
            .Select(d => new DisciplineOption(d, d == Discipline.All ? "All disciplines" : d.ToString()))
            .ToList();

    /// <summary>What each source tab remembers while another tab is open.</summary>
    private sealed class TabState
    {
        public HashSet<long> Checked = new();
        public List<ParamRow> Selected = new();
    }

    private readonly CultureInfo _culture = CultureInfo.InvariantCulture;
    private readonly Dictionary<SourceTab, TabState> _tabStates = new();
    private SourceTab? _categoriesTab;
    private Dictionary<string, ParamInfo> _infoByKey = new();
    private HashSet<ParamRow> _selectedSet = new();
    private int _scanVersion;
    private int _busyCount;
    private bool _bulkCategoryChange;
    private ParamSortColumn _sortColumn = ParamSortColumn.Name;
    private bool _sortDescending;

    public ObservableCollection<TabInfo> Tabs { get; } = new()
    {
        new TabInfo { Name = "Model" },
        new TabInfo { Name = "Annotation" },
        new TabInfo { Name = "Elements" },
        new TabInfo { Name = "Schedules" },
        new TabInfo { Name = "Spatial" },
        new TabInfo { Name = "Preview / Edit", Glyph = "▦" },
    };

    /// <summary>Group headers the user collapsed in the Available list (survives list refreshes).</summary>
    public HashSet<string> CollapsedGroups { get; } = new();

    public IReadOnlyList<RecentFile> RecentFiles => SettingsStore.Current.RecentFiles;

    public ObservableCollection<CategoryRow> Categories { get; } = new();
    public ObservableCollection<ParamRow> Available { get; } = new();
    public ObservableCollection<ParamRow> Selected { get; } = new();
    public ObservableCollection<Profile> Profiles { get; } = new();

    public ICollectionView CategoriesView { get; }
    public ListCollectionView AvailableView { get; }
    public ICollectionView SelectedView { get; }

    [ObservableProperty] private SourceTab _tab = SourceTab.Model;
    [ObservableProperty] private int _selectedTabIndex;
    [ObservableProperty] private bool _isPreviewTab;
    [ObservableProperty] private DisciplineOption _disciplineOption = DisciplineOptions[0];
    [ObservableProperty] private ElementScope _scope = ElementScope.WholeModel;
    [ObservableProperty] private string _categorySearch = "";
    [ObservableProperty] private bool _hideUnchecked;
    [ObservableProperty] private string _paramSearch = "";
    [ObservableProperty] private string _selectedSearch = "";
    [ObservableProperty] private bool _showInstance = true;
    [ObservableProperty] private bool _showType = true;
    [ObservableProperty] private bool _showReadOnly = true;
    [ObservableProperty] private int _groupModeIndex;
    [ObservableProperty] private bool _sortByType;
    [ObservableProperty] private bool _singleSheet;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "Ready";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _emptyText = "";
    [ObservableProperty] private ParamRow? _highlighted;
    [ObservableProperty] private Profile? _currentProfile;

    // Live counters (status bar, panel headers, legend chips)
    [ObservableProperty] private int _checkedCategoryCount;
    [ObservableProperty] private int _checkedElementCount;
    [ObservableProperty] private int _instanceCount;
    [ObservableProperty] private int _typeCount;
    [ObservableProperty] private int _readOnlyCount;
    [ObservableProperty] private string _coverageWarning = "";

    public MainViewModel()
    {
        CategoriesView = CollectionViewSource.GetDefaultView(Categories);
        CategoriesView.Filter = o => o is CategoryRow r &&
            (!HideUnchecked || r.IsChecked) &&
            Disciplines.Matches(r.Item.BuiltInName, DisciplineOption.Value) &&
            (string.IsNullOrWhiteSpace(CategorySearch) || r.Item.Name.ContainsIgnoreCase(CategorySearch));

        AvailableView = (ListCollectionView)CollectionViewSource.GetDefaultView(Available);
        AvailableView.Filter = o => o is ParamRow r && !_selectedSet.Contains(r) && MatchesSearch(r) && IsKindVisible(r.Kind);
        ApplyGrouping();

        SelectedView = new CollectionViewSource { Source = Selected }.View;
        SelectedView.Filter = o => o is ParamRow r && (string.IsNullOrWhiteSpace(SelectedSearch) || r.Matches(SelectedSearch));
        Selected.CollectionChanged += OnSelectedChanged;

        foreach (var p in ProfileStore.LoadAll()) Profiles.Add(p);

        var start = SettingsStore.Current.DefaultTab;
        if (start < 0 || start > PreviewTabIndex) start = 0;
        Tabs[start].IsDefault = true;
        _selectedTabIndex = start;
        _isPreviewTab = start == PreviewTabIndex;
        if (start < PreviewTabIndex) _tab = (SourceTab)start;
    }

    private TabState State(SourceTab tab) =>
        _tabStates.TryGetValue(tab, out var s) ? s : _tabStates[tab] = new TabState();

    /// <summary>★ tab: opened when the window starts.</summary>
    public void SetDefaultTab(int index)
    {
        foreach (var t in Tabs) t.IsDefault = false;
        Tabs[index].IsDefault = true;
        SettingsStore.Current.DefaultTab = index;
        SettingsStore.Save();
    }

    public int ParametersFound => Available.Count;
    public string FoundText => $"{Available.Count} found";
    public string CategoriesHeaderCount => $"{CheckedCategoryCount} / {Categories.Count}";

    /// <summary>Header checkbox of the category list: checks / unchecks all visible categories.</summary>
    public bool? AllCategoriesChecked
    {
        get
        {
            var visible = CategoriesView.Cast<CategoryRow>().ToList();
            var n = visible.Count(c => c.IsChecked);
            return n == 0 ? false : n == visible.Count ? true : null;
        }
        set => SetCategoriesChecked(CategoriesView.Cast<CategoryRow>().ToList(), value == true);
    }

    partial void OnCategorySearchChanged(string value) { CategoriesView.Refresh(); OnPropertyChanged(nameof(AllCategoriesChecked)); }
    partial void OnHideUncheckedChanged(bool value) { CategoriesView.Refresh(); OnPropertyChanged(nameof(AllCategoriesChecked)); }
    partial void OnParamSearchChanged(string value) => RefreshAvailable();
    partial void OnSelectedSearchChanged(string value) => SelectedView.Refresh();
    partial void OnShowInstanceChanged(bool value) => RefreshAvailable();
    partial void OnShowTypeChanged(bool value) => RefreshAvailable();
    partial void OnShowReadOnlyChanged(bool value) => RefreshAvailable();
    partial void OnGroupModeIndexChanged(int value) => ApplyGrouping();
    partial void OnScopeChanged(ElementScope value) => _ = LoadCategoriesAsync();
    partial void OnDisciplineOptionChanged(DisciplineOption value) { CategoriesView.Refresh(); OnPropertyChanged(nameof(AllCategoriesChecked)); }

    partial void OnSelectedTabIndexChanged(int value)
    {
        IsPreviewTab = value == PreviewTabIndex;
        if (IsPreviewTab || (int)Tab == value) return;

        // Park the current tab's checked categories and selected parameters, then restore the new tab's.
        var old = State(Tab);
        old.Checked = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToHashSet();
        old.Selected = Selected.ToList();
        Tabs[(int)Tab].Badge = old.Checked.Count;
        Tab = (SourceTab)value;
    }

    partial void OnTabChanged(SourceTab value)
    {
        var state = State(value);
        _selectedSet = new HashSet<ParamRow>(state.Selected);
        Selected.Clear();
        foreach (var r in state.Selected) Selected.Add(r);
        _ = LoadCategoriesAsync();
    }

    /// <summary>Column header click: sort A–Z, click again for Z–A (inside groups).</summary>
    public void SortBy(ParamSortColumn column)
    {
        _sortDescending = _sortColumn == column && !_sortDescending;
        _sortColumn = column;
        ApplyGrouping();
        OnPropertyChanged(nameof(SortGlyphName));
        OnPropertyChanged(nameof(SortGlyphDataType));
        OnPropertyChanged(nameof(SortGlyphCoverage));
    }

    private string SortGlyph(ParamSortColumn c) => _sortColumn != c ? "" : _sortDescending ? " ▼" : " ▲";
    public string SortGlyphName => SortGlyph(ParamSortColumn.Name);
    public string SortGlyphDataType => SortGlyph(ParamSortColumn.DataType);
    public string SortGlyphCoverage => SortGlyph(ParamSortColumn.Coverage);

    private bool MatchesSearch(ParamRow r) => string.IsNullOrWhiteSpace(ParamSearch) || r.Matches(ParamSearch);

    private bool IsKindVisible(ParamKind kind) => kind switch
    {
        ParamKind.Instance => ShowInstance,
        ParamKind.Type => ShowType,
        _ => ShowReadOnly,
    };

    private void ApplyGrouping()
    {
        using (AvailableView.DeferRefresh())
        {
            AvailableView.GroupDescriptions.Clear();
            switch (GroupModeIndex)
            {
                case 0:
                    AvailableView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ParamRow.GroupHeader)));
                    AvailableView.CustomSort = new RowComparer(r => r.GroupHeader, _sortColumn, _sortDescending);
                    break;
                case 2:
                    AvailableView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(ParamRow.KindHeader)));
                    AvailableView.CustomSort = new RowComparer(r => ((int)r.Kind).ToString(CultureInfo.InvariantCulture), _sortColumn, _sortDescending);
                    break;
                default:
                    AvailableView.CustomSort = new RowComparer(_ => "", _sortColumn, _sortDescending);
                    break;
            }
        }
    }

    /// <summary>Sorts by group key (always ascending), then by the chosen column, then name, then instance before type.</summary>
    private sealed class RowComparer(Func<ParamRow, string> group, ParamSortColumn column, bool descending) : IComparer
    {
        public int Compare(object? x, object? y)
        {
            if (x is not ParamRow a || y is not ParamRow b) return 0;
            var c = string.Compare(group(a), group(b), StringComparison.CurrentCultureIgnoreCase);
            if (c != 0) return c;
            c = column switch
            {
                ParamSortColumn.DataType => string.Compare(a.DataType, b.DataType, StringComparison.CurrentCultureIgnoreCase),
                ParamSortColumn.Coverage => a.Info.Coverage.CompareTo(b.Info.Coverage),
                _ => 0,
            };
            if (c == 0) c = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            if (descending) c = -c;
            return c != 0 ? c : a.Info.Scope.CompareTo(b.Info.Scope);
        }
    }

    // ---------- Categories ----------

    [RelayCommand]
    public async Task LoadCategoriesAsync()
    {
        // Refresh on the same tab keeps the current ticks; a tab switch restores that tab's parked ticks.
        if (_categoriesTab == Tab) State(Tab).Checked = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToHashSet();
        var keepChecked = State(Tab).Checked;
        _categoriesTab = Tab;
        if (Tab is not (SourceTab.Model or SourceTab.Annotation)) // TODO(M5/M6)
        {
            Categories.Clear();
            EmptyText = "This tab comes in a later milestone.";
            AfterCategoriesChanged(rescan: true);
            return;
        }

        await Busy("Reading categories…", async () =>
        {
            var tab = Tab;
            var type = tab == SourceTab.Model ? Autodesk.Revit.DB.CategoryType.Model : Autodesk.Revit.DB.CategoryType.Annotation;
            var scope = Scope;
            var items = await RevitTask.RunAsync(app => ElementSource.ListCategories(app, type, scope));
            if (tab != Tab) return; // the user switched tabs meanwhile; that tab loads its own list
            Categories.Clear();
            foreach (var i in items)
            {
                var row = new CategoryRow { Item = i, IsChecked = keepChecked.Contains(i.Id) };
                row.PropertyChanged += OnCategoryRowChanged;
                Categories.Add(row);
            }
            EmptyText = items.Count > 0 ? ""
                : scope == ElementScope.Selection ? "Nothing is selected in Revit. Select elements, then press ↻."
                : "No elements in this scope.";
            AfterCategoriesChanged(rescan: true);
        });
    }

    private void OnCategoryRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(CategoryRow.IsChecked) || _bulkCategoryChange) return;
        if (HideUnchecked) CategoriesView.Refresh();
        AfterCategoriesChanged(rescan: true);
    }

    private void SetCategoriesChecked(IEnumerable<CategoryRow> rows, bool check)
    {
        _bulkCategoryChange = true;
        try { foreach (var r in rows) r.IsChecked = check; }
        finally { _bulkCategoryChange = false; }
        if (HideUnchecked) CategoriesView.Refresh();
        AfterCategoriesChanged(rescan: true);
    }

    private void AfterCategoriesChanged(bool rescan)
    {
        OnPropertyChanged(nameof(AllCategoriesChecked));
        UpdateStatus();
        if (rescan) _ = ScanParametersAsync();
    }

    // ---------- Parameter scan ----------

    private async Task ScanParametersAsync()
    {
        // Debounce: clicking several categories quickly gives one scan.
        var version = ++_scanVersion;
        await Task.Delay(200);
        if (version != _scanVersion) return;

        var req = BuildRequest();
        if (req.CategoryIds.Count == 0) { ApplyScan(new List<ParamInfo>()); return; }

        await Busy("Scanning parameters…", async () =>
        {
            var infos = await RevitTask.RunAsync(app =>
                ParameterScanner.Scan(app.ActiveUIDocument.Document, ElementSource.Collect(app, req)));
            if (version == _scanVersion) ApplyScan(infos);
        });
    }

    private void ApplyScan(List<ParamInfo> infos)
    {
        var total = infos.Count > 0 ? infos[0].Total : 0;
        var rows = infos.Select(i => new ParamRow { Info = i }).ToList();
        var byKey = rows.ToDictionary(r => r.Info.Key.ToString());

        // Selected parameters survive a rescan; ones no longer found stay in the list with 0 % coverage.
        var newSelected = Selected.Select(s =>
        {
            if (byKey.TryGetValue(s.Info.Key.ToString(), out var r)) return r;
            s.Info.Coverage = 0;
            s.Info.Total = total;
            return new ParamRow { Info = s.Info };
        }).ToList();

        _infoByKey = infos.ToDictionary(i => i.Key.ToString());
        foreach (var s in newSelected) _infoByKey[s.Info.Key.ToString()] = s.Info;
        _selectedSet = new HashSet<ParamRow>(newSelected);

        Available.Clear();
        foreach (var r in rows) Available.Add(r);
        Selected.Clear();
        foreach (var s in newSelected) Selected.Add(s);
        Highlighted = null;
        RefreshAvailable();
    }

    private void RefreshAvailable()
    {
        AvailableView.Refresh();
        var candidates = Available.Where(r => !_selectedSet.Contains(r) && MatchesSearch(r)).ToList();
        InstanceCount = candidates.Count(r => r.Kind == ParamKind.Instance);
        TypeCount = candidates.Count(r => r.Kind == ParamKind.Type);
        ReadOnlyCount = candidates.Count(r => r.Kind == ParamKind.ReadOnly);
        OnPropertyChanged(nameof(ParametersFound));
        OnPropertyChanged(nameof(FoundText));
        UpdateStatus();
    }

    // ---------- Legend chips (filters) ----------

    public void ToggleKind(ParamKind kind)
    {
        switch (kind)
        {
            case ParamKind.Instance: ShowInstance = !ShowInstance; break;
            case ParamKind.Type: ShowType = !ShowType; break;
            default: ShowReadOnly = !ShowReadOnly; break;
        }
    }

    public void ShowOnlyKind(ParamKind kind)
    {
        ShowInstance = kind == ParamKind.Instance;
        ShowType = kind == ParamKind.Type;
        ShowReadOnly = kind == ParamKind.ReadOnly;
    }

    public void AddAllOfKind(ParamKind kind) =>
        AddRows(AvailableView.Cast<ParamRow>().Where(r => r.Kind == kind).ToList());

    // ---------- Add / remove / reorder (all accept the list's SelectedItems) ----------

    private static List<ParamRow> Rows(IList? items) => items?.OfType<ParamRow>().ToList() ?? new List<ParamRow>();

    [RelayCommand] private void Add(IList? items) => AddRows(Rows(items));
    [RelayCommand] private void AddAll() => AddRows(AvailableView.Cast<ParamRow>().ToList());
    [RelayCommand] private void Remove(IList? items) => RemoveRows(Rows(items));
    [RelayCommand] private void RemoveAll() => RemoveRows(Selected.ToList());

    private void AddRows(List<ParamRow> rows)
    {
        if (rows.Count == 0) return;
        // Keep the order the rows have in the Available list, not the click order.
        var wanted = new HashSet<ParamRow>(rows);
        foreach (var r in AvailableView.Cast<ParamRow>().Where(wanted.Contains).ToList())
            if (_selectedSet.Add(r)) Selected.Add(r);
        RefreshAvailable();
    }

    private void RemoveRows(List<ParamRow> rows)
    {
        if (rows.Count == 0) return;
        foreach (var r in rows)
        {
            _selectedSet.Remove(r);
            Selected.Remove(r);
        }
        RefreshAvailable();
    }

    [RelayCommand]
    private void MoveUp(IList? items)
    {
        var set = new HashSet<ParamRow>(Rows(items));
        for (var i = 1; i < Selected.Count; i++)
            if (set.Contains(Selected[i]) && !set.Contains(Selected[i - 1])) Selected.Move(i, i - 1);
    }

    [RelayCommand]
    private void MoveDown(IList? items)
    {
        var set = new HashSet<ParamRow>(Rows(items));
        for (var i = Selected.Count - 2; i >= 0; i--)
            if (set.Contains(Selected[i]) && !set.Contains(Selected[i + 1])) Selected.Move(i, i + 1);
    }

    [RelayCommand]
    private void MoveTop(IList? items)
    {
        var moving = InListOrder(items);
        for (var k = 0; k < moving.Count; k++) Selected.Move(Selected.IndexOf(moving[k]), k);
    }

    [RelayCommand]
    private void MoveBottom(IList? items)
    {
        foreach (var r in InListOrder(items)) Selected.Move(Selected.IndexOf(r), Selected.Count - 1);
    }

    [RelayCommand]
    private void SortSelected()
    {
        var sorted = Selected.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(r => r.Info.Scope).ToList();
        for (var k = 0; k < sorted.Count; k++) Selected.Move(Selected.IndexOf(sorted[k]), k);
    }

    private List<ParamRow> InListOrder(IList? items)
    {
        var set = new HashSet<ParamRow>(Rows(items));
        return Selected.Where(set.Contains).ToList();
    }

    private void OnSelectedChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        for (var i = 0; i < Selected.Count; i++) Selected[i].Index = i + 1;
    }

    /// <summary>Unchecks all categories and clears both parameter lists (01 §10.2).</summary>
    [RelayCommand]
    private void Reset()
    {
        _selectedSet.Clear();
        Selected.Clear();
        ParamSearch = "";
        SelectedSearch = "";
        SetCategoriesChecked(Categories.ToList(), false);
    }

    /// <summary>Drop on the Selected list: rows from Available are inserted, rows from Selected are moved.</summary>
    public void DropOnSelected(IReadOnlyList<ParamRow> rows, int index)
    {
        var moving = rows.Distinct().ToList();
        foreach (var r in moving)
        {
            var i = Selected.IndexOf(r);
            if (i < 0) continue;
            if (i < index) index--;
            Selected.RemoveAt(i);
        }
        index = Math.Max(0, Math.Min(index, Selected.Count));
        foreach (var r in moving)
        {
            Selected.Insert(index++, r);
            _selectedSet.Add(r);
        }
        RefreshAvailable();
    }

    public void RemoveSelectedRows(IReadOnlyList<ParamRow> rows) => RemoveRows(rows.ToList());

    // ---------- Context-menu actions ----------

    public void CheckOnly(CategoryRow row)
    {
        _bulkCategoryChange = true;
        try { foreach (var c in Categories) c.IsChecked = c == row; }
        finally { _bulkCategoryChange = false; }
        if (HideUnchecked) CategoriesView.Refresh();
        AfterCategoriesChanged(rescan: true);
    }

    /// <summary>Selects the in-scope elements of the given categories in Revit.</summary>
    public async Task SelectCategoriesInModelAsync(IReadOnlyList<CategoryRow> rows)
    {
        if (rows.Count == 0) return;
        var req = new ExportRequest { Tab = Tab, Scope = Scope, CategoryIds = rows.Select(r => r.Item.Id).ToList() };
        await Busy("Selecting in Revit…", async () =>
        {
            var n = await RevitTask.RunAsync(app => ElementSource.SelectInRevit(app, ElementSource.Collect(app, req)));
            Status = $"{n:N0} elements selected in Revit.";
        });
    }

    /// <summary>Selects the in-scope elements that do not have the parameter (07_UI_V2 §8).</summary>
    public async Task SelectElementsMissingAsync(ParamRow row)
    {
        var req = BuildRequest();
        if (req.CategoryIds.Count == 0) return;
        var key = row.Info.Key;
        await Busy("Selecting in Revit…", async () =>
        {
            var n = await RevitTask.RunAsync(app => ElementSource.SelectInRevit(app,
                ElementSource.Collect(app, req).Where(e => ParamResolver.Find(e, key) is null)));
            Status = n == 0 ? $"Every element has '{row.Name}'." : $"{n:N0} elements without '{row.Name}' selected in Revit.";
        });
    }

    // ---------- Export / import ----------

    [RelayCommand]
    private async Task ExportAsync()
    {
        var req = BuildRequest();
        if (req.CategoryIds.Count == 0) { MessageBox.Show("Please select at least one category.", "DocumentLink"); return; }

        var dlg = new SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "DocumentLink export.xlsx", OverwritePrompt = false };
        var folder = SettingsStore.Current.LastExportFolder;
        if (folder is not null && Directory.Exists(folder)) dlg.InitialDirectory = folder;
        if (dlg.ShowDialog() != true) return;

        await Busy("Exporting…", async () =>
        {
            var info = _infoByKey;
            var (sheets, opts) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                var els = ElementSource.Collect(app, req);
                var s = ValueReader.BuildSheets(doc, els, req, info);
                var o = new WorkbookOptions
                {
                    DocumentTitle = doc.Title,
                    DocumentGuid = doc.ProjectInformation?.UniqueId ?? "",
                    RevitVersion = app.Application.VersionNumber,
                };
                return (s, o);
            });
            await Task.Run(() => WorkbookWriter.Write(dlg.FileName, sheets, opts));
            SettingsStore.Current.LastExportFolder = Path.GetDirectoryName(dlg.FileName);
            SettingsStore.AddRecent(dlg.FileName);
            Status = $"Exported {sheets.Sum(s => s.Rows.Count)} elements to {Path.GetFileName(dlg.FileName)}";
            if (MessageBox.Show("Export finished. Open the file?", "DocumentLink", MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        });
    }

    [RelayCommand]
    private async Task ImportAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog() != true) return;
        await ImportFileAsync(dlg.FileName);
    }

    /// <summary>Import ▾ → recent file.</summary>
    public async Task ImportFileAsync(string file)
    {
        if (!File.Exists(file))
        {
            MessageBox.Show($"The file no longer exists:{Environment.NewLine}{file}", "DocumentLink");
            SettingsStore.Current.RecentFiles.RemoveAll(r => string.Equals(r.Path, file, StringComparison.OrdinalIgnoreCase));
            SettingsStore.Save();
            return;
        }

        await Busy("Importing…", async () =>
        {
            var read = await Task.Run(() => WorkbookReader.Read(file));
            SettingsStore.AddRecent(file);
            if (read.Problems.Count > 0)
                MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, read.Problems), "DocumentLink – import", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (read.Sheets.Count == 0) return;

            var changes = await RevitTask.RunAsync(app => DiffEngine.Diff(app.ActiveUIDocument.Document, read.Sheets, _culture));
            if (changes.Count == 0) { MessageBox.Show("No changes found – the model is up to date.", "DocumentLink"); return; }

            var vm = new ChangesViewModel(changes);
            var win = new ChangesWindow { DataContext = vm, Owner = Application.Current?.Windows.OfType<MainWindow>().FirstOrDefault() };
            if (win.ShowDialog() != true) return;

            var result = await RevitTask.RunAsync(app => ChangeApplier.Apply(app.ActiveUIDocument.Document, changes, _culture));
            var msg = $"Updated: {result.Applied}   Failed: {result.Failed}";
            if (result.Messages.Count > 0) msg += Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, result.Messages.Take(30));
            MessageBox.Show(msg, "DocumentLink – import result");
        });
    }

    [RelayCommand]
    private void SaveProfile()
    {
        var name = CurrentProfile?.Name ?? "Default";
        var p = new Profile
        {
            Name = name, Tab = Tab, Scope = Scope, SortByType = SortByType, SingleSheet = SingleSheet,
            Sources = Categories.Where(c => c.IsChecked).Select(c => c.Item.BuiltInName).ToList(),
            ParameterKeys = Selected.Select(s => s.Info.Key.ToString()).ToList(),
        };
        ProfileStore.Save(p);
        var existing = Profiles.FirstOrDefault(x => x.Name == name);
        if (existing is not null) Profiles.Remove(existing);
        Profiles.Add(p);
        CurrentProfile = p;
        Status = $"Profile '{name}' saved.";
    }
    // TODO(M4): Save as new / rename / delete / import / export profile, apply profile on selection.

    private ExportRequest BuildRequest() => new()
    {
        Tab = Tab,
        Scope = Scope,
        CategoryIds = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList(),
        Parameters = Selected.Select(s => s.Info.Key).ToList(),
        SortByType = SortByType,
        SingleSheet = SingleSheet,
    };

    private void UpdateStatus()
    {
        var cats = Categories.Where(c => c.IsChecked).ToList();
        CheckedCategoryCount = cats.Count;
        CheckedElementCount = cats.Sum(c => c.Count);
        OnPropertyChanged(nameof(CategoriesHeaderCount));
        if (_categoriesTab == Tab) Tabs[(int)Tab].Badge = cats.Count;

        var partial = Selected.Where(r => r.IsPartial).ToList();
        CoverageWarning = partial.Count switch
        {
            0 => "",
            1 => $"⚠ 1 selected parameter missing on {partial[0].Info.Total - partial[0].Info.Coverage:N0} elements",
            _ => $"⚠ {partial.Count} selected parameters missing on some elements",
        };
    }

    private async Task Busy(string text, Func<Task> work)
    {
        _busyCount++;
        IsBusy = true;
        BusyText = text;
        try { await work(); }
        catch (OperationCanceledException) { Status = "Cancelled."; }
        catch (Exception ex)
        {
            Log.Error("Operation failed", ex);
            MessageBox.Show(ex.Message, "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (--_busyCount == 0) { IsBusy = false; BusyText = "Ready"; }
            UpdateStatus();
        }
    }
}
