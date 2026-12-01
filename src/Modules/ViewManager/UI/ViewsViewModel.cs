using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

/// <summary>One view in the table. Dropdown values are ids as text ("-1" = none), enums by name.</summary>
public sealed class ViewRow : StagedRow
{
    public ViewInfo Info { get; }
    /// <summary>Duplicate option for staged copies ("None" / "WithDetailing" / "AsDependent").</summary>
    public string DuplicateOption { get; }
    public IReadOnlyList<LabeledId> TemplateChoices { get; }

    public ViewRow(RowState state, ViewInfo info, IReadOnlyList<LabeledId> templateChoices, string duplicateOption = "") : base(state)
    {
        Info = info;
        DuplicateOption = duplicateOption;
        TemplateChoices = templateChoices;
        Init(ViewProps.Name, info.Name);
        Init(ViewProps.Template, info.TemplateId.ToString());
        Init(ViewProps.ScopeBox, info.ScopeBoxId.ToString());
        Init(ViewProps.DetailLevel, info.DetailLevel);
        Init(ViewProps.Scale, info.Scale > 0 ? info.Scale.ToString() : "");
        Init(ViewProps.Phase, info.PhaseId.ToString());
        Init(ViewProps.PhaseFilter, info.PhaseFilterId.ToString());
        Init(ViewProps.Discipline, info.Discipline);
        Init(ViewProps.TitleOnSheet, info.TitleOnSheet);
        foreach (var kv in info.Params) Init(ViewProps.ParamPrefix + kv.Key, kv.Value);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public string? Name { get => Get<string>(); set => Set(value); }
    public string? Template { get => Get<string>(); set { Set(value); RaiseLocks(); } }
    public string? ScopeBox { get => Get<string>(); set => Set(value); }
    public string? DetailLevel { get => Get<string>(); set => Set(value); }
    public string? Scale { get => Get<string>(); set => Set(value); }
    public string? Phase { get => Get<string>(); set => Set(value); }
    public string? PhaseFilter { get => Get<string>(); set => Set(value); }
    public string? Discipline { get => Get<string>(); set => Set(value); }
    public string? TitleOnSheet { get => Get<string>(); set => Set(value); }

    /// <summary>Extra parameter column value (bound as [name]).</summary>
    public string? this[string param]
    {
        get => Get<string>(ViewProps.ParamPrefix + param);
        set
        {
            if (!HasParam(param) || Info.ReadOnlyParams.Contains(param)) return;
            Set(value, ViewProps.ParamPrefix + param);
            Raise("Item[]");
        }
    }

    public bool HasParam(string param) => Info.Params.ContainsKey(param);

    public string ViewType => Info.ViewTypeLabel;
    public string Level => Info.Level;
    public string Sheet => Info.Sheet;
    public bool IsCopy => DuplicateOption.Length > 0;

    /// <summary>Locked when the view doesn't have the property or its (original) template controls it.</summary>
    private bool Can(string key) => Info.Has.Contains(key) && !(Template == Info.TemplateId.ToString() && Info.Controlled.Contains(key));
    public bool CanScopeBox => Can(ViewProps.ScopeBox);
    public bool CanDetailLevel => Can(ViewProps.DetailLevel);
    public bool CanScale => Can(ViewProps.Scale);
    public bool CanPhase => Can(ViewProps.Phase);
    public bool CanPhaseFilter => Can(ViewProps.PhaseFilter);
    public bool CanDiscipline => Can(ViewProps.Discipline);
    public bool CanTitle => Can(ViewProps.TitleOnSheet);
    private void RaiseLocks()
    {
        foreach (var n in new[] { nameof(CanScopeBox), nameof(CanDetailLevel), nameof(CanScale), nameof(CanPhase), nameof(CanPhaseFilter), nameof(CanDiscipline), nameof(CanTitle) })
            Raise(n);
    }

    public string StateGlyph => State switch
    {
        RowState.ToCreate or RowState.ToDuplicate => "+",
        RowState.Modified => "✎",
        RowState.ToDelete => "✕",
        RowState.Error => "!",
        _ => "",
    };

    /// <summary>Value of a builder field.</summary>
    public string? Field(string f) => f switch
    {
        "Name" => Name, "View type" => ViewType, "Level" => Level, "Scale" => Scale, "Detail level" => DetailLevel,
        "Discipline" => Discipline, "Sheet" => Sheet, "Title on sheet" => TitleOnSheet, _ => null,
    };
    public static readonly string[] Fields = { "Name", "View type", "Level", "Scale", "Detail level", "Discipline", "Sheet", "Title on sheet" };

    public ViewChange ToChange()
    {
        var c = new ViewChange { Id = Info.Id, Delete = State == RowState.ToDelete, Duplicate = DuplicateOption };
        void Put(string key, string? now, string original) { if (IsCopy ? key == ViewProps.Name || now != original : now != original) c.Values[key] = now ?? ""; }
        Put(ViewProps.Name, Name, Info.Name);
        Put(ViewProps.Template, Template, Info.TemplateId.ToString());
        Put(ViewProps.ScopeBox, ScopeBox, Info.ScopeBoxId.ToString());
        Put(ViewProps.DetailLevel, DetailLevel, Info.DetailLevel);
        Put(ViewProps.Scale, Scale, Info.Scale > 0 ? Info.Scale.ToString() : "");
        Put(ViewProps.Phase, Phase, Info.PhaseId.ToString());
        Put(ViewProps.PhaseFilter, PhaseFilter, Info.PhaseFilterId.ToString());
        Put(ViewProps.Discipline, Discipline, Info.Discipline);
        Put(ViewProps.TitleOnSheet, TitleOnSheet, Info.TitleOnSheet);
        foreach (var kv in Info.Params)
            if (!Info.ReadOnlyParams.Contains(kv.Key)) Put(ViewProps.ParamPrefix + kv.Key, this[kv.Key], kv.Value);
        return c;
    }
}

/// <summary>A view type in the side panel with its count.</summary>
public sealed partial class TypeNode : ObservableObject
{
    public required string Label { get; init; }
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>Views tab (docs/suite/20 cl. 1).</summary>
public sealed partial class ViewsViewModel : ObservableObject
{
    public const string AnySet = "All views", OnSheetAny = "Any", OnSheetYes = "On a sheet", OnSheetNo = "Not on a sheet";
    private List<ViewRow> _selected = new();
    private List<NamedSet> _sets = new();
    private NameRecipe? _lastRecipe;

