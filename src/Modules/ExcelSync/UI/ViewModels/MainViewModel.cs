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
    /// <summary>Schedules are listed without a count (counting would need one collector per schedule).</summary>
    public string CountText => Item.Count > 0 ? Item.Count.ToString("N0") : "";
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

    public bool IsPartial => Info.Total > 0 && Info.Coverage < Info.Total && !IsMissing;
    /// <summary>Selected (e.g. from a profile) but on none of the checked elements: greyed, kept, not exported.</summary>
    public bool IsMissing => Info.Total > 0 && Info.Coverage == 0;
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
    public const int PreviewTabIndex = 6;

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
        new TabInfo { Name = "Panels" },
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
    /// <summary>Export by type: one row per type, type parameters only (comparison 2026-12-01, P1).</summary>
    [ObservableProperty] private bool _exportByType;
    public bool CanExportByType => Tab is not (SourceTab.Spatial or SourceTab.Panels);
    [ObservableProperty] private bool _singleSheet;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _busyText = "Ready";
    /// <summary>0–100 while a long operation reports progress; -1 = indeterminate.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ProgressIndeterminate))]
    private double _progress = -1;
    public bool ProgressIndeterminate => IsBusy && Progress < 0;
    partial void OnIsBusyChanged(bool value) => OnPropertyChanged(nameof(ProgressIndeterminate));
    [ObservableProperty] private bool _canCancel;
    [ObservableProperty] private bool _isExportPopupOpen;
    [ObservableProperty] private string _exportPath = "";
    [ObservableProperty] private bool _exportOpenFile = SettingsStore.Current.ExportOpenFile;
    [ObservableProperty] private bool _exportInstructions = SettingsStore.Current.ExportInstructions;
    [ObservableProperty] private bool _exportProtect = SettingsStore.Current.ExportProtect;
    /// <summary>Schedules tab only: export as Revit shows the schedule (read-only file).</summary>
    [ObservableProperty] private bool _keepScheduleFormatting;
    /// <summary>With keep formatting: "3000 mm" becomes the number 3000.</summary>
    [ObservableProperty] private bool _removeUnitSymbols;
    /// <summary>Also list and export elements of loaded links (Model, Annotation, Spatial tabs); their rows are read-only.</summary>
    [ObservableProperty] private bool _includeLinks;
    /// <summary>Model / Elements: only elements inside the active 3D view's section box (+ offset mm).</summary>
    [ObservableProperty] private bool _useSectionBox;
    [ObservableProperty] private double _sectionBoxOffset;
    public bool CanUseSectionBox => Tab is SourceTab.Model or SourceTab.Elements;
    partial void OnUseSectionBoxChanged(bool value) { if (!_quietProfileChange) _ = LoadCategoriesAsync(); }
    partial void OnSectionBoxOffsetChanged(double value) { if (UseSectionBox && !_quietProfileChange) _ = LoadCategoriesAsync(); }
    private double? BoxOffset => UseSectionBox && CanUseSectionBox ? SectionBoxOffset : null;
    public bool CanIncludeLinks => Tab is SourceTab.Model or SourceTab.Annotation or SourceTab.Spatial;
    partial void OnIncludeLinksChanged(bool value) { if (!_quietProfileChange) _ = LoadCategoriesAsync(); }
    public bool IsSchedulesTab => Tab == SourceTab.Schedules;
    /// <summary>Keep formatting: schedules as Revit draws them, or panel schedules (one sheet per panel).</summary>
    public bool CanKeepFormatting => Tab is SourceTab.Schedules or SourceTab.Panels;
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
            (string.IsNullOrWhiteSpace(CategorySearch) || r.Item.Name.ContainsIgnoreCase(CategorySearch) || r.Item.Group.ContainsIgnoreCase(CategorySearch));

        AvailableView = (ListCollectionView)CollectionViewSource.GetDefaultView(Available);
        AvailableView.Filter = o => o is ParamRow r && !_selectedSet.Contains(r) && MatchesSearch(r) && IsKindVisible(r.Kind);
        ApplyGrouping();

        SelectedView = new CollectionViewSource { Source = Selected }.View;
        SelectedView.Filter = o => o is ParamRow r && (string.IsNullOrWhiteSpace(SelectedSearch) || r.Matches(SelectedSearch));
        Selected.CollectionChanged += OnSelectedChanged;

        foreach (var p in ProfileStore.LoadAll()) Profiles.Add(p);
        _singleSheet = SettingsStore.Current.ExportSingleSheet;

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
    partial void OnScopeChanged(ElementScope value)
    {
        if (!_quietProfileChange) _ = LoadCategoriesAsync();
    }
    partial void OnDisciplineOptionChanged(DisciplineOption value) { CategoriesView.Refresh(); OnPropertyChanged(nameof(AllCategoriesChecked)); }

    partial void OnSelectedTabIndexChanged(int value)
    {
        IsPreviewTab = value == PreviewTabIndex;
        if (IsPreviewTab && !HasPreview && Categories.Any(c => c.IsChecked)) _ = RefreshPreviewAsync();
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
        OnPropertyChanged(nameof(CanExportByType));
        OnPropertyChanged(nameof(IsSchedulesTab));
        OnPropertyChanged(nameof(CanKeepFormatting));
        OnPropertyChanged(nameof(CanIncludeLinks));
        OnPropertyChanged(nameof(CanUseSectionBox));
        var state = State(value);
        _selectedSet = new HashSet<ParamRow>(state.Selected);
        Selected.Clear();
        foreach (var r in state.Selected) Selected.Add(r);
        if (!_quietProfileChange) _ = LoadCategoriesAsync();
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
        var profile = _pendingProfile;
        _pendingProfile = null;
        _categoriesTab = Tab;
        ApplySourceGrouping();
        await Busy($"Reading {SourceListTitle.ToLowerInvariant()}…", async () =>
        {
            var tab = Tab;
            var scope = Scope;
            var links = IncludeLinks && CanIncludeLinks;
            var box = BoxOffset;
            var items = await RevitTask.RunAsync(app => tab switch
            {
                SourceTab.Elements => ElementSource.ListTypes(app, scope, box),
                SourceTab.Schedules => ElementSource.ListSchedules(app, scope),
                SourceTab.Spatial => ElementSource.ListSpatial(app, scope, links),
                SourceTab.Panels => PanelSource.ListPanels(app, scope),
                SourceTab.Model => ElementSource.ListCategories(app, Autodesk.Revit.DB.CategoryType.Model, scope, links, box),
                _ => ElementSource.ListCategories(app, Autodesk.Revit.DB.CategoryType.Annotation, scope, links),
            });
            if (tab != Tab) return; // the user switched tabs meanwhile; that tab loads its own list
            if (profile is not null)
            {
                var wanted = new HashSet<string>(profile.Sources);
                keepChecked = items.Where(i => wanted.Contains(SourceKey(tab, i))).Select(i => i.Id).ToHashSet();
            }
            Categories.Clear();
            foreach (var i in items)
            {
                var row = new CategoryRow { Item = i, IsChecked = keepChecked.Contains(i.Id) };
                row.PropertyChanged += OnCategoryRowChanged;
                Categories.Add(row);
            }
            EmptyText = items.Count > 0 ? ""
                : scope == ElementScope.Selection ? "Nothing is selected in Revit. Select elements, then press ↻."
                : tab == SourceTab.Panels ? "No electrical equipment in this scope."
                : "No elements in this scope.";
            AfterCategoriesChanged(rescan: true);
            if (profile is not null) ReportProfileGaps(profile);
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
            var (infos, fields) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                var elements = ElementSource.Collect(app, req);
                var i = ParameterScanner.Scan(doc, elements);
                if (req.Tab == SourceTab.Spatial && elements.Count == 0)
                {
                    // No rooms / spaces yet: offer the parameters of a temporary one, so an empty template can be exported.
                    var spaces = (long)(int)Autodesk.Revit.DB.BuiltInCategory.OST_MEPSpaces;
                    var rooms = (long)(int)Autodesk.Revit.DB.BuiltInCategory.OST_Rooms;
                    var bic = req.CategoryIds.Contains(spaces) && !req.CategoryIds.Contains(rooms)
                        ? Autodesk.Revit.DB.BuiltInCategory.OST_MEPSpaces : Autodesk.Revit.DB.BuiltInCategory.OST_Rooms;
                    i = SpatialCreate.ScanTemplate(doc, bic);
                }
                var f = req.Tab switch
                {
                    SourceTab.Schedules => ElementSource.ScheduleFields(doc, req.ScheduleIds),
                    SourceTab.Spatial => ElementSource.SpatialDefaultFields.Select(b => (b.ToString(), "")).ToList(),
                    SourceTab.Panels => PanelSource.DefaultFields.Select(b => (b.ToString(), "")).ToList(),
                    _ => null,
                };
                return (i, f);
            });
            if (version != _scanVersion) return;
            ApplyScan(infos);
            if (fields is not null && Selected.Count == 0) SelectScheduleFields(fields);
        });
    }

    /// <summary>Schedules / Spatial: pre-selects the schedule's fields (or Number, Name, Level, Phase) in order, only when nothing is selected yet.</summary>
    private void SelectScheduleFields(List<(string BuiltIn, string Name)> fields)
    {
        var added = 0;
        foreach (var (builtIn, name) in fields)
        {
            var match = Available
                .Where(r => builtIn.Length > 0
                    ? r.Info.Key.Origin == ParamOrigin.BuiltIn && r.Info.Key.Id == builtIn
                    : r.Info.Key.Origin != ParamOrigin.BuiltIn && r.Name == name)
                .OrderBy(r => r.Info.Key.Scope) // instance before type
                .FirstOrDefault()
                ?? Available.FirstOrDefault(r => r.Name == name);
            if (match is not null && _selectedSet.Add(match)) { Selected.Add(match); added++; }
        }
        if (added > 0) RefreshAvailable();
    }

    // ---------- Source list per tab ----------

    /// <summary>Header of the left list: what the checked rows are on this tab.</summary>
    public string SourceListTitle => Tab switch
    {
        SourceTab.Elements => "Types",
        SourceTab.Schedules => "Schedules",
        SourceTab.Panels => "Panels",
        _ => "Categories",
    };

    /// <summary>Elements and Schedules lists are grouped (by category); Model / Annotation are flat.</summary>
    private void ApplySourceGrouping()
    {
        OnPropertyChanged(nameof(SourceListTitle));
        var grouped = Tab is SourceTab.Elements or SourceTab.Schedules or SourceTab.Panels;
        if (grouped == CategoriesView.GroupDescriptions.Count > 0) return;
        if (grouped) CategoriesView.GroupDescriptions.Add(new PropertyGroupDescription("Item.Group"));
        else CategoriesView.GroupDescriptions.Clear();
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

    // ---------- Project standards: Object Styles ----------

    /// <summary>Project Standards workbook: Object Styles + Line Styles (editable) and Families (read-only).</summary>
    public async Task ExportObjectStylesAsync()
    {
        var dlg = new SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Project Standards.xlsx", Title = "Export project standards" };
        if (dlg.ShowDialog() != true) return;
        if (IsFileLocked(dlg.FileName)) { MessageBox.Show($"{Path.GetFileName(dlg.FileName)} is open in another program. Close it and try again.", "Tessera"); return; }
        await Busy("Reading project standards…", async () =>
        {
            var (rows, patterns, materials, types) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (ObjectStyleService.Read(doc), ObjectStyleService.Patterns(doc), ObjectStyleService.Materials(doc), HealthService.ListTypes(doc));
            });
            var (oc, od) = ObjectStyleTable.ToGrid(rows, patterns, materials);
            var (lc, ld) = LineStyleTable.ToGrid(rows, patterns);
            var (fc, fd) = FamilyListTable.ToGrid(types.Select(t => (t.Category, t.FamilyName, t.TypeName, t.Instances, t.IsInPlace)));
            await Task.Run(() => GridExcel.Write(dlg.FileName, new[]
            {
                new GridSheet(ObjectStyleTable.Sheet, oc, od), new GridSheet(LineStyleTable.Sheet, lc, ld), new GridSheet(FamilyListTable.Sheet, fc, fd),
            }));
            Status = $"{rows.Count} object styles, {ld.Count} line styles, {fd.Count} family types exported. Edit, then Import project standards (a Line Styles row without Id creates a line style).";
            Log.Info($"Project standards export: {rows.Count} object styles, {ld.Count} line styles, {fd.Count} types -> {dlg.FileName}");
            if (ExportOpenFile) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        });
    }

    public async Task ImportObjectStylesAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", Title = "Import project standards" };
        if (dlg.ShowDialog() != true) return;
        var rows = new List<ObjectStyleRow>();
        var lines = new List<ObjectStyleRow>();
        var problems = new List<string>();
        try
        {
            var hasObjects = GridExcel.HasSheet(dlg.FileName, ObjectStyleTable.Sheet);
            var hasLines = GridExcel.HasSheet(dlg.FileName, LineStyleTable.Sheet);
            if (!hasObjects && !hasLines) throw new InvalidDataException($"No '{ObjectStyleTable.Sheet}' or '{LineStyleTable.Sheet}' sheet.");
            if (hasObjects) { var (r, p) = ObjectStyleTable.FromGrid(GridExcel.Read(dlg.FileName, ObjectStyleTable.Sheet)); rows = r; problems.AddRange(p); }
            if (hasLines) { var (r, p) = LineStyleTable.FromGrid(GridExcel.Read(dlg.FileName, LineStyleTable.Sheet)); lines = r; problems.AddRange(p); }
        }
        catch (Exception ex) { MessageBox.Show($"This is not a project standards workbook from Tessera:\n{ex.Message}", "Tessera"); return; }
        var created = lines.Count(l => l.Id == 0);
        if (ChoiceDialog.Ask(DialogOwner, "Import project standards",
                $"{rows.Count} object styles and {lines.Count} line styles read{(created > 0 ? $" ({created} without Id: created when missing)" : "")}" +
                $"{(problems.Count > 0 ? $", {problems.Count} values skipped" : "")}. Changed values are written to the model in one Undo step.",
                "Import", "Cancel") != 0) return;
        await Busy("Writing project standards…", async () =>
        {
            var report = await RevitTask.RunAsync(app => ObjectStyleService.Apply(app.ActiveUIDocument.Document, rows, lines));
            report.InsertRange(0, problems.Select(p => new Core.Staging.ReportRow("Workbook", "skipped", Core.Staging.ReportResult.Warning, p)));
            var set = report.Count(r => r.Result == Core.Staging.ReportResult.Ok && r.Action.EndsWith(" set"));
            var made = report.Count(r => r.Action == "line style created");
            Status = $"Project standards: {set} values changed{(made > 0 ? $", {made} line styles created" : "")}.";
            Log.Info($"Project standards import: {set} values, {made} line styles from {dlg.FileName}");
            ReportWindow.Open(DialogOwner, "Project standards import", report);
        });
    }

    // ---------- View tools (Show / Isolate / Section box / Reset) ----------

    /// <summary>Runs a view tool on the elements of the given categories (or of all checked ones when null).</summary>
    public async Task ViewToolAsync(string tool, IReadOnlyList<CategoryRow>? rows = null)
    {
        var req = rows is null ? BuildRequest() : new ExportRequest { Tab = Tab, Scope = Scope, CategoryIds = rows.Select(r => r.Item.Id).ToList() };
        if (req.CategoryIds.Count == 0) { Status = "Check at least one category first."; return; }
        await Busy($"{tool} in Revit…", async () =>
        {
            var n = await RevitTask.RunAsync(app =>
            {
                var elements = ElementSource.Collect(app, req);
                return tool switch
                {
                    "Isolate" => ViewTools.Isolate(app, elements),
                    "Section box" => ViewTools.SectionBox(app, elements),
                    _ => ViewTools.Show(app, elements),
                };
            });
            Status = tool switch
            {
                "Isolate" => n == 0 ? "None of these elements is in the active view." : $"{n:N0} elements isolated in the active view (temporary – Reset view ends it).",
                "Section box" => n == 0 ? "No element with geometry." : $"Section box around {n:N0} elements.",
                _ => $"{n:N0} elements shown.",
            };
        });
    }

    /// <summary>Schedules tab: makes the schedule the active view in Revit.</summary>
    public async Task OpenScheduleAsync(CategoryRow row)
    {
        var id = row.Item.Id;
        if (Tab == SourceTab.Panels) { await OpenPanelScheduleAsync(id); return; }
        await Busy("Opening the schedule…", async () =>
            await RevitTask.RunAsync(app => { if (app.ActiveUIDocument.Document.GetElement(id.ToElementId()) is Autodesk.Revit.DB.View v) app.ActiveUIDocument.RequestViewChange(v); }));
    }

    /// <summary>Panels tab: opens the panel's schedule; a panel without one gets it created first (as Revit's Create Panel Schedule does).</summary>
    private async Task OpenPanelScheduleAsync(long panelId) =>
        await Busy("Opening the panel schedule…", async () =>
        {
            var created = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                var view = PanelSource.ScheduleOf(doc, panelId);
                var made = view is null;
                if (view is null)
                {
                    using var t = new Autodesk.Revit.DB.Transaction(doc, "DocumentLink: create panel schedule");
                    t.Start();
                    view = Autodesk.Revit.DB.Electrical.PanelScheduleView.CreateInstanceView(doc, panelId.ToElementId());
                    t.Commit();
                }
                app.ActiveUIDocument.RequestViewChange(view);
                return made;
            });
            Status = created ? "The panel had no schedule – one was created (Undo removes it)." : "Panel schedule opened.";
        });

    [RelayCommand]
    private Task Isolate() => ViewToolAsync("Isolate");

    [RelayCommand]
    private Task SectionBox() => ViewToolAsync("Section box");

    [RelayCommand]
    private async Task ResetView() =>
        await Busy("Resetting the view…", async () => Status = await RevitTask.RunAsync(ViewTools.Reset));

    // ---------- Export / import ----------

    /// <summary>Export popup "Layout": 0 = one sheet per category, 1 = single sheet.</summary>
    public int ExportLayoutIndex
    {
        get => SingleSheet ? 1 : 0;
        set => SingleSheet = value == 1;
    }

    partial void OnSingleSheetChanged(bool value) => OnPropertyChanged(nameof(ExportLayoutIndex));

    private const int ReadBatch = 1000;
    private CancellationTokenSource? _cts;

    /// <summary>Main Export button / Ctrl+E: asks for the file, then exports with the popup's options.</summary>
    [RelayCommand]
    private async Task ExportAsync()
    {
        if (!CheckExportable()) return;
        var path = await AskExportPathAsync(ExportPath);
        if (path is null) return;
        ExportPath = path;
        await RunExportAsync(path);
    }

    /// <summary>Export ▾: opens the options popup with a suggested file name.</summary>
    public async Task OpenExportPopupAsync()
    {
        if (string.IsNullOrWhiteSpace(ExportPath) || !Directory.Exists(Path.GetDirectoryName(ExportPath)))
            ExportPath = await SuggestExportPathAsync();
        IsExportPopupOpen = true;
    }

    [RelayCommand]
    private async Task BrowseExportPathAsync()
    {
        IsExportPopupOpen = false; // the file dialog would open behind the popup
        var path = await AskExportPathAsync(ExportPath);
        if (path is not null) ExportPath = path;
        IsExportPopupOpen = true;
    }

    [RelayCommand]
    private async Task ConfirmExportAsync()
    {
        var path = ExportPath.Trim();
        if (!path.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)) path += ".xlsx";
        var dir = Path.GetDirectoryName(path);
        if (!Path.IsPathRooted(path) || string.IsNullOrEmpty(dir) || !Directory.Exists(dir))
        {
            MessageBox.Show("Please choose an existing folder for the workbook (Browse…).", "Tessera");
            return;
        }
        if (!CheckExportable()) return;
        ExportPath = path;
        IsExportPopupOpen = false;
        await RunExportAsync(path);
    }

    [RelayCommand]
    private void CancelOperation() => _cts?.Cancel();

    private bool CheckExportable()
    {
        if (!Categories.Any(c => c.IsChecked))
        {
            MessageBox.Show("Please select at least one category.", "Tessera");
            return false;
        }
        return true;
    }

    private async Task<string?> AskExportPathAsync(string current)
    {
        var suggestion = string.IsNullOrWhiteSpace(current) ? await SuggestExportPathAsync() : current;
        var dlg = new SaveFileDialog
        {
            Filter = "Excel workbook (*.xlsx)|*.xlsx",
            FileName = Path.GetFileName(suggestion),
            OverwritePrompt = false, // an existing workbook gets new sheets; clashes are asked about later
        };
        var dir = Path.GetDirectoryName(suggestion);
        if (!string.IsNullOrEmpty(dir) && Directory.Exists(dir)) dlg.InitialDirectory = dir;
        return dlg.ShowDialog() == true ? dlg.FileName : null;
    }

    /// <summary>"&lt;model&gt;_&lt;Category&gt;.xlsx" in the last export folder (or Documents).</summary>
    private async Task<string> SuggestExportPathAsync()
    {
        var folder = SettingsStore.Current.LastExportFolder;
        if (folder is null || !Directory.Exists(folder))
            folder = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);

        string title;
        try { title = await RevitTask.RunAsync(app => app.ActiveUIDocument?.Document.Title ?? "Revit"); }
        catch { title = "Revit"; }

        var cats = Categories.Where(c => c.IsChecked).ToList();
        var what = cats.Count == 1 ? cats[0].Item.Name.Replace(" ", "") : Tab.ToString();
        var name = $"{title}_{what}";
        foreach (var ch in Path.GetInvalidFileNameChars()) name = name.Replace(ch, '_');
        return Path.Combine(folder, name + ".xlsx");
    }

    private static bool IsFileLocked(string path)
    {
        if (!File.Exists(path)) return false;
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            return false;
        }
        catch (IOException) { return true; }
    }

    /// <summary>
    /// Reads the planned sheets' values (export and Preview / Edit). In batches: Revit runs one batch per idle cycle,
    /// the window repaints and Cancel works in between.
    /// </summary>
    private async Task<List<SheetData>> ReadSheetsAsync(List<(string Name, List<long> Ids)> plan, List<ParamInfo> columns, CancellationToken ct)
    {
        var total = Math.Max(1, plan.Sum(p => p.Ids.Count));
        var done = 0;
        var sheets = new List<SheetData>();
        for (int i = 0; i < plan.Count; i++)
        {
            var (name, ids) = plan[i];
            var sheet = new SheetData { Name = name, Columns = columns };
            for (int start = 0; start < ids.Count; start += ReadBatch)
            {
                ct.ThrowIfCancellationRequested();
                BusyText = $"Reading values [{i + 1}/{plan.Count} sheets] · {done:N0} / {total:N0} elements";
                Progress = 90.0 * done / total;
                var batch = ids.GetRange(start, Math.Min(ReadBatch, ids.Count - start));
                sheet.Rows.AddRange(await RevitTask.RunAsync(app => ValueReader.ReadRows(app.ActiveUIDocument.Document, batch, columns)));
                done += batch.Count;
            }
            ct.ThrowIfCancellationRequested();
            BusyText = $"Building dropdown lists [{i + 1}/{plan.Count} sheets]";
            await RevitTask.RunAsync(app => ValueReader.AddLists(app.ActiveUIDocument.Document, sheet));
            sheets.Add(sheet);
        }
        return sheets;
    }

    /// <summary>Schedules tab: export the schedules as Revit draws them (read-only file, not importable).</summary>
    private async Task RunFormattedScheduleExportAsync(string path)
    {
        var ids = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList();
        if (ids.Count == 0) { MessageBox.Show("Check at least one schedule.", "Tessera"); return; }
        await Busy("Reading schedules…", async () =>
        {
            var tables = await RevitTask.RunAsync(app => ids.Select(id => ScheduleTables.Read(app.ActiveUIDocument.Document, id)).ToList());
            var removeUnits = RemoveUnitSymbols;
            await Task.Run(() => ScheduleExcel.Write(path, tables, removeUnits: removeUnits));
            Log.Info($"Formatted schedule export: {tables.Count} schedules, {tables.Sum(t => t.Rows.Count)} rows -> {path}");
            Status = $"{tables.Count} schedules exported with formatting (read-only, can't be imported back).";
            if (ExportOpenFile) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        });
    }

    /// <summary>Panels tab: each checked panel's schedule as Revit draws it, one sheet per panel (read-only file).</summary>
    private async Task RunFormattedPanelExportAsync(string path)
    {
        var ids = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList();
        if (ids.Count == 0) { MessageBox.Show("Check at least one panel.", "Tessera"); return; }
        await Busy("Reading panel schedules…", async () =>
        {
            var tables = await RevitTask.RunAsync(app => ids.Select(id => PanelSource.ReadFormatted(app.ActiveUIDocument.Document, id)).ToList());
            var removeUnits = RemoveUnitSymbols;
            await Task.Run(() => ScheduleExcel.Write(path, tables, removeUnits: removeUnits));
            Log.Info($"Formatted panel export: {tables.Count} panels -> {path}");
            Status = $"{tables.Count} panel schedules exported with formatting (read-only, can't be imported back).";
            if (ExportOpenFile) System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        });
    }

    private async Task RunExportAsync(string path)
    {
        SaveExportOptions();
        if (IsFileLocked(path))
        {
            MessageBox.Show($"{Path.GetFileName(path)} is open in another program (Excel?). Close it and export again.", "Tessera");
            return;
        }
        if (Tab == SourceTab.Schedules && KeepScheduleFormatting) { await RunFormattedScheduleExportAsync(path); return; }
        if (Tab == SourceTab.Panels && KeepScheduleFormatting) { await RunFormattedPanelExportAsync(path); return; }

        var req = BuildRequest();
        var columns = ValueReader.Columns(req, _infoByKey);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        CanCancel = true;
        try
        {
            await Busy("Collecting elements…", async () =>
            {
                var (plan, opts) = await RevitTask.RunAsync(app =>
                {
                    var doc = app.ActiveUIDocument.Document;
                    var p = ElementSource.PlanSheets(app, req);
                    var o = new WorkbookOptions
                    {
                        DocumentTitle = doc.Title,
                        DocumentGuid = doc.ProjectInformation?.UniqueId ?? "",
                        RevitVersion = app.Application.VersionNumber,
                        IncludeInstructions = ExportInstructions,
                        ProtectReadOnly = ExportProtect,
                    };
                    return (p, o);
                });
                if (plan.Count == 0) { MessageBox.Show("No elements to export in this scope.", "Tessera"); return; }

                var replace = true;
                var clashes = await Task.Run(() => WorkbookWriter.Conflicts(path, plan.Select(p => p.Name)));
                if (clashes.Count > 0)
                {
                    var list = string.Join(", ", clashes.Take(8)) + (clashes.Count > 8 ? $" and {clashes.Count - 8} more" : "");
                    var choice = ChoiceDialog.Ask(DialogOwner, "The workbook already has these sheets",
                        $"{Path.GetFileName(path)} already contains: {list}.\n\n" +
                        "Replace them with the new export, or keep both (the new sheets get a \" (2)\" suffix)?",
                        "Replace sheets", "Keep both", "Cancel");
                    if (choice is < 0 or 2) { Status = "Export cancelled."; return; }
                    replace = choice == 0;
                }
                opts = new WorkbookOptions
                {
                    DocumentTitle = opts.DocumentTitle, DocumentGuid = opts.DocumentGuid, RevitVersion = opts.RevitVersion,
                    IncludeInstructions = opts.IncludeInstructions, ProtectReadOnly = opts.ProtectReadOnly,
                    ReplaceExistingSheets = replace,
                };

                var sheets = await ReadSheetsAsync(plan, columns, ct);

                var progress = new Progress<(int Index, int Count)>(p =>
                {
                    BusyText = p.Index < p.Count ? $"Writing sheet [{p.Index + 1}/{p.Count}]" : "Saving workbook…";
                    Progress = 90 + 10.0 * p.Index / Math.Max(1, p.Count);
                });
                IProgress<(int, int)> report = progress;
                await Task.Run(() => WorkbookWriter.Write(path, sheets, opts, (i, n) => report.Report((i, n)), ct));
                CanCancel = false;

                SettingsStore.Current.LastExportFolder = Path.GetDirectoryName(path);
                var dropped = req.ByType ? req.Parameters.Count(k => k.Scope == ParamScope.Instance) : 0;
                Status = $"Exported {sheets.Sum(s => s.Rows.Count):N0} {(req.ByType ? "types" : "elements")} to {Path.GetFileName(path)}" +
                         (dropped > 0 ? $" – {dropped} instance parameters left out (Export by type has type parameters only)" : "");
                Status = $"Exported {sheets.Sum(s => s.Rows.Count):N0} elements to {Path.GetFileName(path)}";
                Log.Info($"Export: {sheets.Count} sheets, {sheets.Sum(s => s.Rows.Count)} rows, {columns.Count} columns → {path}");
                if (ExportOpenFile)
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
            });
        }
        finally
        {
            CanCancel = false;
            Progress = -1;
            _cts.Dispose();
            _cts = null;
        }
    }

    private void SaveExportOptions()
    {
        var s = SettingsStore.Current;
        s.ExportOpenFile = ExportOpenFile;
        s.ExportInstructions = ExportInstructions;
        s.ExportProtect = ExportProtect;
        s.ExportSingleSheet = SingleSheet;
        SettingsStore.Save();
    }

    private static Window? DialogOwner => MainWindow.Current;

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
            MessageBox.Show($"The file no longer exists:{Environment.NewLine}{file}", "Tessera");
            SettingsStore.Current.RecentFiles.RemoveAll(r => string.Equals(r.Path, file, StringComparison.OrdinalIgnoreCase));
            SettingsStore.Save();
            return;
        }

        if (IsFileLocked(file))
        {
            MessageBox.Show($"{Path.GetFileName(file)} is open in Excel. Save and close it, then import again.", "Tessera");
            return;
        }

        await Busy("Reading workbook…", async () =>
        {
            var firstPass = true;
            while (true) // loops when the user presses Reset values in the Changes window
            {
                BusyText = "Reading workbook…";
                var read = await Task.Run(() => WorkbookReader.Read(file));
                if (firstPass)
                {
                    SettingsStore.AddRecent(file);
                    if (read.Problems.Count > 0)
                        MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, read.Problems), "Tessera – import",
                            MessageBoxButton.OK, MessageBoxImage.Warning);
                    if (read.Sheets.Count == 0) return;
                }

                // numbers are parsed with the culture the workbook was written with (01 §6.3), not the OS culture
                var culture = WorkbookCulture(read.Meta);
                BusyText = "Comparing with the model…";
                var (changes, docTitle, docGuid) = await RevitTask.RunAsync(app =>
                {
                    var doc = app.ActiveUIDocument.Document;
                    return (DiffEngine.Diff(doc, read.Sheets, culture), doc.Title, doc.ProjectInformation?.UniqueId ?? "");
                });

                if (firstPass && read.Meta.TryGetValue("documentGuid", out var guid) && guid.Length > 0 && guid != docGuid)
                {
                    read.Meta.TryGetValue("documentTitle", out var fromTitle);
                    var go = ChoiceDialog.Ask(DialogOwner, "This workbook comes from another model",
                        $"It was exported from '{fromTitle}', but the active model is '{docTitle}'. " +
                        "Rows are matched by element UniqueId, so most of them will probably not be found.",
                        "Continue", "Cancel");
                    if (go != 0) { Status = "Import cancelled."; return; }
                }
                firstPass = false;

                if (changes.Count == 0) { MessageBox.Show("No changes found – the model already matches the workbook.", "Tessera"); return; }

                var vm = new ChangesViewModel(changes, $"{Path.GetFileName(file)} → {docTitle}");
                var win = new ChangesWindow { DataContext = vm, Owner = DialogOwner };
                var ok = win.ShowDialog() == true;
                if (vm.ResetRequested) continue;
                if (!ok) { Status = "Import cancelled – nothing was changed."; return; }

                BusyText = "Updating the model…";
                var result = await RevitTask.RunAsync(app => ChangeApplier.Apply(app.ActiveUIDocument.Document, changes, culture));
                Status = $"Import: {result.Applied:N0} updated, {result.Failed:N0} failed.";
                Log.Info($"Import {file}: applied {result.Applied}, failed {result.Failed}, skipped {result.Skipped}");
                ShowImportResult(file, changes, result);
                return;
            }
        });
    }

    private static CultureInfo WorkbookCulture(IReadOnlyDictionary<string, string> meta)
    {
        try { return meta.TryGetValue("culture", out var c) ? CultureInfo.GetCultureInfo(c) : CultureInfo.InvariantCulture; }
        catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
    }

    /// <summary>01 §6.1 step 7: updated / skipped / failed, with Copy report and Export report.</summary>
    private void ShowImportResult(string file, List<CellChange> changes, ApplyResult result)
    {
        var summary = $"{Path.GetFileName(file)}: {result.Applied:N0} updated, {result.Skipped:N0} skipped, {result.Failed:N0} failed";
        var details = result.Messages.Count == 0 ? "" :
            Environment.NewLine + Environment.NewLine + string.Join(Environment.NewLine, result.Messages.Take(12)) +
            (result.Messages.Count > 12 ? $"{Environment.NewLine}… and {result.Messages.Count - 12} more (see the report)" : "");
        var heading = result.Failed == 0 ? "Model updated" : "Model updated with problems";
        var body = $"{result.Applied:N0} updated · {result.Skipped:N0} skipped · {result.Failed:N0} failed.{Environment.NewLine}" +
                   $"Undo restores everything in one step.{details}";

        var choice = ChoiceDialog.Ask(DialogOwner, heading, body, "Close", "Copy report", "Export report…");
        if (choice == 1)
        {
            Clipboard.SetText(ReportWriter.ToText(changes, summary));
            Status = "Import report copied to the clipboard.";
        }
        else if (choice == 2)
        {
            var dlg = new SaveFileDialog
            {
                Filter = "Excel workbook (*.xlsx)|*.xlsx",
                FileName = Path.GetFileNameWithoutExtension(file) + "_import report.xlsx",
                InitialDirectory = Path.GetDirectoryName(file),
            };
            if (dlg.ShowDialog() != true) return;
            ReportWriter.Write(dlg.FileName, changes, summary);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(dlg.FileName) { UseShellExecute = true });
        }
    }

    // ---------- Profiles (01 §4) ----------

    /// <summary>Selecting a profile in the combo applies it; set while the combo is changed from code.</summary>
    private bool _quietProfileChange;
    /// <summary>Profile whose categories are ticked by the next LoadCategoriesAsync.</summary>
    private Profile? _pendingProfile;

    public bool HasProfile => CurrentProfile is not null;

    partial void OnCurrentProfileChanged(Profile? value)
    {
        OnPropertyChanged(nameof(HasProfile));
        if (!_quietProfileChange && value is not null) _ = ApplyProfileAsync(value);
    }

    private void SelectProfileQuietly(Profile? p)
    {
        _quietProfileChange = true;
        try { CurrentProfile = p; }
        finally { _quietProfileChange = false; }
    }

    /// <summary>Profile from the current window state. Sources/parameters the model lacks are kept from <paramref name="previous"/>.</summary>
    private Profile Snapshot(string name, Profile? previous)
    {
        var listed = new HashSet<string>(Categories.Select(c => SourceKey(Tab, c.Item)));
        var sources = Categories.Where(c => c.IsChecked).Select(c => SourceKey(Tab, c.Item)).ToList();
        if (previous is not null && previous.Tab == Tab)
            sources.AddRange(previous.Sources.Where(s => !listed.Contains(s) && !sources.Contains(s)));

        return new Profile
        {
            Name = name, Tab = Tab, Scope = Scope, SortByType = SortByType, SingleSheet = SingleSheet, ByType = ExportByType, IncludeLinks = IncludeLinks,
            Sources = sources,
            // missing (greyed) parameters are part of Selected, so they stay in the profile
            Parameters = Selected.Select(s => new ProfileParameter { Key = s.Info.Key.ToString(), Name = s.Info.Name }).ToList(),
            IncludeInstructions = ExportInstructions, ProtectReadOnly = ExportProtect, OpenFileAfterExport = ExportOpenFile,
        };
    }

    private void Store(Profile p, Profile? replaces = null)
    {
        ProfileStore.Save(p);
        var old = replaces ?? Profiles.FirstOrDefault(x => string.Equals(x.Name, p.Name, StringComparison.OrdinalIgnoreCase));
        if (old is not null) Profiles.Remove(old);
        var at = 0;
        while (at < Profiles.Count && string.Compare(Profiles[at].Name, p.Name, StringComparison.CurrentCultureIgnoreCase) < 0) at++;
        Profiles.Insert(at, p);
        SelectProfileQuietly(p);
    }

    private static string? AskProfileName(string heading, string initial, string ok, string? except = null) =>
        ChoiceDialog.AskText(DialogOwner, heading, "", initial, ok,
            name => ProfileStore.Validate(name, mustBeNew: true, except: except));

    [RelayCommand]
    private void SaveProfile()
    {
        if (CurrentProfile is null) { SaveProfileAs(); return; }
        Store(Snapshot(CurrentProfile.Name, CurrentProfile), CurrentProfile);
        Status = $"Profile '{CurrentProfile.Name}' saved.";
    }

    [RelayCommand]
    private void SaveProfileAs()
    {
        var suggestion = ProfileStore.UniqueName(CurrentProfile?.Name ?? $"{Tab} – {Categories.FirstOrDefault(c => c.IsChecked)?.Item.Name ?? "profile"}");
        var name = AskProfileName("Save as new profile", suggestion, "Save");
        if (name is null) return;
        Store(Snapshot(name, CurrentProfile));
        Status = $"Profile '{name}' saved.";
    }

    [RelayCommand]
    private void RenameProfile()
    {
        var p = CurrentProfile;
        if (p is null) return;
        var name = AskProfileName("Rename profile", p.Name, "Rename", except: p.Name);
        if (name is null || name == p.Name) return;
        var old = p.Name;
        ProfileStore.Rename(p, name);
        Profiles.Remove(p);
        Store(p); // re-sorts the list and re-selects it
        Status = $"Profile '{old}' renamed to '{name}'.";
    }

    [RelayCommand]
    private void DeleteProfile()
    {
        var p = CurrentProfile;
        if (p is null) return;
        if (ChoiceDialog.Ask(DialogOwner, $"Delete profile '{p.Name}'?",
                "The profile file is deleted. The current selection in the window stays as it is.", "Delete", "Cancel") != 0) return;
        ProfileStore.Delete(p.Name);
        Profiles.Remove(p);
        SelectProfileQuietly(null);
        Status = $"Profile '{p.Name}' deleted.";
    }

    [RelayCommand]
    private async Task ImportProfileAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Tessera profile (*.json)|*.json", Title = "Import profile" };
        if (dlg.ShowDialog() != true) return;

        Profile p;
        try { p = ProfileStore.Import(dlg.FileName); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(ex.Message, "Tessera");
            return;
        }

        if (string.IsNullOrEmpty(p.Name) || p.Name == "Imported profile")
            p.Name = Path.GetFileNameWithoutExtension(dlg.FileName);
        if (ProfileStore.Validate(p.Name, mustBeNew: false) is not null) p.Name = "Imported profile";
        if (ProfileStore.Exists(p.Name))
        {
            var choice = ChoiceDialog.Ask(DialogOwner, $"A profile named '{p.Name}' already exists",
                "Replace it with the imported one, or keep both (the imported one gets a number)?", "Keep both", "Replace", "Cancel");
            if (choice is < 0 or 2) return;
            if (choice == 0) p.Name = ProfileStore.UniqueName(p.Name);
        }
        Store(p);
        Status = $"Profile '{p.Name}' imported.";
        await ApplyProfileAsync(p);
    }

    [RelayCommand]
    private void ExportProfile()
    {
        if (CurrentProfile is null) return;
        var dlg = new SaveFileDialog
        {
            Filter = "Tessera profile (*.json)|*.json",
            FileName = CurrentProfile.Name + ".json",
            Title = "Export profile",
        };
        if (dlg.ShowDialog() != true) return;
        ProfileStore.Export(CurrentProfile, dlg.FileName);
        Status = $"Profile '{CurrentProfile.Name}' exported.";
    }

    [RelayCommand]
    private void OpenProfilesFolder()
    {
        Directory.CreateDirectory(ProfileStore.Folder);
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(ProfileStore.Folder) { UseShellExecute = true });
    }

    /// <summary>
    /// Switches to the profile's tab and scope, ticks its categories and puts its parameters into Selected.
    /// Parameters are placed first as stand-ins; the scan that follows the ticks swaps in the real rows and
    /// leaves the ones this model doesn't have greyed with ⚠ (01 §4).
    /// </summary>
    private async Task ApplyProfileAsync(Profile p)
    {
        _quietProfileChange = true; // tab / scope changes below must not each reload the categories
        try
        {
            if (SelectedTabIndex != (int)p.Tab) SelectedTabIndex = (int)p.Tab;
            Scope = p.Scope;
            IncludeLinks = p.IncludeLinks;
        }
        finally { _quietProfileChange = false; }

        SortByType = p.SortByType;
        ExportByType = p.ByType;
        SingleSheet = p.SingleSheet;
        ExportInstructions = p.IncludeInstructions;
        ExportProtect = p.ProtectReadOnly;
        ExportOpenFile = p.OpenFileAfterExport;

        var rows = new List<ParamRow>();
        foreach (var pp in p.AllParameters())
        {
            var key = ParamKey.TryParse(pp.Key);
            if (key is null) continue;
            var info = _infoByKey.TryGetValue(pp.Key, out var known) ? known
                : new ParamInfo { Key = key, Name = string.IsNullOrEmpty(pp.Name) ? key.Id : pp.Name };
            rows.Add(new ParamRow { Info = info });
        }
        _selectedSet = new HashSet<ParamRow>(rows);
        Selected.Clear();
        foreach (var r in rows) Selected.Add(r);
        State(Tab).Selected = rows;

        _pendingProfile = p;
        _categoriesTab = null; // don't park the current ticks over the profile's
        await LoadCategoriesAsync();
    }

    /// <summary>
    /// How a source row is stored in a profile, stable across models: the built-in category name on Model / Annotation / Spatial,
    /// "category|Family: Type" on Elements, the schedule name on Schedules.
    /// </summary>
    public static string SourceKey(SourceTab tab, CategoryItem i) => tab switch
    {
        SourceTab.Elements => $"{i.BuiltInName}|{i.Name}",
        SourceTab.Schedules or SourceTab.Panels => i.Name,
        _ => i.BuiltInName,
    };

    private void ReportProfileGaps(Profile p)
    {
        var listed = new HashSet<string>(Categories.Select(c => SourceKey(Tab, c.Item)));
        var missing = p.Sources.Count(s => !listed.Contains(s));
        Status = missing == 0 ? $"Profile '{p.Name}' applied."
            : $"Profile '{p.Name}' applied – {missing} of its categories have no elements in this scope.";
    }

    private ExportRequest BuildRequest() => new()
    {
        Tab = Tab,
        Scope = Scope,
        // CategoryIds always holds the checked source rows (non-empty = something to export);
        // on Elements / Schedules the same ids are the types / schedules.
        CategoryIds = Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList(),
        TypeIds = Tab == SourceTab.Elements ? Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList() : new List<long>(),
        ScheduleIds = Tab == SourceTab.Schedules ? Categories.Where(c => c.IsChecked).Select(c => c.Item.Id).ToList() : new List<long>(),
        // greyed parameters (not on any element) are kept in the list and the profile, but not exported
        Parameters = Selected.Where(s => !s.IsMissing).Select(s => s.Info.Key).ToList(),
        SortByType = SortByType,
        ByType = ExportByType && CanExportByType,
        SingleSheet = SingleSheet,
        IncludeLinks = IncludeLinks && CanIncludeLinks,
        SectionBoxOffsetMm = BoxOffset,
    };

    private void UpdateStatus()
    {
        var cats = Categories.Where(c => c.IsChecked).ToList();
        CheckedCategoryCount = cats.Count;
        // Schedules are listed without counts: show the scanned element total instead.
        CheckedElementCount = Tab == SourceTab.Schedules && Available.Count > 0 ? Available[0].Info.Total
            : Tab == SourceTab.Panels ? cats.Count + cats.Sum(c => c.Count) // the panels themselves + their circuits
            : cats.Sum(c => c.Count);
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
            MessageBox.Show(ex.Message, "Tessera", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        finally
        {
            if (--_busyCount == 0) { IsBusy = false; BusyText = "Ready"; }
            UpdateStatus();
        }
    }
}
