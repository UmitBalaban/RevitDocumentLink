using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ParamManager.UI;

/// <summary>One staged parameter in the table.</summary>
public sealed class ParamRow : StagedRow
{
    public long ExistingId { get; }
    public ParamDef? Original { get; }
    public bool IsShared { get; }

    public ParamRow(RowState state, ParamDef d, long existingId = -1) : base(state)
    {
        ExistingId = existingId;
        Original = existingId >= 0 ? d.Clone() : null;
        IsShared = d.IsShared;
        Init(nameof(Name), d.Name);
        Init(nameof(SharedGroup), d.SharedGroup);
        Init(nameof(Guid), d.Guid);
        Init(nameof(DataType), d.DataType);
        Init(nameof(Group), d.Group);
        Init(nameof(IsInstance), d.IsInstance);
        Init(nameof(VariesAcrossGroups), d.VariesAcrossGroups);
        Init(nameof(Description), d.Description);
        Init(nameof(CategoriesKey), Key(d.Categories));
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public bool IsNew => ExistingId < 0;
    public string Source => IsNew ? "Shared (new)" : IsShared ? "Shared" : "Project";
    public string? Name { get => Get<string>(); set => Set(value); }
    public string? SharedGroup { get => Get<string>(); set => Set(value); }
    public string? Guid { get => Get<string>(); set => Set(value); }
    public string? DataType { get => Get<string>(); set => Set(value); }
    public string? Group { get => Get<string>(); set => Set(value); }
    public bool IsInstance { get => Get<bool>(); set { Set(value); Raise(nameof(CanVary)); } }
    public bool VariesAcrossGroups { get => Get<bool>(); set => Set(value); }
    public string? Description { get => Get<string>(); set => Set(value); }
    /// <summary>Categories as a sorted "|"-joined string so edits are tracked like any other value.</summary>
    public string? CategoriesKey { get => Get<string>(); private set { Set(value); Raise(nameof(CategoryCount)); Raise(nameof(Categories)); Raise(nameof(CategoriesText)); Raise(nameof(CategoriesTooltip)); } }

    public bool CanVary => IsInstance;
    public IReadOnlyCollection<string> Categories =>
        (CategoriesKey ?? "").Split(new[] { '|' }, StringSplitOptions.RemoveEmptyEntries);
    public int CategoryCount => Categories.Count;

    /// <summary>Category id -> name, filled by the window from Revit (one table for all rows).</summary>
    public static Dictionary<string, string> CategoryLabels { get; set; } = new();
    private IEnumerable<string> CategoryNames => Categories.Select(c => CategoryLabels.TryGetValue(c, out var l) ? l : c).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase);
    /// <summary>"(3) Doors, Walls, Windows" - shown in the table so the binding is visible without selecting the row.</summary>
    public string CategoriesText => CategoryCount == 0 ? "" : $"({CategoryCount}) {string.Join(", ", CategoryNames)}";
    public string? CategoriesTooltip => CategoryCount == 0 ? null : string.Join(Environment.NewLine, CategoryNames);

    /// <summary>Adds the categories, or replaces the row's categories with them.</summary>
    public void SetCategories(IEnumerable<string> bics, bool replace) =>
        CategoriesKey = Key(replace ? bics : Categories.Concat(bics));

    public void SetCategory(string bic, bool on)
    {
        var set = new HashSet<string>(Categories);
        if (on ? set.Add(bic) : set.Remove(bic)) CategoriesKey = Key(set);
    }

    public string StateGlyph => State switch
    {
        RowState.ToCreate or RowState.ToDuplicate => "+",
        RowState.Modified => "✎",
        RowState.ToDelete => "✕",
        RowState.Error => "!",
        _ => "",
    };

    public ParamDef ToDef() => new()
    {
        Name = Name ?? "", IsShared = IsShared || IsNew, SharedGroup = SharedGroup ?? "", Guid = Guid ?? "",
        DataType = DataType ?? "", Group = Group ?? "", IsInstance = IsInstance, VariesAcrossGroups = IsInstance && VariesAcrossGroups,
        Description = Description ?? "", Categories = Categories.ToList(),
    };

    private static string Key(IEnumerable<string> cats) => string.Join("|", cats.Distinct().OrderBy(c => c, StringComparer.Ordinal));
}