    public ObservableCollection<ViewRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<TypeNode> Types { get; } = new();
    public ObservableCollection<string> SetNames { get; } = new() { AnySet };
    public string[] OnSheetChoices { get; } = { OnSheetAny, OnSheetYes, OnSheetNo };
    public string[] DuplicateChoices { get; } = { "Duplicate", "Duplicate with detailing", "Duplicate as dependent" };

    [ObservableProperty] private ViewLookups _lookups = new();
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _onSheet = OnSheetAny;
    [ObservableProperty] private string _setFilter = AnySet;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _batchTemplate = "-1";
    [ObservableProperty] private bool _isBusy;

    public Func<Window?>? Owner { get; set; }

    /// <summary>View Templates + Template Transfer tabs.</summary>
    public TemplatesViewModel Templates { get; }

    /// <summary>View Range tab.</summary>
    public RangeViewModel Ranges { get; }

    public ViewsViewModel()
    {
        Templates = new TemplatesViewModel(() => Owner?.Invoke());
        Ranges = new RangeViewModel(() => Owner?.Invoke());
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = Filter;
    }

    private bool Filter(object o)
    {
        if (o is not ViewRow r) return false;
        var anyType = Types.Any(t => t.IsChecked);
        if (anyType && !Types.Any(t => t.IsChecked && t.Label == r.ViewType)) return false;
        if (OnSheet == OnSheetYes && r.Sheet.Length == 0) return false;
        if (OnSheet == OnSheetNo && r.Sheet.Length > 0) return false;
        if (SetFilter != AnySet && !(ViewSet(SetFilter)?.UniqueIds.Contains(r.Info.UniqueId) ?? false)) return false;
        return Search.Length == 0 || (r.Name ?? "").ContainsIgnoreCase(Search) || r.Level.ContainsIgnoreCase(Search) || r.Sheet.ContainsIgnoreCase(Search);
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnOnSheetChanged(string value) => RowsView.Refresh();
    partial void OnSetFilterChanged(string value) { if (string.IsNullOrEmpty(value)) SetFilter = AnySet; else RowsView.Refresh(); }

    public int PendingCount => Rows.Count(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete);
    public void SetSelection(IEnumerable<ViewRow> rows) => _selected = rows.ToList();
    private List<ViewRow> SelectedOrShown => _selected.Count > 0 ? _selected : RowsView.Cast<ViewRow>().ToList();

    // ---------- Load ----------

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        Status = "Reading views…";
        var columns = _columns.ToList();
        try
        {
            var (lookups, views, sets) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (ViewService.Lookups(doc), ViewService.ReadViews(doc, columns), SetStore.Read(doc));
            });
            Lookups = lookups;
            _columns = columns.Where(lookups.Parameters.Contains).ToList();
            _sets = sets;
            var keepTypes = Types.Where(t => t.IsChecked).Select(t => t.Label).ToHashSet();
            Rows.Clear();
            foreach (var v in views) Track(new ViewRow(RowState.Existing, v, TemplatesFor(v.ViewType)));
            Types.Clear();
            foreach (var g in views.GroupBy(v => v.ViewTypeLabel).OrderBy(g => g.Key))
            {
                var n = new TypeNode { Label = g.Key, Count = g.Count(), IsChecked = keepTypes.Contains(g.Key) };
                n.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TypeNode.IsChecked)) RowsView.Refresh(); };
                Types.Add(n);
            }
            RefreshSetNames();
            ColumnsChanged?.Invoke();
            Status = $"{views.Count} views · {views.Count(v => v.Sheet.Length > 0)} on sheets · {lookups.Templates.Count - 1} templates";
        }
        catch (Exception ex) { Fail("Reading views failed", ex); }
        finally { IsBusy = false; }
    }

    // ---------- Parameter columns ----------

    private static readonly List<string> RememberedColumns = new();
    private List<string> _columns = RememberedColumns.ToList();
    /// <summary>Extra parameter columns shown in the table (the window builds them).</summary>
    public IReadOnlyList<string> Columns => _columns;
    public event Action? ColumnsChanged;

    [RelayCommand]
    private async Task ChooseColumnsAsync()
    {
        var chosen = CheckListDialog.Ask(Owner?.Invoke(), "Parameter columns", Lookups.Parameters, _columns);
        if (chosen is not null) await SetColumnsAsync(chosen);
    }

    public Task RemoveColumnAsync(string name) => SetColumnsAsync(_columns.Where(c => c != name).ToList());

    /// <summary>Shows these parameter columns (reloads the views; asks first when staged changes would be lost).</summary>
    public async Task SetColumnsAsync(IReadOnlyList<string> columns)
    {
        if (columns.SequenceEqual(_columns)) return;
        if (PendingCount > 0 && MessageBox.Show(Owner?.Invoke(), $"Changing columns reloads the views; {PendingCount} staged changes are lost. Continue?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _columns = columns.ToList();
        RememberedColumns.Clear();
        RememberedColumns.AddRange(_columns);
        await LoadAsync();
    }

    // ---------- Excel (comparison 2026-12-01: ViewManager Views import/export) ----------

    public const string ExcelSheet = "Views";
    private const string HId = "Element Id", HName = "Name", HType = "View Type", HLevel = "Level", HSheet = "Sheet", HTemplate = "View Template",
        HScope = "Scope Box", HDetail = "Detail Level", HScale = "Scale", HPhase = "Phase", HPhaseFilter = "Phase Filter", HDiscipline = "Discipline", HTitle = "Title on Sheet";

    private static string LabelOf(IReadOnlyList<LabeledId> list, string? id) => list.FirstOrDefault(x => x.Id == id)?.Label ?? "";

    /// <summary>Columns and rows of the Views workbook (shown rows; staged values).</summary>
    public (List<Core.Excel.GridColumn> Columns, List<string[]> Rows) ExcelTable()
    {
        var l = Lookups;
        var cols = new List<Core.Excel.GridColumn>
        {
            new(HId, ReadOnly: true, Width: 11), new(HName, Width: 36), new(HType, ReadOnly: true, Width: 15), new(HLevel, ReadOnly: true, Width: 14),
            new(HSheet, ReadOnly: true, Width: 12), new(HTemplate, l.Templates.Select(t => t.Label).Distinct().ToList(), Width: 28),
            new(HScope, l.ScopeBoxes.Select(t => t.Label).ToList()), new(HDetail, l.DetailLevels.Select(t => t.Label).ToList(), Width: 12),
            new(HScale, Width: 9), new(HPhase, l.Phases.Select(t => t.Label).ToList()), new(HPhaseFilter, l.PhaseFilters.Select(t => t.Label).ToList()),
            new(HDiscipline, l.Disciplines.Select(t => t.Label).ToList(), Width: 14), new(HTitle, Width: 24),
        };
        var shown = RowsView.Cast<ViewRow>().Where(r => !r.IsCopy && r.State != RowState.ToDelete).ToList();
        foreach (var c in _columns)
            cols.Add(new(c, ReadOnly: shown.Where(r => r.HasParam(c)).All(r => r.Info.ReadOnlyParams.Contains(c)), Width: 18));
        var rows = RowsView.Cast<ViewRow>().Where(r => !r.IsCopy && r.State != RowState.ToDelete).Select(r => new[]
        {
            r.Info.Id.ToString(), r.Name ?? "", r.ViewType, r.Level, r.Sheet, LabelOf(r.TemplateChoices, r.Template),
            r.CanScopeBox ? LabelOf(l.ScopeBoxes, r.ScopeBox) : "", r.CanDetailLevel ? LabelOf(l.DetailLevels, r.DetailLevel) : "", r.CanScale ? r.Scale ?? "" : "",
            r.CanPhase ? LabelOf(l.Phases, r.Phase) : "", r.CanPhaseFilter ? LabelOf(l.PhaseFilters, r.PhaseFilter) : "",
            r.CanDiscipline ? LabelOf(l.Disciplines, r.Discipline) : "", r.CanTitle ? r.TitleOnSheet ?? "" : "",
        }.Concat(_columns.Select(c => r[c] ?? "")).ToArray()).ToList();
        return (cols, rows);
    }

    /// <summary>
    /// Stages the workbook rows onto the views (by Element Id). Labels are matched to the model's names; a value for a
    /// property the view doesn't have or its template controls is skipped with a warning. Returns the report rows.
    /// </summary>
    public List<ReportRow> ImportExcelRows(IEnumerable<Dictionary<string, string>> rows)
    {
        var report = new List<ReportRow>();
        var l = Lookups;
        int changed = 0, read = 0;
        foreach (var x in rows)
        {
            read++;
            string Get(string h) => x.TryGetValue(h, out var v) ? v : "";
            if (!long.TryParse(Get(HId), out var id)) { report.Add(new ReportRow(Get(HName), "import", ReportResult.Error, "no Element Id – views can't be created from Excel; row skipped")); continue; }
            var r = Rows.FirstOrDefault(v => !v.IsCopy && v.Info.Id == id);
            if (r is null) { report.Add(new ReportRow(Get(HName), "import", ReportResult.Error, $"no view with Element Id {id} – row skipped")); continue; }
            var before = r.IsModified;
            var name = Get(HName);
            if (name.Length > 0) r.Name = name;

            void Pick(string header, IReadOnlyList<LabeledId> list, bool can, string? current, Action<string> set)
            {
                if (!x.TryGetValue(header, out var label)) return;
                if (label == LabelOf(list, current) || label.Length == 0 && !can) return;
                if (!can) { report.Add(new ReportRow(r.Name ?? "", header, ReportResult.Warning, "not available for this view or controlled by its template – skipped")); return; }
                var hit = list.FirstOrDefault(i => i.Label.Equals(label, StringComparison.OrdinalIgnoreCase));
                if (hit is null) report.Add(new ReportRow(r.Name ?? "", header, ReportResult.Warning, $"'{label}' is not in the model (or not for this view type) – skipped"));
                else set(hit.Id);
            }
            Pick(HTemplate, r.TemplateChoices, true, r.Template, v => r.Template = v);
            Pick(HScope, l.ScopeBoxes, r.CanScopeBox, r.ScopeBox, v => r.ScopeBox = v);
            Pick(HDetail, l.DetailLevels, r.CanDetailLevel, r.DetailLevel, v => r.DetailLevel = v);
            Pick(HPhase, l.Phases, r.CanPhase, r.Phase, v => r.Phase = v);
            Pick(HPhaseFilter, l.PhaseFilters, r.CanPhaseFilter, r.PhaseFilter, v => r.PhaseFilter = v);
            Pick(HDiscipline, l.Disciplines, r.CanDiscipline, r.Discipline, v => r.Discipline = v);
            if (x.TryGetValue(HScale, out var scale) && scale.Replace("1:", "").Trim() is var s && s != (r.Scale ?? ""))
            {
                if (!r.CanScale) { if (s.Length > 0) report.Add(new ReportRow(r.Name ?? "", HScale, ReportResult.Warning, "not available or controlled by the template – skipped")); }
                else if (int.TryParse(s, out var n) && n > 0) r.Scale = n.ToString();
                else report.Add(new ReportRow(r.Name ?? "", HScale, ReportResult.Warning, $"'{scale}' is not a scale – skipped"));
            }
            if (x.TryGetValue(HTitle, out var title) && title != (r.TitleOnSheet ?? ""))
            {
                if (r.CanTitle) r.TitleOnSheet = title;
                else if (title.Length > 0) report.Add(new ReportRow(r.Name ?? "", HTitle, ReportResult.Warning, "not available or controlled by the template – skipped"));
            }
            foreach (var c in _columns)
            {
                if (!x.TryGetValue(c, out var pv) || pv == (r[c] ?? "")) continue;
                if (!r.HasParam(c) || r.Info.ReadOnlyParams.Contains(c)) { if (pv.Length > 0) report.Add(new ReportRow(r.Name ?? "", c, ReportResult.Warning, "not on this view or read-only – skipped")); continue; }
                r[c] = pv;
            }
            if (r.IsModified && !before) changed++;
        }
        Revalidate();
        report.Add(new ReportRow("Import", "staged", ReportResult.Ok, $"{read} rows read, {changed} views changed – check the table, then Apply"));
        return report;
    }

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Views.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var (cols, rows) = ExcelTable();
            Core.Excel.GridExcel.Write(dlg.FileName, ExcelSheet, cols, rows);
            Status = $"Exported {rows.Count} views to {System.IO.Path.GetFileName(dlg.FileName)}. Edit the white columns (dropdowns), then Import.";
        }
        catch (Exception ex) { Fail("Export failed", ex); }
    }

    [RelayCommand]
    private void ImportExcel()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var report = ImportExcelRows(Core.Excel.GridExcel.Read(dlg.FileName, ExcelSheet));
            ReportWindow.Open(Owner?.Invoke(), "Views – Excel import", report);
            Status = report.Last().Message;
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    /// <summary>Views tab part of the window profile: name recipe and the filters.</summary>
    public void CaptureProfile(ModuleProfile p)
    {
        if (_lastRecipe is not null) p.Recipes["Views.Name"] = _lastRecipe;
        p.Lists["Views.Types"] = Types.Where(t => t.IsChecked).Select(t => t.Label).ToList();
        p.Values["Views.OnSheet"] = OnSheet;
        p.Values["Views.Set"] = SetFilter;
        p.Lists["Views.Columns"] = _columns.ToList();
    }

    public void ApplyProfile(ModuleProfile p)
    {
        _lastRecipe = p.Recipe("Views.Name") ?? _lastRecipe;
        if (p.Lists.ContainsKey("Views.Types"))
        {
            var types = p.List("Views.Types").ToHashSet();
            foreach (var t in Types) t.IsChecked = types.Contains(t.Label);
        }
        if (OnSheetChoices.Contains(p.Get("Views.OnSheet"))) OnSheet = p.Get("Views.OnSheet");
        if (SetNames.Contains(p.Get("Views.Set"))) SetFilter = p.Get("Views.Set");
        if (p.Lists.ContainsKey("Views.Columns")) _ = SetColumnsAsync(p.List("Views.Columns").Where(c => Lookups.Parameters.Count == 0 || Lookups.Parameters.Contains(c)).ToList());
        Status = $"Profile '{p.Name}' loaded.";
    }

    private IReadOnlyList<LabeledId> TemplatesFor(string viewType) =>
        Lookups.Templates.Where(t => t.Id == "-1" || t.Extra == viewType).ToList();

    private void Track(ViewRow r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == ViewProps.Name) Revalidate();
            if (e.PropertyName == nameof(ViewRow.State)) OnPropertyChanged(nameof(PendingCount));
        };
        Rows.Add(r);
    }

    private void RefreshSetNames()
    {
        var keep = SetFilter;
        while (SetNames.Count > 1) SetNames.RemoveAt(1);
        foreach (var s in _sets.Where(s => s.Kind != NamedSet.SheetKind).OrderBy(s => s.Name)) SetNames.Add(s.Name);
        SetFilter = SetNames.Contains(keep) ? keep : AnySet;
        RowsView.Refresh();
    }

    /// <summary>Names: forbidden characters, empty; duplicates among views of the same view type (Revit's own rule).</summary>
    private void Revalidate()
    {
        foreach (var g in Rows.Where(r => r.State != RowState.ToDelete).GroupBy(r => r.Info.ViewType))
        {
            var dupes = NameRules.Duplicates(g.Select(r => r.Name ?? ""));
            foreach (var r in g)
            {
                if (r.State == RowState.Existing && !r.IsModified) { r.Error = ""; continue; }
                var e = NameRules.Check(r.Name);
                if (e.Length == 0 && dupes.Contains(r.Name ?? "")) e = "name used twice for this view type";
                r.Error = e;
            }
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    // ---------- Batch actions ----------

    [RelayCommand]
    private void Duplicate(string? choice)
    {
        var option = choice switch { "Duplicate with detailing" => "WithDetailing", "Duplicate as dependent" => "AsDependent", _ => "None" };
        var skipped = 0;
        foreach (var r in _selected.Where(r => !r.IsCopy).ToList())
        {
            if (option == "AsDependent" && r.Info.IsDependent || !r.Info.CanDuplicate) { skipped++; continue; }
            var n = 1;
            string name;
            do name = $"{r.Name} Copy {n++}"; while (Rows.Any(x => x.Info.ViewType == r.Info.ViewType && x.Name == name));
            var info = new ViewInfo
            {
                Id = r.Info.Id, Name = name, ViewType = r.Info.ViewType, ViewTypeLabel = r.ViewType, Level = r.Level,
                TemplateId = r.Info.TemplateId, Has = new List<string>(), Controlled = r.Info.Controlled,
            };
            Track(new ViewRow(RowState.ToDuplicate, info, r.TemplateChoices, option));
        }
        Revalidate();
        Status = skipped > 0 ? $"{skipped} views can't be duplicated that way (dependent views can't get dependents)." : Status;
    }

    [RelayCommand]
    private void Delete()
    {
        foreach (var r in _selected.ToList())
        {
            if (r.IsCopy) Rows.Remove(r);
            else r.MarkDelete(r.State != RowState.ToDelete);
        }
        Revalidate();
    }

    [RelayCommand]
    private void Rename()
    {
        var rows = SelectedOrShown;
        var rule = RenameDialog.Ask(Owner?.Invoke(), $"Rename {rows.Count} views", rows.Select(r => r.Name ?? "").ToList());
        if (rule is null) return;
        foreach (var r in rows) r.Name = rule.Apply(r.Name ?? "");
    }

    [RelayCommand]
    private void BuildNames()
    {
        var rows = SelectedOrShown;
        var recipe = NameBuilderDialog.Ask(Owner?.Invoke(), $"Build names for {rows.Count} views (in table order)", ViewRow.Fields, rows.Count,
            i => f => rows[i].Field(f), _lastRecipe);
        if (recipe is null) return;
        _lastRecipe = recipe;
        var names = rows.Select((r, i) => recipe.Build(r.Field, i)).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i].Name = names[i];
    }

    /// <summary>Sets (or removes, "-1") the chosen template on the selected views that it fits.</summary>
    [RelayCommand]
    private void SetTemplate()
    {
        var rows = SelectedOrShown;
        int set = 0, skipped = 0;
        foreach (var r in rows)
        {
            if (r.TemplateChoices.Any(t => t.Id == BatchTemplate)) { r.Template = BatchTemplate; set++; }
            else skipped++;
        }
        Status = $"Template staged on {set} views" + (skipped > 0 ? $"; {skipped} views skipped (template is for another view type)" : "");
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) r.RevertEdits();
        Revalidate();
    }

    [RelayCommand]
    private void DiscardStaging()
    {
        foreach (var r in Rows.Where(r => r.IsCopy).ToList()) Rows.Remove(r);
        foreach (var r in Rows) r.RevertEdits();
        Revalidate();
    }

    [RelayCommand]
    private async Task OpenViewAsync()
    {
        var r = _selected.FirstOrDefault(x => !x.IsCopy);
        if (r is null) return;
        var id = r.Info.Id;
        try
        {
            await RevitTask.RunAsync(app =>
            {
                if (app.ActiveUIDocument.Document.GetElement(id.ToElementId()) is Autodesk.Revit.DB.View v) app.ActiveUIDocument.RequestViewChange(v);
            });
        }
        catch (Exception ex) { Fail("Open view failed", ex); }
    }

    // ---------- Sets ----------

    [RelayCommand]
    private async Task AddToSetAsync()
    {
        var rows = _selected.Where(r => !r.IsCopy).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Select views first.", "DocumentLink"); return; }
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "Add to set", $"Set name for {rows.Count} views (existing: {string.Join(", ", _sets.Where(s => s.Kind != NamedSet.SheetKind).Select(s => s.Name))}). A new name creates the set.",
            SetFilter != AnySet ? SetFilter : "", "Add", s => s.Trim().Length == 0 ? "Enter a name." : null);
        if (name is null) return;
        var set = ViewSet(name.Trim()) ?? AddSet(name.Trim());
        foreach (var r in rows) if (!set.UniqueIds.Contains(r.Info.UniqueId)) set.UniqueIds.Add(r.Info.UniqueId);
        await SaveSetsAsync($"{rows.Count} views added to '{set.Name}'.");
    }

    [RelayCommand]
    private async Task RemoveFromSetAsync()
    {
        var set = ViewSet(SetFilter);
        if (set is null) { MessageBox.Show(Owner?.Invoke(), "Choose the set in the set filter first.", "DocumentLink"); return; }
        foreach (var r in _selected) set.UniqueIds.Remove(r.Info.UniqueId);
        await SaveSetsAsync($"{_selected.Count} views removed from '{set.Name}'.");
    }

    [RelayCommand]
    private async Task DeleteSetAsync()
    {
        var set = ViewSet(SetFilter);
        if (set is null) return;
        if (MessageBox.Show(Owner?.Invoke(), $"Delete the set '{set.Name}'? The views stay.", "DocumentLink", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _sets.Remove(set);
        await SaveSetsAsync($"Set '{set.Name}' deleted.");
    }

    private NamedSet? ViewSet(string name) => _sets.FirstOrDefault(s => s.Kind != NamedSet.SheetKind && s.Name == name);

    private NamedSet AddSet(string name)
    {
        var s = new NamedSet { Name = name };
        _sets.Add(s);
        return s;
    }

    private async Task SaveSetsAsync(string done)
    {
        var sets = _sets.ToList();
        try
        {
            await RevitTask.RunAsync(app => SetStore.Write(app.ActiveUIDocument.Document, sets));
            RefreshSetNames();
            Status = done;
        }
        catch (Exception ex) { Fail("Saving sets failed", ex); }
    }

    // ---------- Apply ----------

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var pending = Rows.Where(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete).ToList();
        if (pending.Count == 0)
        {
            MessageBox.Show(Owner?.Invoke(), Rows.Any(r => r.State == RowState.Error) ? "Nothing to apply – some rows have errors (see the ! column)." : "Nothing to apply.", "DocumentLink");
            return;
        }
        var deletes = pending.Count(r => r.State == RowState.ToDelete);
        if (deletes > 0 && MessageBox.Show(Owner?.Invoke(), $"{deletes} views are DELETED (with their annotations; dependents too). Continue?\n\nEverything is one Undo step.",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

        var changes = pending.Select(r => r.ToChange()).ToList();
        IsBusy = true;
        Status = $"Applying {changes.Count} changes…";
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            var report = await RevitTask.RunAsync(app => ViewService.Apply(app.ActiveUIDocument.Document, changes));
            Log.Info($"Views apply: {changes.Count} changes, {report.Count(r => r.Result == ReportResult.Error)} errors, {watch.ElapsedMilliseconds} ms");
            ReportWindow.Open(Owner?.Invoke(), "Views – Apply", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
