using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

/// <summary>One view template in the View Templates tab.</summary>
public sealed class TemplateRow : StagedRow
{
    public TemplateInfo Info { get; }
    public string? CopyName { get; }

    public TemplateRow(RowState state, TemplateInfo info, string? copyName = null) : base(state)
    {
        Info = info;
        CopyName = copyName;
        Init(nameof(Name), copyName ?? info.Name);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public string? Name { get => Get<string>(); set => Set(value); }
    public string ViewType => Info.ViewTypeLabel;
    public string Discipline => Info.Discipline;
    public int UsedBy => Info.UsedBy;
    public bool IsCopy => CopyName is not null;
    public string StateGlyph => State switch
    {
        RowState.ToDuplicate => "+", RowState.Modified => "✎", RowState.ToDelete => "✕", RowState.Error => "!", _ => "",
    };
    public string? Field(string f) => f switch { "Name" => Name, "View type" => ViewType, "Discipline" => Discipline, _ => null };
}

/// <summary>A tickable item (setting or destination template).</summary>
public sealed partial class Tick<T> : ObservableObject
{
    public required T Item { get; init; }
    public required string Label { get; init; }
    public string Group { get; init; } = "";
    [ObservableProperty] private bool _isChecked;
}

/// <summary>View Templates + Template Transfer tabs (docs/suite/20 cl. 2–3).</summary>
public sealed partial class TemplatesViewModel : ObservableObject
{
    public const string UsedAny = "All templates", UsedYes = "Used by views", UsedNo = "Not used";
    private List<TemplateRow> _selected = new();
    private readonly Func<Window?> _owner;

    public ObservableCollection<TemplateRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public string[] UsedChoices { get; } = { UsedAny, UsedYes, UsedNo };
    [ObservableProperty] private string _used = UsedAny;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _status = "";

    // Transfer
    public ObservableCollection<TemplateInfo> Sources { get; } = new();
    public ObservableCollection<Tick<TemplateSetting>> Settings { get; } = new();
    public ICollectionView SettingsView { get; }
    public ObservableCollection<Tick<TemplateInfo>> Destinations { get; } = new();
    public ICollectionView DestinationsView { get; }
    [ObservableProperty] private TemplateInfo? _source;
    [ObservableProperty] private string _settingSearch = "";
    [ObservableProperty] private bool _settingsCheckedOnly;
    [ObservableProperty] private bool _sameTypeOnly = true;
    [ObservableProperty] private string _transferStatus = "Pick the source template.";

    public TemplatesViewModel(Func<Window?> owner)
    {
        _owner = owner;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is TemplateRow r &&
            (Used == UsedAny || (Used == UsedYes ? r.UsedBy > 0 : r.UsedBy == 0)) &&
            (Search.Length == 0 || (r.Name ?? "").ContainsIgnoreCase(Search) || r.ViewType.ContainsIgnoreCase(Search));
        SettingsView = new ListCollectionView(Settings);
        SettingsView.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        SettingsView.Filter = o => o is Tick<TemplateSetting> s && (!SettingsCheckedOnly || s.IsChecked) && (SettingSearch.Length == 0 || s.Label.ContainsIgnoreCase(SettingSearch));
        DestinationsView = new ListCollectionView(Destinations);
        DestinationsView.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        DestinationsView.Filter = o => o is Tick<TemplateInfo> d && d.Item.Id != Source?.Id && (!SameTypeOnly || Source is null || d.Item.ViewType == Source.ViewType);
    }

    partial void OnUsedChanged(string value) => RowsView.Refresh();
    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnSettingSearchChanged(string value) => SettingsView.Refresh();
    partial void OnSettingsCheckedOnlyChanged(bool value) => SettingsView.Refresh();
    partial void OnSameTypeOnlyChanged(bool value) => DestinationsView.Refresh();
    public int PendingCount => Rows.Count(r => r.State is RowState.ToDuplicate or RowState.Modified or RowState.ToDelete);
    public void SetSelection(IEnumerable<TemplateRow> rows) => _selected = rows.ToList();

    /// <summary>Opens Revit's View Templates dialog (the API can't preselect a template, so its name goes to the clipboard).</summary>
    [RelayCommand]
    private async Task EditInRevitAsync()
    {
        var r = _selected.FirstOrDefault(x => !x.IsCopy);
        if (r is null) { Status = "Select a template first."; return; }
        if (PendingCount > 0) { MessageBox.Show(_owner(), "Apply or revert the staged changes first – Revit's dialog edits the model directly.", "DocumentLink"); return; }
        try { Clipboard.SetText(r.Name ?? ""); } catch (Exception ex) { Log.Error("Clipboard copy failed", ex); }
        try
        {
            await RevitTask.RunAsync(app => app.PostCommand(Autodesk.Revit.UI.RevitCommandId.LookupPostableCommandId(Autodesk.Revit.UI.PostableCommand.ManageViewTemplates)));
            Status = $"Revit's View Templates dialog opens – '{r.Name}' is on the clipboard. Press Reload here afterwards.";
        }
        catch (Exception ex) { Fail("Opening the dialog failed", ex); }
    }

