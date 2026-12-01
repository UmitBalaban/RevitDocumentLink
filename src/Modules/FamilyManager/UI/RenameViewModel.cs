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

namespace DocumentLink.FamilyManager.UI;

/// <summary>One type in the Rename table; the family name is shared by all types of a loadable family.</summary>
public sealed class FamilyRow : StagedRow
{
    public FamilyTypeInfo Info { get; }

    public FamilyRow(FamilyTypeInfo info) : base(RowState.Existing)
    {
        Info = info;
        Init(nameof(Family), info.FamilyName);
        Init(nameof(Type), info.TypeName);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public string? Family { get => Get<string>(); set { if (Info.CanRenameFamily) Set(value); } }
    public string? Type { get => Get<string>(); set => Set(value); }
    public string Kind => Info.Kind;
    public string Category => Info.Category;
    public int Count => Info.Count;
    public bool CanRenameFamily => Info.CanRenameFamily;
    public string StateGlyph => State switch { RowState.Modified => "✎", RowState.Error => "!", _ => "" };

    public string? Field(string f) => f switch
    {
        "Category" => Category, "Family" => Family, "Type" => Type, "Kind" => Kind, "Count" => Count.ToString(), _ => null,
    };
    public static readonly string[] Fields = { "Category", "Family", "Type", "Kind", "Count" };

    public FamilyRename ToRename() => new()
    {
        TypeId = Info.TypeId,
        NewTypeName = Type != Info.TypeName ? Type : null,
        FamilyId = Info.FamilyId,
        NewFamilyName = Info.CanRenameFamily && Family != Info.FamilyName ? Family : null,
    };
}

/// <summary>A category in the side panel with its type count.</summary>
public sealed partial class CategoryNode : ObservableObject
{
    public required string Label { get; init; }
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>A kind (loadable, system, model group, assembly) in the side panel.</summary>
public sealed partial class KindNode : ObservableObject
{
    public required string Label { get; init; }
    [ObservableProperty] private bool _isChecked = true;
}

/// <summary>Rename tab of the Families window (docs/suite/40 cl. 1).</summary>
public sealed partial class RenameViewModel : ObservableObject
{
    public const string TargetType = "Type names", TargetFamily = "Family names";
    private List<FamilyRow> _selected = new();
    private NameRecipe? _lastRecipe;
    private bool _syncing;

    public ObservableCollection<FamilyRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<CategoryNode> Categories { get; } = new();
    public ObservableCollection<KindNode> Kinds { get; } = new(TypeKind.All.Select(k => new KindNode { Label = k }));
    public string[] Targets { get; } = { TargetType, TargetFamily };
    public string[] Scopes { get; } = { "Whole model", "Active view", "Selection" };

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _target = TargetType;
    [ObservableProperty] private string _scope = "Whole model";
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isBusy;

    public Func<Window?>? Owner { get; set; }

    public RenameViewModel()
    {
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is FamilyRow r && Kinds.Any(k => k.IsChecked && k.Label == r.Kind)
            && (!Categories.Any(c => c.IsChecked) || Categories.Any(c => c.IsChecked && c.Label == r.Category))
            && (Search.Length == 0 || (r.Family ?? "").ContainsIgnoreCase(Search) || (r.Type ?? "").ContainsIgnoreCase(Search) || r.Category.ContainsIgnoreCase(Search));
        foreach (var k in Kinds) k.PropertyChanged += (_, _) => RowsView.Refresh();
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnScopeChanged(string value) => _ = LoadAsync();

    public int PendingCount => Rows.Count(r => r.State == RowState.Modified);
    public void SetSelection(IEnumerable<FamilyRow> rows) => _selected = rows.ToList();
    private List<FamilyRow> SelectedOrShown => _selected.Count > 0 ? _selected : RowsView.Cast<FamilyRow>().ToList();
    private ElementScope ScopeValue => Scope switch { "Active view" => ElementScope.ActiveView, "Selection" => ElementScope.Selection, _ => ElementScope.WholeModel };

    [RelayCommand]
    public async Task LoadAsync()
    {
        IsBusy = true;
        Status = "Reading families and types…";
        var scope = ScopeValue;
        try
        {
            var types = await RevitTask.RunAsync(app => FamilyService.ReadTypes(app.ActiveUIDocument, scope));
            Load(types);
            Status = $"{types.Count} types · {types.Select(t => t.FamilyName).Distinct().Count()} families · {types.Sum(t => t.Count)} instances in scope";
        }
        catch (Exception ex) { Fail("Reading families failed", ex); }
        finally { IsBusy = false; }
    }

    /// <summary>Fills the table (also used by tests).</summary>
    public void Load(IEnumerable<FamilyTypeInfo> types)
    {
        var keep = Categories.Where(c => c.IsChecked).Select(c => c.Label).ToHashSet();
        Rows.Clear();
        foreach (var t in types)
        {
            var r = new FamilyRow(t);
            r.PropertyChanged += (_, e) => OnRowChanged(r, e.PropertyName);
            Rows.Add(r);
        }
        Categories.Clear();
        foreach (var g in Rows.GroupBy(r => r.Category).OrderBy(g => g.Key))
        {
            var n = new CategoryNode { Label = g.Key, Count = g.Count(), IsChecked = keep.Contains(g.Key) };
            n.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(CategoryNode.IsChecked)) RowsView.Refresh(); };
            Categories.Add(n);
        }
        Revalidate();
    }

