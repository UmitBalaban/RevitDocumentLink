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
        try
        {
            var (lookups, views, sets) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (ViewService.Lookups(doc), ViewService.ReadViews(doc), SetStore.Read(doc));
            });
            Lookups = lookups;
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
            Status = $"{views.Count} views · {views.Count(v => v.Sheet.Length > 0)} on sheets · {lookups.Templates.Count - 1} templates";
        }
        catch (Exception ex) { Fail("Reading views failed", ex); }
        finally { IsBusy = false; }
    }

    /// <summary>Views tab part of the window profile: name recipe and the filters.</summary>
    public void CaptureProfile(ModuleProfile p)
    {
        if (_lastRecipe is not null) p.Recipes["Views.Name"] = _lastRecipe;
        p.Lists["Views.Types"] = Types.Where(t => t.IsChecked).Select(t => t.Label).ToList();
        p.Values["Views.OnSheet"] = OnSheet;
        p.Values["Views.Set"] = SetFilter;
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
