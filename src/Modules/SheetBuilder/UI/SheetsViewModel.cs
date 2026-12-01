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
        PropertyChanged += (_, e) => { if (e.PropertyName is nameof(State) or nameof(Convert)) Raise(nameof(StateGlyph)); };
    }

    /// <summary>Placeholder staged to become a real sheet: "templateId|titleBlockId" (template -1 = empty sheet; title block "" = template's).</summary>
    public string? Convert { get => Get<string>(); set => Set(value); }
    public bool IsConverting => !string.IsNullOrEmpty(Convert);
    public SheetCopyOptions ConvertOptions { get; set; } = new();

    public string? Number { get => Get<string>(); set => Set(value); }
    public string? Name { get => Get<string>(); set => Set(value); }
    public string? TitleBlock { get => Get<string>(); set => Set(value); }
    public string Views => Info.Views.Count == 0 ? "" : Info.Views.Count.ToString();
    public string ViewNames => string.Join("\n", Info.Views);
    public string Revisions => Info.Revisions;
    public string StateGlyph => IsConverting && State != RowState.Error && State != RowState.ToDelete ? "→" : State switch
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
        if (IsConverting && State != RowState.ToDelete)
        {
            var parts = Convert!.Split('|');
            var cv = new SheetChange { Id = long.Parse(parts[0]), Create = true, ReplacesPlaceholder = Info.Id, Options = ConvertOptions };
            cv.Values[SheetProps.Number] = Number ?? "";
            cv.Values[SheetProps.Name] = Name ?? "";
            if (parts.Length > 1 && parts[1].Length > 0) cv.Values[SheetProps.TitleBlock] = parts[1];
            foreach (var kv in Info.Params)
                if (!Info.ReadOnly.Contains(kv.Key) && (this[kv.Key] ?? "") is { Length: > 0 } v) cv.Values[kv.Key] = v;
            return cv;
        }
        var c = new SheetChange
        {
            Id = IsNew ? SourceId : Info.Id, Create = IsNew, Placeholder = IsNew && Info.IsPlaceholder, Delete = State == RowState.ToDelete, Options = Options,
        };
        if (IsNew || Number != Info.Number) c.Values[SheetProps.Number] = Number ?? "";
        if (IsNew || Name != Info.Name) c.Values[SheetProps.Name] = Name ?? "";
        if (!Info.IsPlaceholder && (TitleBlock != Info.TitleBlockTypeId.ToString() || IsNew && SourceId < 0)) c.Values[SheetProps.TitleBlock] = TitleBlock ?? "-1";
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
    /// <summary>Numbers of the other kind (placeholders in the Sheets tab, real sheets in the Placeholders tab): Revit keeps all numbers unique.</summary>
    private HashSet<string> _otherNumbers = new();
    private NameRecipe? _lastNumberRecipe, _lastNameRecipe;
    private static readonly List<string>[] RememberedColumns = { new(), new() };
    private List<string> _columns;

    /// <summary>True = Placeholders tab (docs/suite/10 cl. 4): placeholder sheets, no title blocks or views.</summary>
    public bool IsPlaceholders { get; }
    public bool IsSheets => !IsPlaceholders;
    public string PanelTitle => IsPlaceholders ? "Placeholders (no title blocks)" : "Title blocks";
    /// <summary>Raised after an Apply (the other tab reloads: converted placeholders are sheets now).</summary>
    public event Action? Applied;

    public ObservableCollection<SheetRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<TitleBlockNode> TitleBlocks { get; } = new();
    public ObservableCollection<string> SetNames { get; } = new() { AnySet };

    [ObservableProperty] private SheetLookups _lookups = new();
    public IEnumerable<string> SheetScheduleNames => Lookups.SheetSchedules.Keys.OrderBy(k => k, StringComparer.CurrentCultureIgnoreCase);
    partial void OnLookupsChanged(SheetLookups value) => OnPropertyChanged(nameof(SheetScheduleNames));
    /// <summary>Picking a sheet list schedule sets the parameter columns to its fields (then the picker resets).</summary>
    [ObservableProperty] private string? _scheduleForColumns;
    partial void OnScheduleForColumnsChanged(string? value)
    {
        if (value is null || !Lookups.SheetSchedules.TryGetValue(value, out var fields)) return;
        var cols = fields.Where(Lookups.Parameters.Contains).Distinct().ToList();
        var skipped = fields.Count - cols.Count;
        _ = SetColumnsAsync(cols).ContinueWith(_ => { }, TaskScheduler.FromCurrentSynchronizationContext());
        Status = $"Columns from '{value}': {cols.Count} parameters" + (skipped > 0 ? $" ({skipped} fields are number, name or not sheet parameters)" : "") + ".";
        ScheduleForColumns = null;
    }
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

    public SheetsViewModel(bool placeholders = false)
    {
        IsPlaceholders = placeholders;
        _columns = RememberedColumns[placeholders ? 1 : 0].ToList();
        SheetViews = placeholders ? null! : new SheetViewsViewModel(() => Owner?.Invoke());
        if (!placeholders) SheetViews.SetSource = () => (SetNames, InSet);
        Revisions = placeholders ? null! : new RevisionsViewModel(() => Owner?.Invoke());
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
            _otherNumbers = sheets.Where(s => s.IsPlaceholder != IsPlaceholders).Select(s => s.Number).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var keep = TitleBlocks.Where(t => t.IsChecked).Select(t => t.Id).ToHashSet();
            Rows.Clear();
            var real = sheets.Where(s => s.IsPlaceholder == IsPlaceholders).ToList();
            foreach (var s in real) Track(new SheetRow(RowState.Existing, s));
            TitleBlocks.Clear();
            foreach (var g in real.Where(_ => IsSheets).GroupBy(s => s.TitleBlockTypeId).OrderBy(g => g.First().TitleBlock))
            {
                var n = new TitleBlockNode { Id = g.Key.ToString(), Label = g.Key < 0 ? "<No title block>" : g.First().TitleBlock, Count = g.Count(), IsChecked = keep.Contains(g.Key.ToString()) };
                n.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(TitleBlockNode.IsChecked)) RowsView.Refresh(); };
                TitleBlocks.Add(n);
            }
            RefreshSetNames();
            ColumnsChanged?.Invoke();
            Status = IsPlaceholders ? $"{real.Count} placeholders · {sheets.Count - real.Count} sheets" : $"{real.Count} sheets · {sheets.Count - real.Count} placeholders · {lookups.TitleBlocks.Count - 1} title block types";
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
            if (e.Length == 0 && (dupes.Contains(n) || _otherNumbers.Contains(n) && (r.IsNew || n != r.Info.Number))) e = $"sheet number {n} is used twice";
            if (e.Length == 0) e = NameRules.Check(r.Name);
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    private HashSet<string> TakenNumbers() =>
        new(Rows.Select(r => r.Number ?? "").Concat(Rows.Select(r => r.Info.Number)).Concat(_otherNumbers), StringComparer.OrdinalIgnoreCase);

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
        var count = 0;
        var titleBlock = "";
        if (IsPlaceholders) count = AskCount("New placeholders", "How many placeholder sheets?");
        else
        {
            var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.Empty, "New empty sheets", Array.Empty<SheetInfo>(), TitleBlockChoices);
            if (req is not null) (count, titleBlock) = (req.Count, req.TitleBlock);
        }
        if (count == 0) return;
        AddNew(SheetNumbers.Next(Rows.Where(r => !r.IsNew).Select(r => r.Info.Number).LastOrDefault() ?? "", count, TakenNumbers()), "Unnamed", titleBlock, null);
    }

    /// <summary>New empty sheets (or placeholders) with the given numbers; null params = empty.</summary>
    private void AddNew(IEnumerable<string> numbers, string name, string titleBlock, Dictionary<string, string>? values)
    {
        var n = 0;
        foreach (var number in numbers)
        {
            var tb = TitleBlockChoices.FirstOrDefault(t => t.Id == titleBlock);
            Track(new SheetRow(RowState.ToCreate, new SheetInfo
            {
                Number = number, Name = name, IsPlaceholder = IsPlaceholders,
                TitleBlockTypeId = !IsPlaceholders && long.TryParse(titleBlock, out var id) ? id : -1, TitleBlock = tb?.Label ?? "",
                Params = _columns.ToDictionary(c => c, c => values is not null && values.TryGetValue(c, out var v) ? v : ""),
            }));
            n++;
        }
        Revalidate();
        Status = $"{n} new {(IsPlaceholders ? "placeholders" : "sheets")} staged.";
    }

    private int AskCount(string heading, string message)
    {
        var text = ChoiceDialog.AskText(Owner?.Invoke(), heading, message, "1", "Stage",
            s => int.TryParse(s, out var n) && n is >= 1 and <= 500 ? null : "1 to 500.");
        return text is null ? 0 : int.Parse(text);
    }

    [RelayCommand]
    private void Duplicate()
    {
        var sources = _selected.Where(r => !r.IsNew).ToList();
        if (sources.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Select the sheets to duplicate.", "DocumentLink"); return; }
        if (IsPlaceholders)
        {
            var count = AskCount($"Duplicate {sources.Count} placeholders", "Copies of each placeholder:");
            if (count == 0) return;
            foreach (var s in sources) Stage(s, new SheetCopyRequest(s.Info.Id, count, "", new SheetCopyOptions()), RowState.ToDuplicate);
            return;
        }
        var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.Duplicate, $"Duplicate {sources.Count} sheets", Array.Empty<SheetInfo>(), TitleBlockChoices);
        if (req is null) return;
        foreach (var s in sources) Stage(s, req with { SourceId = s.Info.Id }, RowState.ToDuplicate);
    }

    /// <summary>Real sheets to pick a template from when converting placeholders (set by the window from the Sheets tab).</summary>
    public Func<IReadOnlyList<SheetInfo>>? TemplateSheets { get; set; }

    /// <summary>Stages the selected placeholders to become real sheets (same number, name and values), from a template or empty.</summary>
    [RelayCommand]
    private void ConvertToSheets()
    {
        var rows = _selected.Where(r => !r.IsNew && r.State != RowState.ToDelete).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Select the placeholders to convert.", "DocumentLink"); return; }
        var req = SheetCopyDialog.Ask(Owner?.Invoke(), SheetCopyDialog.Mode.Convert, $"Convert {rows.Count} placeholders to sheets", TemplateSheets?.Invoke() ?? Array.Empty<SheetInfo>(), TitleBlockChoices);
        if (req is null) return;
        foreach (var r in rows) { r.ConvertOptions = req.Options; r.Convert = $"{req.SourceId}|{req.TitleBlock}"; }
        Status = $"{rows.Count} placeholders staged to become sheets (→). Apply creates them and removes the placeholders.";
    }

    // ---------- Excel ----------

    private string ExcelSheetName => IsPlaceholders ? "Placeholders" : "Sheets";

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = $"{ExcelSheetName}.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var rows = RowsView.Cast<SheetRow>().Where(r => r.State != RowState.ToDelete).Select(r => new Core.Excel.SheetTableRow
            {
                Id = r.IsNew ? null : r.Info.Id, Number = r.Number ?? "", Name = r.Name ?? "",
                TitleBlock = IsPlaceholders ? null : TitleBlockChoices.FirstOrDefault(t => t.Id == r.TitleBlock)?.Label ?? "<None>",
                Params = _columns.ToDictionary(c => c, c => r[c] ?? ""),
            });
            Core.Excel.SheetTableExcel.Write(dlg.FileName, ExcelSheetName, rows, _columns, IsPlaceholders ? null : TitleBlockChoices.Select(t => t.Label).ToList());
            Status = $"Exported to {System.IO.Path.GetFileName(dlg.FileName)}. Edit numbers, names and values; rows without Element Id become new {(IsPlaceholders ? "placeholders" : "sheets")}.";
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
            var report = new List<ReportRow>();
            int changed = 0, added = 0;
            foreach (var x in Core.Excel.SheetTableExcel.Read(dlg.FileName, ExcelSheetName))
            {
                string? tbId = null;
                if (!IsPlaceholders && x.TitleBlock is { Length: > 0 } tbLabel)
                {
                    tbId = TitleBlockChoices.FirstOrDefault(t => t.Label.Equals(tbLabel, StringComparison.OrdinalIgnoreCase))?.Id;
                    if (tbId is null) report.Add(new ReportRow(x.Number, "title block", ReportResult.Warning, $"'{tbLabel}' is not a title block type in the model – kept as it was"));
                }
                if (x.Id is null)
                {
                    AddNew(new[] { x.Number }, x.Name, tbId ?? "-1", x.Params);
                    added++;
                    continue;
                }
                var r = Rows.FirstOrDefault(row => !row.IsNew && row.Info.Id == x.Id);
                if (r is null) { report.Add(new ReportRow(x.Number, "import", ReportResult.Error, $"no {(IsPlaceholders ? "placeholder" : "sheet")} with Element Id {x.Id} – row skipped")); continue; }
                var before = r.IsModified;
                if (x.Number.Length > 0) r.Number = x.Number;
                if (!NameLocked) r.Name = x.Name;
                if (tbId is not null) r.TitleBlock = tbId;
                foreach (var c in _columns) if (x.Params.TryGetValue(c, out var v) && r.HasParam(c)) r[c] = v;
                if (r.IsModified && !before) changed++;
            }
            Revalidate();
            report.Add(new ReportRow("Import", "staged", ReportResult.Ok, $"{changed} changed, {added} new"));
            ReportWindow.Open(Owner?.Invoke(), $"{ExcelSheetName} – Excel import", report);
            Status = $"Imported: {changed} changed, {added} new, {report.Count(r => r.Result == ReportResult.Error)} rows skipped.";
        }
        catch (Exception ex) { Fail("Import failed", ex); }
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
                Number = n, Name = source.Name ?? "", TitleBlockTypeId = tbId, IsPlaceholder = source.Info.IsPlaceholder,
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
        if (chosen is not null) await SetColumnsAsync(chosen);
    }

    /// <summary>Shows these parameter columns (reloads the rows; asks first when staged changes would be lost).</summary>
    public async Task SetColumnsAsync(IReadOnlyList<string> columns)
    {
        if (columns.SequenceEqual(_columns)) return;
        if (PendingCount > 0 && MessageBox.Show(Owner?.Invoke(), $"Changing columns reloads the {(IsPlaceholders ? "placeholders" : "sheets")}; {PendingCount} staged changes are lost. Continue?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        _columns = columns.ToList();
        RememberedColumns[IsPlaceholders ? 1 : 0].Clear();
        RememberedColumns[IsPlaceholders ? 1 : 0].AddRange(_columns);
        await LoadAsync();
    }

    /// <summary>Profile keys of this table (prefix "Sheets." / "Placeholders.").</summary>
    private string P => IsPlaceholders ? "Placeholders." : "Sheets.";

    public void CaptureProfile(ModuleProfile p)
    {
        p.Lists[P + "Columns"] = _columns.ToList();
        if (_lastNumberRecipe is not null) p.Recipes[P + "Number"] = _lastNumberRecipe;
        if (_lastNameRecipe is not null) p.Recipes[P + "Name"] = _lastNameRecipe;
        p.Values[P + "NameLocked"] = NameLocked.ToString();
    }

    public async Task ApplyProfileAsync(ModuleProfile p)
    {
        _lastNumberRecipe = p.Recipe(P + "Number") ?? _lastNumberRecipe;
        _lastNameRecipe = p.Recipe(P + "Name") ?? _lastNameRecipe;
        NameLocked = p.GetBool(P + "NameLocked", NameLocked);
        if (p.Lists.ContainsKey(P + "Columns")) await SetColumnsAsync(p.List(P + "Columns").Where(c => Lookups.Parameters.Count == 0 || Lookups.Parameters.Contains(c)).ToList());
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

    /// <summary>Is the sheet in the named set (or print set)?</summary>
    public bool InSet(string set, long sheetId) =>
        Rows.FirstOrDefault(r => r.Info.Id == sheetId)?.Info.UniqueId is { } uid && (FindSet(set)?.UniqueIds.Contains(uid) ?? false);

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
        Applied?.Invoke();
        if (IsSheets && SheetViews.PendingCount == 0) await SheetViews.LoadAsync(); // new or deleted sheets show up there too
        if (IsSheets && Revisions.PendingCount == 0) await Revisions.LoadAsync();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