    public async Task LoadAsync()
    {
        try
        {
            var list = await RevitTask.RunAsync(app => TemplateService.ReadTemplates(app.ActiveUIDocument.Document));
            Rows.Clear();
            foreach (var t in list) Track(new TemplateRow(RowState.Existing, t));
            var keepSource = Source?.Id;
            var ticked = Destinations.Where(d => d.IsChecked).Select(d => d.Item.Id).ToHashSet();
            Sources.Clear();
            Destinations.Clear();
            foreach (var t in list)
            {
                Sources.Add(t);
                Destinations.Add(new Tick<TemplateInfo> { Item = t, Label = t.Name, Group = t.ViewTypeLabel, IsChecked = ticked.Contains(t.Id) });
            }
            Source = Sources.FirstOrDefault(s => s.Id == keepSource);
            Status = $"{list.Count} view templates · {list.Count(t => t.UsedBy == 0)} not used";
        }
        catch (Exception ex) { Fail("Reading templates failed", ex); }
    }

    private void Track(TemplateRow r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TemplateRow.Name)) Revalidate();
            if (e.PropertyName == nameof(TemplateRow.State)) OnPropertyChanged(nameof(PendingCount));
        };
        Rows.Add(r);
    }

    private void Revalidate()
    {
        var dupes = NameRules.Duplicates(Rows.Where(r => r.State != RowState.ToDelete).Select(r => r.Name ?? ""));
        foreach (var r in Rows)
        {
            if (r.State == RowState.ToDelete || (r.State == RowState.Existing && !r.IsModified)) { r.Error = ""; continue; }
            var e = NameRules.Check(r.Name);
            if (e.Length == 0 && dupes.Contains(r.Name ?? "")) e = "name used twice";
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    [RelayCommand]
    private void Duplicate()
    {
        foreach (var r in _selected.Where(r => !r.IsCopy).ToList())
        {
            var n = 1;
            string name;
            do name = $"{r.Name} {++n}"; while (Rows.Any(x => x.Name == name));
            Track(new TemplateRow(RowState.ToDuplicate, r.Info, name));
        }
        Revalidate();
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
        var rows = _selected.Count > 0 ? _selected : RowsView.Cast<TemplateRow>().ToList();
        var rule = RenameDialog.Ask(_owner(), $"Rename {rows.Count} templates", rows.Select(r => r.Name ?? "").ToList());
        if (rule is null) return;
        foreach (var r in rows) r.Name = rule.Apply(r.Name ?? "");
    }

    [RelayCommand]
    private void BuildNames()
    {
        var rows = _selected.Count > 0 ? _selected : RowsView.Cast<TemplateRow>().ToList();
        var recipe = NameBuilderDialog.Ask(_owner(), $"Build names for {rows.Count} templates", new[] { "Name", "View type", "Discipline" }, rows.Count, i => f => rows[i].Field(f));
        if (recipe is null) return;
        var names = rows.Select((r, i) => recipe.Build(r.Field, i)).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i].Name = names[i];
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in Rows.Where(r => r.IsCopy).ToList()) Rows.Remove(r);
        foreach (var r in Rows) r.RevertEdits();
        Revalidate();
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var pending = Rows.Where(r => r.State is RowState.ToDuplicate or RowState.Modified or RowState.ToDelete).ToList();
        if (pending.Count == 0) { MessageBox.Show(_owner(), "Nothing to apply.", "DocumentLink"); return; }
        var usedDeletes = pending.Where(r => r.State == RowState.ToDelete && r.UsedBy > 0).ToList();
        if (usedDeletes.Count > 0 && MessageBox.Show(_owner(),
                $"{usedDeletes.Count} templates to delete are used by {usedDeletes.Sum(r => r.UsedBy)} views. Those views keep their current settings, without a template. Continue?",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var items = pending.Select(r => (r.Info.Id, r.IsCopy || r.State == RowState.Modified ? r.Name : null, r.State == RowState.ToDelete, r.IsCopy)).ToList();
        try
        {
            var report = await RevitTask.RunAsync(app => TemplateService.Apply(app.ActiveUIDocument.Document, items));
            ReportWindow.Open(_owner(), "View templates – Apply", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        await LoadAsync();
    }

    // ---------- Transfer ----------

    partial void OnSourceChanged(TemplateInfo? value)
    {
        DestinationsView.Refresh();
        _ = LoadSettingsAsync();
    }

    private async Task LoadSettingsAsync()
    {
        var ticked = Settings.Where(s => s.IsChecked).Select(s => s.Item.Key).ToHashSet();
        Settings.Clear();
        if (Source is null) return;
        var id = Source.Id;
        try
        {
            var (list, vg, filters) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (TemplateService.ReadSettings(doc, id), TemplateService.VgCategories(doc, id), TemplateService.TemplateFilters(doc, id));
            });
            if (Source?.Id != id) return;
            SetPickerLists(vg, filters);
            foreach (var s in list) Settings.Add(new Tick<TemplateSetting> { Item = s, Label = s.Label, Group = s.Kind, IsChecked = ticked.Contains(s.Key) });
            TransferStatus = $"{list.Count} settings in {Source.Name}.";
        }
        catch (Exception ex) { Fail("Reading the template failed", ex); }
    }

    // ---------- V/G and filter pickers ----------

    private List<(long Id, string Label)> _vgAll = new();
    private List<(long Id, string Label)> _filterAll = new();
    private HashSet<long>? _vgChosen;     // null = all
    private HashSet<long>? _filterChosen; // null = all
    public string[] FilterModes => TemplateService.FilterMode.All;
    [ObservableProperty] private string _filterMode = TemplateService.FilterMode.AddOverwrite;
    public string VgSummary => _vgAll.Count == 0 ? "–" : $"{_vgChosen?.Count ?? _vgAll.Count}/{_vgAll.Count}";
    public string FilterSummary => _filterAll.Count == 0 ? "–" : $"{_filterChosen?.Count ?? _filterAll.Count}/{_filterAll.Count}";

    private void SetPickerLists(List<(long, string)> vg, List<(long, string)> filters)
    {
        _vgAll = vg; _filterAll = filters; _vgChosen = null; _filterChosen = null;
        OnPropertyChanged(nameof(VgSummary));
        OnPropertyChanged(nameof(FilterSummary));
    }

    private HashSet<long>? Pick(string heading, List<(long Id, string Label)> all, HashSet<long>? chosen)
    {
        var selected = all.Where(a => chosen is null || chosen.Contains(a.Id)).Select(a => a.Label).ToList();
        var result = CheckListDialog.Ask(_owner(), heading, all.Select(a => a.Label), selected);
        if (result is null) return chosen;
        var set = new HashSet<string>(result);
        var ids = all.Where(a => set.Contains(a.Label)).Select(a => a.Id).ToHashSet();
        return ids.Count == all.Count ? null : ids;
    }

    [RelayCommand]
    private void ChooseVg()
    {
        if (_vgAll.Count == 0) return;
        _vgChosen = Pick("V/G categories to copy (sub-categories follow their category)", _vgAll, _vgChosen);
        OnPropertyChanged(nameof(VgSummary));
    }

    [RelayCommand]
    private void ChooseFilters()
    {
        if (_filterAll.Count == 0) return;
        _filterChosen = Pick("Filters to copy", _filterAll, _filterChosen);
        OnPropertyChanged(nameof(FilterSummary));
    }

    public TemplateService.TransferOptions Options() => new() { Categories = _vgChosen, Filters = _filterChosen, FilterMode = FilterMode };

    [RelayCommand]
    private void CheckShownSettings(string? on)
    {
        foreach (var s in SettingsView.Cast<Tick<TemplateSetting>>()) s.IsChecked = on != "false" && s.Item.Copyable;
    }

    [RelayCommand]
    private async Task TransferAsync()
    {
        if (Source is null) return;
        var keys = Settings.Where(s => s.IsChecked && s.Item.Copyable).Select(s => s.Item.Key).ToList();
        var dest = Destinations.Where(d => d.IsChecked && d.Item.Id != Source.Id).Select(d => d.Item).ToList();
        if (keys.Count == 0 || dest.Count == 0) { MessageBox.Show(_owner(), "Tick at least one setting and one destination template.", "DocumentLink"); return; }
        if (MessageBox.Show(_owner(), $"Copy {keys.Count} settings from '{Source.Name}' to {dest.Count} templates?\n\nOne Undo step. Settings a destination doesn't have are reported, not forced.",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var src = Source.Id;
        var ids = dest.Select(d => d.Id).ToList();
        var options = Options();
        try
        {
            var report = await RevitTask.RunAsync(app => TemplateService.Transfer(app.ActiveUIDocument.Document, src, ids, keys, options));
            TransferStatus = $"{dest.Count} templates updated.";
            ReportWindow.Open(_owner(), "Template transfer", report);
        }
        catch (Exception ex) { Fail("Transfer failed", ex); }
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = TransferStatus = $"{what}: {ex.Message}";
        MessageBox.Show(_owner(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