    private void OnRowChanged(FamilyRow r, string? property)
    {
        if (property == nameof(FamilyRow.Family) && !_syncing)
        {
            // A family name belongs to every type of the family.
            _syncing = true;
            try { foreach (var other in Rows.Where(x => x != r && x.Info.FamilyId == r.Info.FamilyId && x.Info.FamilyId > 0)) other.Family = r.Family; }
            finally { _syncing = false; }
        }
        if (property is nameof(FamilyRow.Family) or nameof(FamilyRow.Type)) Revalidate();
        if (property == nameof(FamilyRow.State)) OnPropertyChanged(nameof(PendingCount));
    }

    /// <summary>Names: no forbidden characters; type names unique in their family; family names unique among loadable families.</summary>
    private void Revalidate()
    {
        if (_syncing) return;
        var typeDupes = Rows.GroupBy(r => r.Info.FamilyId > 0 ? $"f{r.Info.FamilyId}" : $"c{r.Info.CategoryId}|{r.Info.FamilyName}")
            .SelectMany(g => g.GroupBy(r => r.Type ?? "", StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).SelectMany(x => x)).ToHashSet();
        var families = Rows.Where(r => r.Info.FamilyId > 0).GroupBy(r => r.Info.FamilyId).Select(g => g.First()).ToList();
        var famDupes = families.GroupBy(r => r.Family ?? "", StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).SelectMany(g => g.Select(r => r.Info.FamilyId)).ToHashSet();
        foreach (var r in Rows)
        {
            if (!r.IsModified) { r.Error = ""; continue; }
            var e = NameRules.Check(r.Type);
            if (e.Length == 0 && typeDupes.Contains(r)) e = "type name used twice in this family";
            if (e.Length == 0 && r.CanRenameFamily) e = NameRules.Check(r.Family);
            if (e.Length == 0 && famDupes.Contains(r.Info.FamilyId)) e = "family name used by another family";
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    private bool FamilyTarget => Target == TargetFamily;

    [RelayCommand]
    private void Rename()
    {
        var rows = SelectedOrShown.Where(r => !FamilyTarget || r.CanRenameFamily).ToList();
        if (FamilyTarget) rows = rows.GroupBy(r => r.Info.FamilyId).Select(g => g.First()).ToList();
        if (rows.Count == 0) { Status = FamilyTarget ? "Only loadable families can be renamed." : "Nothing to rename."; return; }
        var rule = RenameDialog.Ask(Owner?.Invoke(), $"Rename {rows.Count} {(FamilyTarget ? "families" : "types")}", rows.Select(r => (FamilyTarget ? r.Family : r.Type) ?? "").ToList());
        if (rule is null) return;
        try
        {
            foreach (var r in rows)
                if (FamilyTarget) r.Family = rule.Apply(r.Family ?? ""); else r.Type = rule.Apply(r.Type ?? "");
        }
        catch (ArgumentException ex) { Fail("The search pattern is not valid", ex); }
    }

    [RelayCommand]
    private void BuildNames()
    {
        var rows = SelectedOrShown.Where(r => !FamilyTarget || r.CanRenameFamily).ToList();
        if (FamilyTarget) rows = rows.GroupBy(r => r.Info.FamilyId).Select(g => g.First()).ToList();
        if (rows.Count == 0) return;
        var recipe = NameBuilderDialog.Ask(Owner?.Invoke(), $"Build {(FamilyTarget ? "family" : "type")} names for {rows.Count} rows (in table order)", FamilyRow.Fields, rows.Count,
            i => f => rows[i].Field(f), _lastRecipe);
        if (recipe is null) return;
        _lastRecipe = recipe;
        var names = rows.Select((r, i) => recipe.Build(r.Field, i)).ToList();
        for (var i = 0; i < rows.Count; i++) if (FamilyTarget) rows[i].Family = names[i]; else rows[i].Type = names[i];
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) r.RevertEdits();
        Revalidate();
    }

    // ---------- Excel / CSV / select ----------

    public const string ExcelSheet = "Families";
    private const string HId = "Type Id", HKind = "Kind", HCat = "Category", HFam = "Family", HType = "Type", HCount = "Instances";

    public (List<Core.Excel.GridColumn> Columns, List<string[]> Rows) ExcelTable() =>
        (new List<Core.Excel.GridColumn>
        {
            new(HId, ReadOnly: true, Width: 11), new(HKind, ReadOnly: true, Width: 16), new(HCat, ReadOnly: true, Width: 22),
            new(HFam, Width: 36), new(HType, Width: 36), new(HCount, ReadOnly: true, Width: 10),
        },
        RowsView.Cast<FamilyRow>().Select(r => new[] { r.Info.TypeId.ToString(), r.Kind, r.Category, r.Family ?? "", r.Type ?? "", r.Count.ToString() }).ToList());

    /// <summary>Stages family / type names from the workbook (by Type Id). Family names of system types can't change (warning).</summary>
    public List<ReportRow> ImportExcelRows(IEnumerable<Dictionary<string, string>> rows)
    {
        var report = new List<ReportRow>();
        int read = 0, changed = 0;
        foreach (var x in rows)
        {
            read++;
            string Get(string h) => x.TryGetValue(h, out var v) ? v : "";
            var r = long.TryParse(Get(HId), out var id) ? Rows.FirstOrDefault(v => v.Info.TypeId == id) : null;
            if (r is null) { report.Add(new ReportRow(Get(HType), "import", ReportResult.Error, $"no type with Type Id '{Get(HId)}' – row skipped")); continue; }
            var before = r.IsModified;
            if (Get(HType).Length > 0) r.Type = Get(HType);
            var fam = Get(HFam);
            if (fam.Length > 0 && fam != r.Family)
            {
                if (r.CanRenameFamily) r.Family = fam;
                else report.Add(new ReportRow(r.Type ?? "", HFam, ReportResult.Warning, $"{r.Kind}: the family name can't be changed – skipped"));
            }
            if (r.IsModified && !before) changed++;
        }
        Revalidate();
        report.Add(new ReportRow("Import", "staged", ReportResult.Ok, $"{read} rows read, {changed} types changed – check the table, then Apply"));
        return report;
    }

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Families.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var (cols, rows) = ExcelTable();
            Core.Excel.GridExcel.Write(dlg.FileName, ExcelSheet, cols, rows);
            Status = $"Exported {rows.Count} types to {System.IO.Path.GetFileName(dlg.FileName)}. Edit Family / Type, then Import.";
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
            ReportWindow.Open(Owner?.Invoke(), "Families – Excel import", report);
            Status = report.Last().Message;
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    /// <summary>Element ids of the instances of the selected (or shown) types, one per line (FamilyReviser "Element IDs to CSV").</summary>
    [RelayCommand]
    private async Task ExportIdsAsync()
    {
        var typeIds = SelectedOrShown.Select(r => r.Info.TypeId).ToList();
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "CSV (*.csv)|*.csv", FileName = "Element Ids.csv" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var ids = await RevitTask.RunAsync(app => FamilyService.InstancesOf(app.ActiveUIDocument.Document, typeIds));
            System.IO.File.WriteAllLines(dlg.FileName, new[] { "Element Id" }.Concat(ids.Select(i => i.ToString())));
            Status = $"{ids.Count} element ids written to {System.IO.Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex) { Fail("Writing ids failed", ex); }
    }

    [RelayCommand]
    private async Task SelectInstancesAsync()
    {
        var typeIds = SelectedOrShown.Select(r => r.Info.TypeId).ToList();
        try
        {
            var n = await RevitTask.RunAsync(app =>
            {
                var ids = FamilyService.InstancesOf(app.ActiveUIDocument.Document, typeIds).Select(i => i.ToElementId()).ToList();
                app.ActiveUIDocument.Selection.SetElementIds(ids);
                return ids.Count;
            });
            Status = $"{n} instances selected in Revit.";
        }
        catch (Exception ex) { Fail("Selecting failed", ex); }
    }

    // ---------- Apply ----------

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var pending = Rows.Where(r => r.State == RowState.Modified).ToList();
        if (pending.Count == 0)
        {
            MessageBox.Show(Owner?.Invoke(), Rows.Any(r => r.State == RowState.Error) ? "Nothing to apply – some rows have errors (see the ! column)." : "Nothing to apply.", "DocumentLink");
            return;
        }
        var renames = pending.Select(r => r.ToRename()).ToList();
        IsBusy = true;
        Status = $"Renaming {renames.Count} types…";
        try
        {
            var report = await RevitTask.RunAsync(app => FamilyService.Rename(app.ActiveUIDocument.Document, renames));
            Log.Info($"Families rename: {renames.Count} rows; {report.LastOrDefault()?.Message}");
            ReportWindow.Open(Owner?.Invoke(), "Families – Rename", report);
        }
        catch (Exception ex) { Fail("Rename failed", ex); }
        finally { IsBusy = false; }
        await LoadAsync();
    }

    // ---------- Profile ----------

    public void CaptureProfile(ModuleProfile p)
    {
        if (_lastRecipe is not null) p.Recipes["Rename.Name"] = _lastRecipe;
        p.Lists["Rename.Kinds"] = Kinds.Where(k => k.IsChecked).Select(k => k.Label).ToList();
        p.Values["Rename.Target"] = Target;
        p.Values["Rename.Scope"] = Scope;
    }

    public void ApplyProfile(ModuleProfile p)
    {
        _lastRecipe = p.Recipe("Rename.Name") ?? _lastRecipe;
        if (p.Lists.ContainsKey("Rename.Kinds")) foreach (var k in Kinds) k.IsChecked = p.List("Rename.Kinds").Contains(k.Label);
        if (Targets.Contains(p.Get("Rename.Target"))) Target = p.Get("Rename.Target");
        if (Scopes.Contains(p.Get("Rename.Scope"))) Scope = p.Get("Rename.Scope");
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