/// <summary>A category in the side panel. Three-state: all / some / none of the selected rows have it.</summary>
public sealed partial class CategoryNode : ObservableObject
{
    public required LabeledId Item { get; init; }
    public string Label => Item.Label;
    public string Discipline => Item.Extra;
    internal Action<CategoryNode, bool>? Toggled;
    internal bool Quiet;
    [ObservableProperty] private bool? _isChecked = false;

    partial void OnIsCheckedChanged(bool? value)
    {
        if (Quiet) return;
        // A click on an indeterminate box checks it (WPF would cycle to unchecked otherwise).
        Toggled?.Invoke(this, value != false);
    }
}

/// <summary>Parameters window (docs/suite/30 cl. 1–2): staged table + category side panel, one Apply.</summary>
public sealed partial class ParamViewModel : ObservableObject
{
    public ObservableCollection<ParamRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<CategoryNode> CategoryNodes { get; } = new();
    public ICollectionView CategoriesView { get; }
    public ObservableCollection<string> Disciplines { get; } = new() { "All disciplines" };

    [ObservableProperty] private ParamLookups _lookups = new();
    [ObservableProperty] private string _sharedFile = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _categorySearch = "";
    [ObservableProperty] private string _discipline = "All disciplines";
    [ObservableProperty] private bool _checkedOnly;
    [ObservableProperty] private bool _showExisting = true;
    [ObservableProperty] private bool _isBusy;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _selectionText = "Select parameters on the left to assign categories.";

    private List<ParamRow> _selected = new();
    public Func<Window?>? Owner { get; set; }

    /// <summary>Shared File Editor tab.</summary>
    public SharedFileViewModel SharedFileEditor { get; }

    /// <summary>Transfer tab.</summary>
    public TransferViewModel Transfer { get; }

    /// <summary>Adds definitions from the shared file as new rows (same GUID) unless a row with that GUID / name exists. Returns the count.</summary>
    public int StageFromSharedFile(IEnumerable<ParamDef> defs)
    {
        if (IsFamily) return FamilyDoc.StageShared(defs);
        var n = 0;
        foreach (var d in defs)
        {
            if (Rows.Any(r => string.Equals(r.Guid, d.Guid, StringComparison.OrdinalIgnoreCase) ||
                              string.Equals(r.Name, d.Name, StringComparison.OrdinalIgnoreCase))) continue;
            Track(new ParamRow(RowState.ToCreate, d));
            n++;
        }
        Revalidate();
        return n;
    }

    /// <summary>Family Parameters + Nested tabs (family documents).</summary>
    public FamilyDocViewModel FamilyDoc { get; }

    /// <summary>True when the window was opened in a family document: family tabs instead of project tabs.</summary>
    [ObservableProperty] private bool _isFamily;
    public bool IsProject => !IsFamily;
    partial void OnIsFamilyChanged(bool value) => OnPropertyChanged(nameof(IsProject));

