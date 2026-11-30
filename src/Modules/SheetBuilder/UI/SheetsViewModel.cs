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

namespace DocumentLink.SheetBuilder.UI;

/// <summary>One sheet in the table. Parameter columns are reached through the indexer (binding path "[name]").</summary>
public sealed class SheetRow : StagedRow
{
    private const string P = "P:";
    public SheetInfo Info { get; }
    /// <summary>New rows: the template/source sheet (-1 = empty sheet) and the copy options.</summary>
    public long SourceId { get; }
    public SheetCopyOptions Options { get; }
    public bool IsNew { get; }

    public SheetRow(RowState state, SheetInfo info, long sourceId = -1, SheetCopyOptions? options = null) : base(state)
    {
        Info = info;
        IsNew = state != RowState.Existing;
        SourceId = sourceId;
        Options = options ?? new SheetCopyOptions();
        Init(SheetProps.Number, info.Number);
        Init(SheetProps.Name, info.Name);
        Init(SheetProps.TitleBlock, info.TitleBlockTypeId.ToString());
        foreach (var kv in info.Params) Init(P + kv.Key, kv.Value);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public string? Number { get => Get<string>(); set => Set(value); }
    public string? Name { get => Get<string>(); set => Set(value); }
    public string? TitleBlock { get => Get<string>(); set => Set(value); }
    public string Views => Info.Views.Count == 0 ? "" : Info.Views.Count.ToString();
    public string ViewNames => string.Join("\n", Info.Views);
    public string Revisions => Info.Revisions;
    public string StateGlyph => State switch
    {
        RowState.ToCreate or RowState.ToDuplicate => "+",
        RowState.Modified => "✎",
        RowState.ToDelete => "✕",
        RowState.Error => "!",
        _ => "",
    };

    public string? this[string param]
    {
        get => Get<string>(P + param);
        set
        {
            if (Info.ReadOnly.Contains(param)) return;
            Set(value, P + param);
            Raise("Item[]");
        }
    }

    public bool HasParam(string param) => Info.Params.ContainsKey(param);

    /// <summary>Builder field value: Number, Name, Title block, or a parameter column.</summary>
    public string? Field(string f, IReadOnlyList<LabeledId> titleBlocks) => f switch
    {
        "Number" => Number,
        "Name" => Name,
        "Title block" => titleBlocks.FirstOrDefault(t => t.Id == TitleBlock)?.Label ?? "",
        _ => this[f],
    };

    public SheetChange ToChange()
    {
        var c = new SheetChange { Id = IsNew ? SourceId : Info.Id, Create = IsNew, Delete = State == RowState.ToDelete, Options = Options };
        if (IsNew || Number != Info.Number) c.Values[SheetProps.Number] = Number ?? "";
        if (IsNew || Name != Info.Name) c.Values[SheetProps.Name] = Name ?? "";
        if (TitleBlock != Info.TitleBlockTypeId.ToString() || IsNew && SourceId < 0) c.Values[SheetProps.TitleBlock] = TitleBlock ?? "-1";
        foreach (var kv in Info.Params)
        {
            if (Info.ReadOnly.Contains(kv.Key)) continue;
            var now = this[kv.Key] ?? "";
            if (IsNew ? now.Length > 0 : now != kv.Value) c.Values[kv.Key] = now;
        }
        return c;
    }
}

/// <summary>A title block type in the side panel with its sheet count.</summary>
public sealed partial class TitleBlockNode : ObservableObject
{
    public required string Id { get; init; }
    public required string Label { get; init; }
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>Sheets tab (docs/suite/10 cl. 1).</summary>
public sealed partial class SheetsViewModel : ObservableObject
{
    public const string AnySet = "All sheets", PrintPrefix = "Print set: ";
    private const string NoTitleBlock = "-1";
    private List<SheetRow> _selected = new();
    private List<NamedSet> _sets = new();
    private HashSet<string> _placeholderNumbers = new();
    private NameRecipe? _lastNumberRecipe, _lastNameRecipe;
    private static List<string> _columns = new();

    public ObservableCollection<SheetRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<TitleBlockNode> TitleBlocks { get; } = new();
    public ObservableCollection<string> SetNames { get; } = new() { AnySet };

    [ObservableProperty] private SheetLookups _lookups = new();
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _setFilter = AnySet;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _batchTitleBlock = NoTitleBlock;
    [ObservableProperty] private bool _nameLocked;
    [ObservableProperty] private bool _isBusy;

