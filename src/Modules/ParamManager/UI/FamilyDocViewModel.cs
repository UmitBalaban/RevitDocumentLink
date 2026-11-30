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

/// <summary>One parameter of the open family document.</summary>
public sealed class FamRow : StagedRow
{
    public string? OriginalName { get; }
    public bool WasShared { get; }
    public string Guid { get; }
    public string Value { get; }

    public FamRow(RowState state, FamilyParamDef d, string value = "") : base(state)
    {
        OriginalName = state == RowState.Existing ? d.Name : null;
        WasShared = d.IsShared;
        Guid = d.Guid;
        Value = value;
        Init(nameof(Name), d.Name);
        Init(nameof(DataType), d.DataType);
        Init(nameof(Group), d.Group);
        Init(nameof(IsInstance), d.IsInstance);
        Init(nameof(Formula), d.Formula);
        Init(nameof(IsShared), d.IsShared);
        PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph));
            if (e.PropertyName == nameof(IsShared)) Raise(nameof(Source));
        };
    }

    public bool IsNew => OriginalName is null;
    public string? Name { get => Get<string>(); set => Set(value); }
    public string? DataType { get => Get<string>(); set => Set(value); }
    public string? Group { get => Get<string>(); set => Set(value); }
    public bool IsInstance { get => Get<bool>(); set => Set(value); }
    public string? Formula { get => Get<string>(); set => Set(value); }
    /// <summary>Wanted kind; differs from <see cref="WasShared"/> when a conversion is staged.</summary>
    public bool IsShared { get => Get<bool>(); set => Set(value); }

    public string Source => IsNew ? (IsShared ? "Shared (new)" : "Family (new)")
        : WasShared == IsShared ? (IsShared ? "Shared" : "Family")
        : IsShared ? "Family → Shared" : "Shared → Family";

    public string StateGlyph => State switch
    {
        RowState.ToCreate or RowState.ToDuplicate => "+",
        RowState.Modified => "✎",
        RowState.ToDelete => "✕",
        RowState.Error => "!",
        _ => "",
    };

    public FamilyParamChange ToChange() => new()
    {
        OriginalName = OriginalName,
        Delete = State == RowState.ToDelete,
        ConvertToShared = !IsNew && !WasShared && IsShared,
        ConvertToFamily = !IsNew && WasShared && !IsShared,
        Def = new FamilyParamDef
        {
            Name = Name ?? "", IsShared = IsShared, Guid = WasShared && IsShared ? Guid : "", DataType = DataType ?? "",
            Group = Group ?? "", IsInstance = IsInstance, Formula = Formula ?? "",
        },
    };
}

/// <summary>A parameter of the highlighted nested element and the host parameter it should drive it.</summary>
public sealed partial class NestedRow : ObservableObject
{
    public required NestedParam Param { get; init; }
    public string Name => Param.Name;
    public string Kind => Param.IsTypeParameter ? "Type" : "Instance";
    public string Original => Param.AssociatedWith;
    [ObservableProperty] private string _host = "";
    public bool IsChanged => Host.Trim() != Original;
    partial void OnHostChanged(string value) => OnPropertyChanged(nameof(IsChanged));
}

/// <summary>Family Parameters + Nested tabs (docs/suite/30 cl. 5), shown when the active document is a family.</summary>
public sealed partial class FamilyDocViewModel : ObservableObject
{
    private readonly ParamViewModel _owner;
    private List<FamRow> _selected = new();