    public ParamViewModel()
    {
        FamilyDoc = new FamilyDocViewModel(this);
        SharedFileEditor = new SharedFileViewModel(this);
        Transfer = new TransferViewModel(this);
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is ParamRow r && (ShowExisting || r.IsNew) &&
            (Search.Length == 0 || (r.Name ?? "").ContainsIgnoreCase(Search) || (r.Description ?? "").ContainsIgnoreCase(Search) ||
             (r.SharedGroup ?? "").ContainsIgnoreCase(Search));
        CategoriesView = CollectionViewSource.GetDefaultView(CategoryNodes);
        CategoriesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(CategoryNode.Discipline)));
        CategoriesView.Filter = o => o is CategoryNode n &&
            (Discipline == "All disciplines" || n.Discipline == Discipline) &&
            (!CheckedOnly || n.IsChecked != false) &&
            (CategorySearch.Length == 0 || n.Label.ContainsIgnoreCase(CategorySearch));
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnShowExistingChanged(bool value) => RowsView.Refresh();
    partial void OnCategorySearchChanged(string value) => CategoriesView.Refresh();
    partial void OnDisciplineChanged(string value)
    {
        // Rebuilding the Disciplines list makes the ComboBox push null; fall back to all instead of showing nothing.
        if (string.IsNullOrEmpty(value)) { Discipline = "All disciplines"; return; }
        CategoriesView.Refresh();
    }
    partial void OnCheckedOnlyChanged(bool value) => CategoriesView.Refresh();

    public int PendingCount => Rows.Count(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete);

    // ---------- Load ----------

    [RelayCommand]
    public async Task LoadAsync()
    {
        await Busy("Reading parameters…", async () =>
        {
            var (lookups, existing, file, isFamily) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                var family = doc.IsFamilyDocument;
                return (ParameterService.Lookups(doc), family ? new List<(long, ParamDef)>() : ParameterService.ReadExisting(doc),
                    app.Application.SharedParametersFilename ?? "", family);
            });
            Lookups = lookups;
            ParamRow.CategoryLabels = lookups.Categories.ToDictionary(c => c.Id, c => c.Label);
            if (SharedFile.Length == 0) SharedFile = file;
            IsFamily = isFamily;
            if (isFamily)
            {
                await FamilyDoc.LoadAsync();
                Status = FamilyDoc.Status;
                return;
            }

            CategoryNodes.Clear();
            foreach (var c in lookups.Categories)
                CategoryNodes.Add(new CategoryNode { Item = c, Toggled = OnCategoryToggled });
            // Keep "All disciplines" (item 0) so the ComboBox never loses its selection.
            while (Disciplines.Count > 1) Disciplines.RemoveAt(1);
            foreach (var d in lookups.Categories.Select(c => c.Extra).Distinct().OrderBy(d => d)) Disciplines.Add(d);

            // Staged new rows survive a reload; existing rows are re-read from the model.
            var staged = Rows.Where(r => r.IsNew).ToList();
            Rows.Clear();
            foreach (var r in staged) Track(r);
            foreach (var (id, def) in existing) Track(new ParamRow(RowState.Existing, def, id));
            Status = $"{existing.Count} project parameters · shared file: {(SharedFile.Length == 0 ? "none set" : SharedFile)}";
            Revalidate();
        });
    }

    private void Track(ParamRow r)
    {
        r.PropertyChanged += OnRowChanged;
        Rows.Add(r);
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ParamRow.Name) or nameof(ParamRow.DataType) or nameof(ParamRow.CategoriesKey) or nameof(ParamRow.Guid))
            Revalidate();
        if (e.PropertyName == nameof(ParamRow.State)) OnPropertyChanged(nameof(PendingCount));
    }

    /// <summary>Quick checks while editing (the full check against the project runs on Apply).</summary>
    private void Revalidate()
    {
        var active = Rows.Where(r => r.State != RowState.ToDelete).ToList();
        var dupes = NameRules.Duplicates(active.Select(r => r.Name ?? ""));
        foreach (var r in Rows)
        {
            if (r.State == RowState.ToDelete || (r.State == RowState.Existing && !r.IsModified)) { r.Error = ""; continue; }
            var e = NameRules.Check(r.Name);
            if (e.Length == 0 && dupes.Contains(r.Name ?? "")) e = "name used twice";
            if (e.Length == 0 && string.IsNullOrEmpty(r.DataType)) e = "no data type";
            if (e.Length == 0 && r.CategoryCount == 0) e = "no categories";
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    // ---------- Selection ↔ category panel ----------

    public void SetSelection(IEnumerable<ParamRow> rows)
    {
        _selected = rows.ToList();
        SelectionText = _selected.Count switch
        {
            0 => "Select parameters on the left to assign categories.",
            1 => $"Categories of '{_selected[0].Name}'",
            _ => $"Categories of {_selected.Count} parameters (ticks apply to all)",
        };
        RefreshChecks();
    }

    private List<string> _copiedCategories = new();
    public bool HasCopiedCategories => _copiedCategories.Count > 0;

    /// <summary>Copies the categories of the first selected parameter.</summary>
    [RelayCommand]
    private void CopyCategories()
    {
        if (_selected.FirstOrDefault() is not { } r) return;
        _copiedCategories = r.Categories.ToList();
        OnPropertyChanged(nameof(HasCopiedCategories));
        Status = $"{_copiedCategories.Count} categories of '{r.Name}' copied – select parameters, then Paste categories.";
    }

    /// <summary>"add" or "replace" the copied categories on the selected parameters.</summary>
    [RelayCommand]
    private void PasteCategories(string? mode) => GiveCategories(_copiedCategories, _selected, mode == "replace");

    /// <summary>Drag and drop: the categories of <paramref name="from"/> go to <paramref name="to"/> (added, or replacing with Ctrl).</summary>
    public void GiveCategories(IReadOnlyCollection<string> cats, IEnumerable<ParamRow> to, bool replace)
    {
        var rows = to.ToList();
        if (cats.Count == 0 || rows.Count == 0) return;
        foreach (var r in rows) r.SetCategories(cats, replace);
        RefreshChecks();
        Status = $"{cats.Count} categories {(replace ? "set on" : "added to")} {rows.Count} parameters.";
    }

    private void RefreshChecks()
    {
        foreach (var n in CategoryNodes)
        {
            var count = _selected.Count(r => r.Categories.Contains(n.Item.Id));
            n.Quiet = true;
            n.IsChecked = count == 0 ? false : count == _selected.Count ? true : null;
            n.Quiet = false;
        }
        if (CheckedOnly) CategoriesView.Refresh();
    }

    private void OnCategoryToggled(CategoryNode node, bool on)
    {
        var editable = _selected.Where(r => r.State != RowState.ToDelete).ToList();
        if (editable.Count == 0) { RefreshChecks(); return; }
        foreach (var r in editable) r.SetCategory(node.Item.Id, on);
        RefreshChecks();
    }

    [RelayCommand]
    private void CheckVisibleCategories(string? on)
    {
        var check = on != "false";
        foreach (var n in CategoriesView.Cast<CategoryNode>().ToList())
            foreach (var r in _selected.Where(r => r.State != RowState.ToDelete)) r.SetCategory(n.Item.Id, check);
        RefreshChecks();
    }

    // ---------- Row commands ----------

    [RelayCommand]
    private void Add()
    {
        var text = Lookups.DataTypes.FirstOrDefault(d => d.Label == "Text")?.Id ?? Lookups.DataTypes.FirstOrDefault()?.Id ?? "";
        var n = 1;
        while (Rows.Any(r => string.Equals(r.Name, $"New Parameter {n}", StringComparison.OrdinalIgnoreCase))) n++;
        var row = new ParamRow(RowState.ToCreate, new ParamDef { Name = $"New Parameter {n}", DataType = text });
        Track(row);
        Revalidate();
        RowAdded?.Invoke(row);
    }

    public event Action<ParamRow>? RowAdded;

    [RelayCommand]
    private void Duplicate()
    {
        foreach (var r in _selected.ToList())
        {
            var d = r.ToDef();
            d.Guid = "";
            d.Name = $"{d.Name} copy";
            Track(new ParamRow(RowState.ToDuplicate, d));
        }
        Revalidate();
    }

    [RelayCommand]
    private void Delete()
    {
        foreach (var r in _selected.ToList())
        {
            if (r.IsNew) { r.PropertyChanged -= OnRowChanged; Rows.Remove(r); }
            else r.MarkDelete(r.State != RowState.ToDelete);
        }
        Revalidate();
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) r.RevertEdits();
        Revalidate();
        RefreshChecks();
    }

    [RelayCommand]
    private void DiscardStaging()
    {
        foreach (var r in Rows.Where(r => r.IsNew).ToList()) { r.PropertyChanged -= OnRowChanged; Rows.Remove(r); }
        foreach (var r in Rows) r.RevertEdits();
        Revalidate();
        RefreshChecks();
    }

    [RelayCommand]
    private void Rename()
    {
        var rows = _selected.Where(r => r.IsNew).ToList();
        if (rows.Count == 0)
        {
            MessageBox.Show(Owner?.Invoke(), "Select new parameters to rename. Existing project parameters can't be renamed here.", "DocumentLink");
            return;
        }
        var rule = RenameDialog.Ask(Owner?.Invoke(), $"Rename {rows.Count} parameters", rows.Select(r => r.Name ?? "").ToList());
        if (rule is null) return;
        foreach (var r in rows) r.Name = rule.Apply(r.Name ?? "");
    }

    // ---------- Excel ----------

    [RelayCommand]
    private void ExportExcel()
    {
        var rows = (_selected.Count > 1 ? _selected : RowsView.Cast<ParamRow>().ToList()).Where(r => r.State != RowState.ToDelete).ToList();
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Parameters.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            ParamTableExcel.Write(dlg.FileName, rows.Select(r => r.ToDef()), Lookups);
            Status = $"{rows.Count} parameters exported to {dlg.FileName}";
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
            var problems = new List<string>();
            var defs = ParamTableExcel.Read(dlg.FileName, Lookups, problems);
            int added = 0, updated = 0;
            foreach (var d in defs)
            {
                var existing = Rows.FirstOrDefault(r => string.Equals(r.Name, d.Name, StringComparison.OrdinalIgnoreCase));
                if (existing is null) { Track(new ParamRow(RowState.ToCreate, d)); added++; continue; }
                // Same name: Excel edits the staged / existing row (binding, group, instance/type, description).
                existing.Group = d.Group;
                existing.IsInstance = d.IsInstance;
                existing.VariesAcrossGroups = d.VariesAcrossGroups;
                if (existing.IsNew) { existing.DataType = d.DataType; existing.SharedGroup = d.SharedGroup; existing.Guid = d.Guid; existing.Description = d.Description; }
                foreach (var c in existing.Categories.Except(d.Categories).ToList()) existing.SetCategory(c, false);
                foreach (var c in d.Categories) existing.SetCategory(c, true);
                updated++;
            }
            Revalidate();
            RefreshChecks();
            Status = $"Excel: {added} new, {updated} updated" + (problems.Count > 0 ? $", {problems.Count} problems" : "");
            if (problems.Count > 0)
                ReportWindow.Open(Owner?.Invoke(), "Excel import problems",
                    problems.Select(p => new ReportRow(Path.GetFileName(dlg.FileName), "read", ReportResult.Warning, p)).ToList());
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    [RelayCommand]
    private void BrowseSharedFile()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Shared parameter file (*.txt)|*.txt", CheckFileExists = false, FileName = SharedFile };
        if (dlg.ShowDialog(Owner?.Invoke()) == true) SharedFile = dlg.FileName;
    }

    // ---------- Apply ----------

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var pending = Rows.Where(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete).ToList();
        var blocked = Rows.Count(r => r.State == RowState.Error);
        if (pending.Count == 0)
        {
            MessageBox.Show(Owner?.Invoke(), blocked > 0 ? $"Nothing to apply – {blocked} rows have errors (see the ! column)." : "Nothing to apply.", "DocumentLink");
            return;
        }
        var deletes = pending.Count(r => r.State == RowState.ToDelete);
        var rebinds = pending.Count(r => r.State == RowState.Modified);
        if (deletes > 0 || rebinds > 0)
        {
            var msg = $"Apply {pending.Count} changes?" +
                      (rebinds > 0 ? $"\n• {rebinds} existing parameters are re-bound (categories / instance-type / group)." : "") +
                      (deletes > 0 ? $"\n• {deletes} parameters are DELETED with all their values." : "") +
                      "\n\nEverything is one Undo step in Revit.";
            if (MessageBox.Show(Owner?.Invoke(), msg, "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        }

        var changes = pending.Select(r => new ParamChange { Def = r.ToDef(), ExistingId = r.ExistingId, Original = r.Original, Delete = r.State == RowState.ToDelete }).ToList();
        var file = SharedFile;
        List<ReportRow>? report = null;
        await Busy($"Applying {changes.Count} parameters…", async () =>
        {
            report = await RevitTask.RunAsync(app => ParameterService.Apply(app.Application, app.ActiveUIDocument.Document, changes, file));
        });
        if (report is null) return;
        Log.Info($"Parameters apply: {report.Count(r => r.Result == ReportResult.Ok)} ok, {report.Count(r => r.Result == ReportResult.Error)} errors");

        // Applied new rows leave the staging; failed ones stay with their error.
        var failed = new HashSet<string>(report.Where(r => r.Result == ReportResult.Error).Select(r => r.Item), StringComparer.OrdinalIgnoreCase);
        foreach (var r in pending.Where(r => r.IsNew && !failed.Contains(r.Name ?? "")).ToList()) { r.PropertyChanged -= OnRowChanged; Rows.Remove(r); }
        ReportWindow.Open(Owner?.Invoke(), "Parameters – Apply", report);
        await LoadAsync();
        foreach (var r in Rows.Where(r => r.IsNew && failed.Contains(r.Name ?? "")))
            r.Error = report.First(x => x.Result == ReportResult.Error && string.Equals(x.Item, r.Name, StringComparison.OrdinalIgnoreCase)).Message;
    }

    private async Task Busy(string text, Func<Task> work)
    {
        IsBusy = true;
        Status = text;
        try { await work(); }
        catch (Exception ex) { Fail("Operation failed", ex); }
        finally { IsBusy = false; }
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