    public Func<Window?>? Owner { get; set; }
    /// <summary>Parameter columns shown in the table (the window builds them).</summary>
    public IReadOnlyList<string> Columns => _columns;
    public event Action? ColumnsChanged;

    /// <summary>Views on Sheets tab.</summary>
    public SheetViewsViewModel SheetViews { get; }

    /// <summary>Revisions tab.</summary>
    public RevisionsViewModel Revisions { get; }

    public SheetsViewModel()
    {
        SheetViews = new SheetViewsViewModel(() => Owner?.Invoke());
        Revisions = new RevisionsViewModel(() => Owner?.Invoke());
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = Filter;
        RowsView.SortDescriptions.Clear();
    }

    private bool Filter(object o)
    {
        if (o is not SheetRow r) return false;
        if (TitleBlocks.Any(t => t.IsChecked) && !TitleBlocks.Any(t => t.IsChecked && t.Id == r.Info.TitleBlockTypeId.ToString())) return false;
        if (SetFilter != AnySet && !r.IsNew && !(FindSet(SetFilter)?.UniqueIds.Contains(r.Info.UniqueId) ?? false)) return false;
        return Search.Length == 0 || (r.Number ?? "").ContainsIgnoreCase(Search) || (r.Name ?? "").ContainsIgnoreCase(Search);
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnSetFilterChanged(string value) { if (string.IsNullOrEmpty(value)) SetFilter = AnySet; else RowsView.Refresh(); }

    public int PendingCount => Rows.Count(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete);
    public void SetSelection(IEnumerable<SheetRow> rows) => _selected = rows.ToList();
    private List<SheetRow> SelectedOrShown => _selected.Count > 0 ? _selected : RowsView.Cast<SheetRow>().ToList();
    private IReadOnlyList<LabeledId> TitleBlockChoices => Lookups.TitleBlocks;

    // ---------- Load ----------

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        Status = "Reading sheets…";
        var columns = _columns.ToList();
        try
        {
            var (lookups, sheets, sets) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (SheetService.Lookups(doc), SheetService.ReadSheets(doc, columns), SetStore.Read(doc));
            });
            Lookups = lookups;
            _sets = sets;
            _columns = columns.Where(lookups.Parameters.Contains).ToList();
            _placeholderNumbers = sheets.Where(s => s.IsPlaceholder).Select(s => s.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var keep = TitleBlocks.Where(t => t.IsChecked).Select(t => t.Id).ToHashSet();
            Rows.Clear();
            var real = sheets.Where(s => !s.IsPlaceholder).ToList();
            foreach (var s in real) Track(new SheetRow(RowState.Existing, s));
            TitleBlocks.Clear();
            foreach (var g in real.GroupBy(s => s.TitleBlockTypeId).OrderBy(g => g.First().TitleBlock))
            {
                var n = new TitleBlockNode { Id = g.Key.ToString(), Label = g.Key < 0 ? "<No title block>" : g.First().TitleBlock, Count = g.Count(), IsChecked = keep.Contains(g.Key.ToString()) };
                n.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TitleBlockNode.IsChecked)) RowsView.Refresh(); };
                TitleBlocks.Add(n);
            }
            RefreshSetNames();
            ColumnsChanged?.Invoke();
            Status = $"{real.Count} sheets · {sheets.Count - real.Count} placeholders · {lookups.TitleBlocks.Count - 1} title block types";
        }
        catch (Exception ex) { Fail("Reading sheets failed", ex); }
        finally { IsBusy = false; }
    }

    private void Track(SheetRow r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is SheetProps.Number or SheetProps.Name) Revalidate();
            if (e.PropertyName == nameof(SheetRow.State)) OnPropertyChanged(nameof(PendingCount));
        };
        Rows.Add(r);
    }

    /// <summary>Numbers: required, unique among sheets and placeholders (Revit's rule); names and numbers: no forbidden characters.</summary>
    private void Revalidate()
    {
        var live = Rows.Where(r => r.State != RowState.ToDelete).ToList();
        var dupes = NameRules.Duplicates(live.Select(r => r.Number ?? ""));
        foreach (var r in Rows)
        {
            if (r.State == RowState.ToDelete || r.State == RowState.Existing && !r.IsModified && r.Error.Length == 0) { r.Error = ""; continue; }
            var n = r.Number ?? "";
            var e = n.Trim().Length == 0 ? "sheet number is empty" : NameRules.Check(n);
            if (e.Length == 0 && (dupes.Contains(n) || _placeholderNumbers.Contains(n) && (r.IsNew || n != r.Info.Number))) e = $"sheet number {n} is used twice";
            if (e.Length == 0) e = NameRules.Check(r.Name);
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    private HashSet<string> TakenNumbers() =>
        new(Rows.Select(r => r.Number ?? "").Concat(Rows.Select(r => r.Info.Number)).Concat(_placeholderNumbers), StringComparer.OrdinalIgnoreCase);

    // ---------- New / duplicate / delete ----------

    [RelayCommand]
    private void NewFromTemplate()
    {
        var sheets = Rows.Where(r => !r.IsNew).Select(r => r.Info).ToList();
        if (sheets.Count == 0) { MessageBox.Show(Owner?.Invoke(), "There is no sheet yet to use as a template. Create an empty sheet first.", "DocumentLink"); return; }
        var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.FromTemplate, "New sheets from a template sheet", sheets, TitleBlockChoices,
            _selected.FirstOrDefault(r => !r.IsNew)?.Info);
        if (req is null) return;
        Stage(Rows.First(r => !r.IsNew && r.Info.Id == req.SourceId), req, RowState.ToCreate);
    }

    [RelayCommand]
    private void NewEmpty()
    {
        var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.Empty, "New empty sheets", Array.Empty<SheetInfo>(), TitleBlockChoices);
        if (req is null) return;
        var numbers = SheetNumbers.Next(Rows.Where(r => !r.IsNew).Select(r => r.Info.Number).LastOrDefault() ?? "", req.Count, TakenNumbers());
        foreach (var n in numbers)
        {
            var tb = TitleBlockChoices.FirstOrDefault(t => t.Id == req.TitleBlock);
            Track(new SheetRow(RowState.ToCreate, new SheetInfo
            {
                Number = n, Name = "Unnamed", TitleBlockTypeId = long.TryParse(req.TitleBlock, out var id) ? id : -1, TitleBlock = tb?.Label ?? "",
                Params = _columns.ToDictionary(c => c, _ => ""),
            }));
        }
        Revalidate();
        Status = $"{numbers.Count} empty sheets staged.";
    }

    [RelayCommand]
    private void Duplicate()
    {
        var sources = _selected.Where(r => !r.IsNew).ToList();
        if (sources.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Select the sheets to duplicate.", "DocumentLink"); return; }
        var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.Duplicate, $"Duplicate {sources.Count} sheets", Array.Empty<SheetInfo>(), TitleBlockChoices);
        if (req is null) return;
        foreach (var s in sources) Stage(s, req with { SourceId = s.Info.Id }, RowState.ToDuplicate);
    }

    /// <summary>Stages <c>req.Count</c> copies of <paramref name="source"/>: next free numbers, same name, same parameter values.</summary>
    private void Stage(SheetRow source, SheetCopyRequest req, RowState state)
    {
        var numbers = SheetNumbers.Next(source.Info.Number, req.Count, TakenNumbers());
        var tbId = req.TitleBlock.Length > 0 && long.TryParse(req.TitleBlock, out var t) ? t : source.Info.TitleBlockTypeId;
        foreach (var n in numbers)
        {
            var info = new SheetInfo
            {
                Number = n, Name = source.Name ?? "", TitleBlockTypeId = tbId,
                TitleBlock = TitleBlockChoices.FirstOrDefault(x => x.Id == tbId.ToString())?.Label ?? "",
                Views = source.Info.Views.ToList(),
                Params = _columns.ToDictionary(c => c, c => source[c] ?? ""),
                ReadOnly = source.Info.ReadOnly.ToList(),
            };
            Track(new SheetRow(state, info, source.Info.Id, req.Options));
        }
        Revalidate();
        Status = $"{numbers.Count} sheets staged from {source.Info.Number}.";
    }

    [RelayCommand]
    private void Delete()
    {
        foreach (var r in _selected.ToList())
        {
            if (r.IsNew) Rows.Remove(r);
            else r.MarkDelete(r.State != RowState.ToDelete);
        }
        Revalidate();
    }

    // ---------- Rename / build ----------

    [RelayCommand]
    private void Rename() => RenameField("names", r => r.Name, (r, v) => r.Name = v, locked: NameLocked);

    [RelayCommand]
    private void Renumber() => RenameField("numbers", r => r.Number, (r, v) => r.Number = v, locked: false);

    private void RenameField(string what, Func<SheetRow, string?> get, Action<SheetRow, string> set, bool locked)
    {
        if (locked) { Status = "The Sheet Name column is locked."; return; }
        var rows = SelectedOrShown.Where(r => r.State != RowState.ToDelete).ToList();
        var rule = RenameDialog.Ask(Owner?.Invoke(), $"Rename {what} of {rows.Count} sheets", rows.Select(r => get(r) ?? "").ToList());
        if (rule is null) return;
        foreach (var r in rows) set(r, rule.Apply(get(r) ?? ""));
    }

    private string[] BuilderFields => new[] { "Number", "Name", "Title block" }.Concat(_columns).ToArray();

    [RelayCommand]
    private void BuildNumbers()
    {
        var rows = SelectedOrShown.Where(r => r.State != RowState.ToDelete).ToList();
        var recipe = NameBuilderDialog.Ask(Owner?.Invoke(), $"Build numbers for {rows.Count} sheets (in table order)", BuilderFields, rows.Count,
            i => f => rows[i].Field(f, TitleBlockChoices), _lastNumberRecipe);
        if (recipe is null) return;
        _lastNumberRecipe = recipe;
        var values = rows.Select((r, i) => recipe.Build(f => r.Field(f, TitleBlockChoices), i)).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i].Number = values[i];
    }

    [RelayCommand]
    private void BuildNames()
    {
        if (NameLocked) { Status = "The Sheet Name column is locked."; return; }
        var rows = SelectedOrShown.Where(r => r.State != RowState.ToDelete).ToList();
        var recipe = NameBuilderDialog.Ask(Owner?.Invoke(), $"Build names for {rows.Count} sheets (in table order)", BuilderFields, rows.Count,
            i => f => rows[i].Field(f, TitleBlockChoices), _lastNameRecipe);
        if (recipe is null) return;
        _lastNameRecipe = recipe;
        var values = rows.Select((r, i) => recipe.Build(f => r.Field(f, TitleBlockChoices), i)).ToList();
        for (var i = 0; i < rows.Count; i++) rows[i].Name = values[i];
    }

    [RelayCommand]
    private void SetTitleBlock()
    {
        var rows = SelectedOrShown.Where(r => r.State != RowState.ToDelete).ToList();
        foreach (var r in rows) r.TitleBlock = BatchTitleBlock;
        Status = $"Title block staged on {rows.Count} sheets.";
    }

    // ---------- Columns ----------

    [RelayCommand]
    private async Task ChooseColumnsAsync()
    {
        var chosen = CheckListDialog.Ask(Owner?.Invoke(), "Parameter columns", Lookups.Parameters, _columns);
        if (chosen is null || chosen.SequenceEqual(_columns)) return;
        if (PendingCount > 0 && MessageBox.Show(Owner?.Invoke(), $"Changing columns reloads the sheets; {PendingCount} staged changes are lost. Continue?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _columns = chosen;
        await LoadAsync();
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
        foreach (var r in Rows.Where(r => r.IsNew).ToList()) Rows.Remove(r);
        foreach (var r in Rows) r.RevertEdits();
        Revalidate();
    }

    [RelayCommand]
    private async Task OpenSheetAsync()
    {
        var r = _selected.FirstOrDefault(x => !x.IsNew);
        if (r is null) return;
        var id = r.Info.Id;
        try
        {
            await RevitTask.RunAsync(app =>
            {
                if (app.ActiveUIDocument.Document.GetElement(id.ToElementId()) is Autodesk.Revit.DB.View v) app.ActiveUIDocument.RequestViewChange(v);
            });
        }
        catch (Exception ex) { Fail("Open sheet failed", ex); }
    }

    // ---------- Sets ----------

    private NamedSet? FindSet(string name) => name.StartsWith(PrintPrefix)
        ? Lookups.PrintSets.FirstOrDefault(s => s.Name == name.Substring(PrintPrefix.Length))
        : _sets.FirstOrDefault(s => s.Kind == NamedSet.SheetKind && s.Name == name);

    private void RefreshSetNames()
    {
        var keep = SetFilter;
        while (SetNames.Count > 1) SetNames.RemoveAt(1);
        foreach (var s in _sets.Where(s => s.Kind == NamedSet.SheetKind).OrderBy(s => s.Name)) SetNames.Add(s.Name);
        foreach (var s in Lookups.PrintSets) SetNames.Add(PrintPrefix + s.Name);
        SetFilter = SetNames.Contains(keep) ? keep : AnySet;
        RowsView.Refresh();
    }

    [RelayCommand]
    private async Task AddToSetAsync()
    {
        var rows = _selected.Where(r => !r.IsNew).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Select sheets first.", "DocumentLink"); return; }
        var existing = _sets.Where(s => s.Kind == NamedSet.SheetKind).Select(s => s.Name).ToList();
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "Add to set", $"Set name for {rows.Count} sheets (existing: {(existing.Count == 0 ? "none" : string.Join(", ", existing))}). A new name creates the set.",
            SetFilter != AnySet && !SetFilter.StartsWith(PrintPrefix) ? SetFilter : "", "Add", s => s.Trim().Length == 0 ? "Enter a name." : s.StartsWith(PrintPrefix) ? "Choose another name." : null);
        if (name is null) return;
        var set = FindSet(name.Trim());
        if (set is null) { set = new NamedSet { Name = name.Trim(), Kind = NamedSet.SheetKind }; _sets.Add(set); }
        foreach (var r in rows) if (!set.UniqueIds.Contains(r.Info.UniqueId)) set.UniqueIds.Add(r.Info.UniqueId);
        await SaveSetsAsync($"{rows.Count} sheets added to '{set.Name}'.");
    }

    [RelayCommand]
    private async Task RemoveFromSetAsync()
    {
        if (SetFilter.StartsWith(PrintPrefix)) { MessageBox.Show(Owner?.Invoke(), "Print sets are changed with 'Save as print set'.", "DocumentLink"); return; }
        var set = FindSet(SetFilter);
        if (set is null) { MessageBox.Show(Owner?.Invoke(), "Choose the set in the set filter first.", "DocumentLink"); return; }
        foreach (var r in _selected) set.UniqueIds.Remove(r.Info.UniqueId);
        await SaveSetsAsync($"{_selected.Count} sheets removed from '{set.Name}'.");
    }

    [RelayCommand]
    private async Task DeleteSetAsync()
    {
        var set = SetFilter.StartsWith(PrintPrefix) ? null : FindSet(SetFilter);
        if (set is null) return;
        if (MessageBox.Show(Owner?.Invoke(), $"Delete the set '{set.Name}'? The sheets stay.", "DocumentLink", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        _sets.Remove(set);
        await SaveSetsAsync($"Set '{set.Name}' deleted.");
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

    /// <summary>Creates or updates a Revit print set from the selected sheets (or all shown).</summary>
    [RelayCommand]
    private async Task SavePrintSetAsync()
    {
        var rows = SelectedOrShown.Where(r => !r.IsNew && r.State != RowState.ToDelete).ToList();
        if (rows.Count == 0) return;
        var initial = SetFilter == AnySet ? "" : SetFilter.StartsWith(PrintPrefix) ? SetFilter.Substring(PrintPrefix.Length) : SetFilter;
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "Save as print set", $"Revit print set for {rows.Count} sheets. An existing print set with this name is replaced.",
            initial, "Save", s => s.Trim().Length == 0 ? "Enter a name." : null);
        if (name is null) return;
        var ids = rows.Select(r => r.Info.Id).ToList();
        try
        {
            var lookups = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                SheetService.SavePrintSet(doc, name.Trim(), ids);
                return SheetService.Lookups(doc);
            });
            Lookups = lookups;
            RefreshSetNames();
            Status = $"Print set '{name.Trim()}' saved with {ids.Count} sheets.";
        }
        catch (Exception ex) { Fail("Saving the print set failed", ex); }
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
        var deletes = pending.Where(r => r.State == RowState.ToDelete).ToList();
        if (deletes.Count > 0)
        {
            var unplaced = deletes.SelectMany(r => r.Info.PlacedViews).Distinct().ToList();
            var msg = $"{deletes.Count} sheets are DELETED." + (unplaced.Count == 0 ? "" :
                $"\n\nThese {unplaced.Count} views become unplaced (they are not deleted):\n" + string.Join("\n", unplaced.Take(15)) + (unplaced.Count > 15 ? $"\n… and {unplaced.Count - 15} more" : ""));
            if (MessageBox.Show(Owner?.Invoke(), msg + "\n\nEverything is one Undo step. Continue?", "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        }

        var changes = pending.Select(r => r.ToChange()).ToList();
        IsBusy = true;
        Status = $"Applying {changes.Count} changes…";
        try
        {
            var report = await RevitTask.RunAsync(app => SheetService.Apply(app.ActiveUIDocument.Document, changes));
            Log.Info($"Sheets apply: {changes.Count} changes, {report.Count(r => r.Result == ReportResult.Error)} errors; {report.LastOrDefault()?.Message}");
            ReportWindow.Open(Owner?.Invoke(), "Sheets – Apply", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        finally { IsBusy = false; }
        await LoadAsync();
        if (SheetViews.PendingCount == 0) await SheetViews.LoadAsync(); // new or deleted sheets show up there too
        if (Revisions.PendingCount == 0) await Revisions.LoadAsync();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