    public ObservableCollection<FamRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<NestedItem> NestedItems { get; } = new();
    public ObservableCollection<NestedRow> NestedRows { get; } = new();
    public ObservableCollection<string> HostNames { get; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private string _nestedStatus = "Pick a nested family on the left.";
    [ObservableProperty] private NestedItem? _nested;

    public FamilyDocViewModel(ParamViewModel owner)
    {
        _owner = owner;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is FamRow r && (Search.Length == 0 || (r.Name ?? "").ContainsIgnoreCase(Search) || (r.Formula ?? "").ContainsIgnoreCase(Search));
    }

    private Window? Owner => _owner.Owner?.Invoke();
    partial void OnSearchChanged(string value) => RowsView.Refresh();
    public int PendingCount => Rows.Count(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete);
    public void SetSelection(IEnumerable<FamRow> rows) => _selected = rows.ToList();

    // ---------- Load ----------

    public async Task LoadAsync()
    {
        try
        {
            var (ps, nested) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (FamilyParams.Read(doc), FamilyParams.ListNested(doc));
            });
            var staged = Rows.Where(r => r.IsNew).ToList();
            Rows.Clear();
            foreach (var r in staged) Track(r);
            foreach (var (d, v) in ps) Track(new FamRow(RowState.Existing, d, v));
            HostNames.Clear();
            foreach (var (d, _) in ps) HostNames.Add(d.Name);
            var keep = Nested?.Id;
            NestedItems.Clear();
            foreach (var n in nested) NestedItems.Add(n);
            Nested = NestedItems.FirstOrDefault(n => n.Id == keep) ?? Nested;
            Status = $"{ps.Count} family parameters · {nested.Count} nested family types";
            Revalidate();
        }
        catch (Exception ex) { Fail("Reading the family failed", ex); }
    }

    private void Track(FamRow r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(FamRow.Name) or nameof(FamRow.DataType)) Revalidate();
            if (e.PropertyName == nameof(FamRow.State)) OnPropertyChanged(nameof(PendingCount));
        };
        Rows.Add(r);
    }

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
            if (e.Length == 0 && r.IsShared && !r.IsNew && r.WasShared && r.OriginalName != r.Name) e = "shared parameters can't be renamed (convert to family first)";
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    // ---------- Row commands ----------

    [RelayCommand]
    private void Add()
    {
        var text = _owner.Lookups.DataTypes.FirstOrDefault(d => d.Label == "Text")?.Id ?? "";
        var n = 1;
        while (Rows.Any(r => string.Equals(r.Name, $"New Parameter {n}", StringComparison.OrdinalIgnoreCase))) n++;
        Track(new FamRow(RowState.ToCreate, new FamilyParamDef { Name = $"New Parameter {n}", DataType = text, IsInstance = true }));
        Revalidate();
    }

    [RelayCommand]
    private void Duplicate()
    {
        foreach (var r in _selected.ToList())
        {
            var d = r.ToChange().Def;
            d.Name += " copy";
            d.IsShared = false;
            d.Guid = "";
            Track(new FamRow(RowState.ToDuplicate, d));
        }
        Revalidate();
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

    [RelayCommand]
    private void Rename()
    {
        var rows = _selected.Where(r => !r.IsShared).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner, "Select family parameters (shared parameters keep their name).", "DocumentLink"); return; }
        var rule = RenameDialog.Ask(Owner, $"Rename {rows.Count} parameters", rows.Select(r => r.Name ?? "").ToList());
        if (rule is null) return;
        foreach (var r in rows) r.Name = rule.Apply(r.Name ?? "");
    }

    [RelayCommand] private void ToShared() { foreach (var r in _selected) r.IsShared = true; Revalidate(); }
    [RelayCommand] private void ToFamily() { foreach (var r in _selected) r.IsShared = false; Revalidate(); }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) r.RevertEdits();
        Revalidate();
    }

    /// <summary>Definitions from the Shared File tab become new shared family parameters.</summary>
    public int StageShared(IEnumerable<ParamDef> defs)
    {
        var n = 0;
        foreach (var d in defs)
        {
            if (Rows.Any(r => string.Equals(r.Name, d.Name, StringComparison.OrdinalIgnoreCase))) continue;
            Track(new FamRow(RowState.ToCreate, new FamilyParamDef { Name = d.Name, IsShared = true, Guid = d.Guid, DataType = d.DataType, Group = d.Group, IsInstance = true }));
            n++;
        }
        Revalidate();
        return n;
    }

    // ---------- Excel (same workbook as the project tab; categories are ignored here) ----------

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Family parameters.xlsx" };
        if (dlg.ShowDialog(Owner) != true) return;
        try
        {
            var defs = Rows.Where(r => r.State != RowState.ToDelete).Select(r => new ParamDef
            {
                Name = r.Name ?? "", IsShared = r.IsShared, Guid = r.Guid, DataType = r.DataType ?? "", Group = r.Group ?? "",
                IsInstance = r.IsInstance, SharedGroup = r.IsShared ? "DocumentLink" : "", Description = r.Formula ?? "",
            });
            ParamTableExcel.Write(dlg.FileName, defs, _owner.Lookups);
            Status = $"Exported to {dlg.FileName} (Description column = formula).";
        }
        catch (Exception ex) { Fail("Export failed", ex); }
    }

    [RelayCommand]
    private void ImportExcel()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog(Owner) != true) return;
        try
        {
            var problems = new List<string>();
            int added = 0, updated = 0;
            foreach (var d in ParamTableExcel.Read(dlg.FileName, _owner.Lookups, problems))
            {
                var row = Rows.FirstOrDefault(r => string.Equals(r.Name, d.Name, StringComparison.OrdinalIgnoreCase));
                if (row is null)
                {
                    Track(new FamRow(RowState.ToCreate, new FamilyParamDef
                    {
                        Name = d.Name, IsShared = d.Guid.Length > 0, Guid = d.Guid, DataType = d.DataType, Group = d.Group, IsInstance = d.IsInstance, Formula = d.Description,
                    }));
                    added++;
                    continue;
                }
                row.Group = d.Group;
                row.IsInstance = d.IsInstance;
                row.Formula = d.Description;
                updated++;
            }
            Revalidate();
            Status = $"Excel: {added} new, {updated} updated" + (problems.Count > 0 ? $", {problems.Count} problems" : "");
            if (problems.Count > 0)
                ReportWindow.Open(Owner, "Excel import problems", problems.Select(p => new ReportRow(Path.GetFileName(dlg.FileName), "read", ReportResult.Warning, p)).ToList());
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    // ---------- Apply ----------

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var pending = Rows.Where(r => r.State is RowState.ToCreate or RowState.ToDuplicate or RowState.Modified or RowState.ToDelete).ToList();
        if (pending.Count == 0) { MessageBox.Show(Owner, Rows.Any(r => r.State == RowState.Error) ? "Nothing to apply – some rows have errors." : "Nothing to apply.", "DocumentLink"); return; }
        var deletes = pending.Count(r => r.State == RowState.ToDelete);
        if (deletes > 0 && MessageBox.Show(Owner, $"{deletes} parameters are deleted (with their formulas and associations). Continue?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var changes = pending.Select(r => r.ToChange()).ToList();
        var file = _owner.SharedFile;
        try
        {
            var report = await RevitTask.RunAsync(app => FamilyParams.Apply(app.Application, app.ActiveUIDocument.Document, changes, file));
            foreach (var r in Rows.Where(r => r.IsNew).ToList()) Rows.Remove(r);
            ReportWindow.Open(Owner, "Family parameters – Apply", report);
            await LoadAsync();
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
    }

    // ---------- Nested ----------

    partial void OnNestedChanged(NestedItem? value) => _ = LoadNestedAsync();

    private async Task LoadNestedAsync()
    {
        NestedRows.Clear();
        if (Nested is null) return;
        var id = Nested.Id;
        try
        {
            var ps = await RevitTask.RunAsync(app => FamilyParams.ReadNested(app.ActiveUIDocument.Document, id));
            if (Nested?.Id != id) return;
            foreach (var p in ps) NestedRows.Add(new NestedRow { Param = p, Host = p.AssociatedWith });
            NestedStatus = $"{Nested.Family} : {Nested.Type} · {Nested.Count} instances · {ps.Count} parameters can be associated";
        }
        catch (Exception ex) { Fail("Reading the nested family failed", ex); }
    }

    /// <summary>Fills the host name with the nested parameter's own name for the selected rows (created on Apply when missing).</summary>
    [RelayCommand]
    private void SameNameHost(System.Collections.IList? rows)
    {
        foreach (var r in (rows?.OfType<NestedRow>() ?? Enumerable.Empty<NestedRow>()).ToList()) r.Host = r.Name;
    }

    [RelayCommand]
    private async Task ApplyNestedAsync()
    {
        if (Nested is null) return;
        var items = NestedRows.Where(r => r.IsChanged).ToList();
        if (items.Count == 0) { MessageBox.Show(Owner, "Nothing changed. Type or pick a host parameter in the 'Associated with' column.", "DocumentLink"); return; }
        var hosts = new HashSet<string>(HostNames, StringComparer.Ordinal);
        var created = items.Where(i => i.Host.Trim().Length > 0 && !hosts.Contains(i.Host.Trim())).Select(i => i.Host.Trim()).Distinct().ToList();
        if (created.Count > 0 && MessageBox.Show(Owner, $"Create {created.Count} new host parameters ({string.Join(", ", created)}) and associate them?",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        var id = Nested.Id;
        var list = items.Select(i => (i.Name, i.Param.IsTypeParameter, i.Host.Trim(), !hosts.Contains(i.Host.Trim()), !i.Param.IsTypeParameter)).ToList();
        try
        {
            var report = await RevitTask.RunAsync(app => FamilyParams.Associate(app.ActiveUIDocument.Document, id, list));
            ReportWindow.Open(Owner, "Nested parameters – associate", report);
            await LoadAsync();
            await LoadNestedAsync();
        }
        catch (Exception ex) { Fail("Associate failed", ex); }
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner, $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
