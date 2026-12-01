using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Families;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.FamilyManager.UI;

/// <summary>A type with its instances' workset and the staged target workset.</summary>
public sealed partial class WorksetRow : ObservableObject
{
    public WorksetRowInfo Info { get; }
    public WorksetRow(WorksetRowInfo info, string current) { Info = info; Current = current; }
    public string Category => Info.Category;
    public string Family => Info.FamilyName;
    public string Type => Info.TypeName;
    public int Count => Info.Count;
    public string Current { get; }
    /// <summary>Target workset id as text; "" = keep.</summary>
    [ObservableProperty] private string _target = "";
    /// <summary>Which rule set the target ("rule 2"), or "" when set by hand.</summary>
    [ObservableProperty] private string _byRule = "";
    public bool IsChanged => Target.Length > 0 && Target != Info.WorksetId.ToString();
    partial void OnTargetChanged(string value) => OnPropertyChanged(nameof(IsChanged));
}

/// <summary>A rule in the editable rule list (categories as "Walls, Doors").</summary>
public sealed partial class RuleRow : ObservableObject
{
    [ObservableProperty] private string _categories = "";
    [ObservableProperty] private string _field = WorksetRule.TypeField;
    [ObservableProperty] private string _op = RuleOp.Contains;
    [ObservableProperty] private string _value = "";
    [ObservableProperty] private string _workset = "";
    [ObservableProperty] private string _hits = "";

    public WorksetRule ToRule() => new()
    {
        Categories = Categories.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries).Select(c => c.Trim()).Where(c => c.Length > 0).ToList(),
        Field = Field.Trim(), Op = Op, Value = Value, Workset = Workset,
    };

    public static RuleRow From(WorksetRule r) => new() { Categories = string.Join(", ", r.Categories), Field = r.Field, Op = r.Op, Value = r.Value, Workset = r.Workset };
}

/// <summary>Worksets tab (docs/suite/40 cl. 2): rules top-down (first match wins), preview, apply in one Undo.</summary>
public sealed partial class WorksetsViewModel : ObservableObject
{
    private const string Keep = "";
    private List<WorksetRow> _selected = new();

    public ObservableCollection<WorksetRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<LabeledId> Worksets { get; } = new();
    /// <summary>Targets for the table: &lt;keep&gt; + worksets.</summary>
    public ObservableCollection<LabeledId> Targets { get; } = new();
    public ObservableCollection<string> WorksetNames { get; } = new();
    public ObservableCollection<RuleRow> Rules { get; } = new();
    public ObservableCollection<string> Categories { get; } = new();
    public string[] Fields { get; } = { WorksetRule.FamilyField, WorksetRule.TypeField, "Mark", "Comments" };
    public string[] Ops => RuleOp.All;
    public string[] Scopes { get; } = { "Whole model", "Active view", "Selection" };

    [ObservableProperty] private RuleRow? _selectedRule;
    [ObservableProperty] private string _scope = "Whole model";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _categoryFilter = "All categories";
    [ObservableProperty] private string _batchTarget = Keep;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isWorkshared = true;

    public Func<Window?>? Owner { get; set; }

    public WorksetsViewModel()
    {
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is WorksetRow r && (CategoryFilter == "All categories" || r.Category == CategoryFilter)
            && (Search.Length == 0 || r.Family.ContainsIgnoreCase(Search) || r.Type.ContainsIgnoreCase(Search) || r.Category.ContainsIgnoreCase(Search));
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnCategoryFilterChanged(string value) => RowsView.Refresh();
    partial void OnScopeChanged(string value) => _ = LoadAsync();

    public int PendingCount => Rows.Count(r => r.IsChanged);
    public void SetSelection(IEnumerable<WorksetRow> rows) => _selected = rows.ToList();
    private ElementScope ScopeValue => Scope switch { "Active view" => ElementScope.ActiveView, "Selection" => ElementScope.Selection, _ => ElementScope.WholeModel };

    [RelayCommand]
    public async Task LoadAsync()
    {
        var scope = ScopeValue;
        Status = "Reading worksets…";
        try
        {
            var (shared, worksets, rows) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (doc.IsWorkshared, doc.IsWorkshared ? WorksetService.Worksets(doc) : new List<LabeledId>(), WorksetService.ReadRows(app.ActiveUIDocument, scope));
            });
            Load(shared, worksets, rows);
            Status = shared ? $"{rows.Count} types · {rows.Sum(r => r.Count)} elements · {worksets.Count} user worksets" : "This model is not workshared – there are no worksets to assign.";
        }
        catch (Exception ex) { Fail("Reading worksets failed", ex); }
    }

    /// <summary>Fills the tab (also used by tests).</summary>
    public void Load(bool workshared, IReadOnlyList<LabeledId> worksets, IReadOnlyList<WorksetRowInfo> rows)
    {
        IsWorkshared = workshared;
        Worksets.Clear();
        Targets.Clear();
        WorksetNames.Clear();
        Targets.Add(new LabeledId(Keep, "<keep>"));
        foreach (var w in worksets) { Worksets.Add(w); Targets.Add(w); WorksetNames.Add(w.Label); }
        Rows.Clear();
        foreach (var r in rows)
        {
            var row = new WorksetRow(r, r.WorksetId < 0 ? "<varies>" : worksets.FirstOrDefault(w => w.Id == r.WorksetId.ToString())?.Label ?? "");
            row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(WorksetRow.IsChanged)) OnPropertyChanged(nameof(PendingCount)); };
            Rows.Add(row);
        }
        var keep = CategoryFilter;
        Categories.Clear();
        Categories.Add("All categories");
        foreach (var c in rows.Select(r => r.Category).Distinct().OrderBy(c => c)) Categories.Add(c);
        CategoryFilter = Categories.Contains(keep) ? keep : "All categories";
        OnPropertyChanged(nameof(PendingCount));
    }

    // ---------- Rules ----------

    [RelayCommand]
    private void AddRule()
    {
        var r = new RuleRow { Categories = CategoryFilter == "All categories" ? "" : CategoryFilter, Workset = WorksetNames.FirstOrDefault() ?? "" };
        Rules.Add(r);
        SelectedRule = r;
    }

    [RelayCommand]
    private void RemoveRule() { if (SelectedRule is not null) Rules.Remove(SelectedRule); }

    [RelayCommand]
    private void MoveRule(string? direction)
    {
        if (SelectedRule is null) return;
        var i = Rules.IndexOf(SelectedRule);
        var j = direction == "up" ? i - 1 : i + 1;
        if (j >= 0 && j < Rules.Count) Rules.Move(i, j);
    }

    public WorksetRuleSet RuleSet() => new() { Rules = Rules.Select(r => r.ToRule()).ToList() };

    /// <summary>
    /// Evaluates the rules top-down on every row (first match wins) and stages the targets; rows no rule hits keep what they have.
    /// Each rule shows how many types / elements it hits.
    /// </summary>
    public void PreviewWith(Func<WorksetRow, string, string?> field)
    {
        var set = RuleSet();
        var unknown = set.Rules.Select(r => r.Workset).Where(w => !WorksetNames.Contains(w)).Distinct().ToList();
        var hits = new int[set.Rules.Count];
        var elements = new int[set.Rules.Count];
        foreach (var row in Rows)
        {
            var i = set.FirstMatch(row.Category, f => field(row, f));
            if (i < 0 || unknown.Contains(set.Rules[i].Workset)) { if (row.ByRule.Length > 0) { row.Target = Keep; row.ByRule = ""; } continue; }
            row.Target = Worksets.First(w => w.Label == set.Rules[i].Workset).Id;
            row.ByRule = $"rule {i + 1}";
            hits[i]++;
            elements[i] += row.Count;
        }
        for (var i = 0; i < Rules.Count; i++)
            Rules[i].Hits = unknown.Contains(set.Rules[i].Workset) ? $"no workset '{set.Rules[i].Workset}'" : $"{hits[i]} types · {elements[i]} elements";
        Status = $"Preview: {Rows.Count(r => r.ByRule.Length > 0)} types get a workset by rule, {PendingCount} change. Check the table, then Apply.";
    }

    [RelayCommand]
    private async Task PreviewAsync()
    {
        var fields = Rules.Select(r => r.Field.Trim()).Where(f => f.Length > 0).Distinct().ToList();
        var infos = Rows.Select(r => r.Info).ToList();
        try
        {
            var values = await RevitTask.RunAsync(app => WorksetService.FieldValues(app.ActiveUIDocument.Document, infos, fields));
            PreviewWith((row, f) => f == WorksetRule.FamilyField ? row.Family : f == WorksetRule.TypeField ? row.Type
                : values.TryGetValue(row.Info.TypeId, out var d) && d.TryGetValue(f, out var v) ? v : null);
        }
        catch (Exception ex) { Fail("Preview failed", ex); }
    }

    [RelayCommand]
    private void SaveRules()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Workset rules (*.json)|*.json", FileName = "Workset rules.json" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var set = RuleSet();
            set.Name = System.IO.Path.GetFileNameWithoutExtension(dlg.FileName);
            set.Save(dlg.FileName);
            Status = $"{set.Rules.Count} rules saved to {System.IO.Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex) { Fail("Saving rules failed", ex); }
    }

    [RelayCommand]
    private void OpenRules()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Workset rules (*.json)|*.json" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var set = WorksetRuleSet.Load(dlg.FileName);
            Rules.Clear();
            foreach (var r in set.Rules) Rules.Add(RuleRow.From(r));
            var missing = set.Rules.Select(r => r.Workset).Where(w => !WorksetNames.Contains(w)).Distinct().ToList();
            Status = $"{set.Rules.Count} rules opened" + (missing.Count > 0 ? $" – worksets not in this model: {string.Join(", ", missing)} (create them first)" : ".");
        }
        catch (Exception ex) { Fail("Opening rules failed", ex); }
    }

    // ---------- Manual targets, worksets ----------

    [RelayCommand]
    private void SetTarget()
    {
        var rows = _selected.Count > 0 ? _selected : RowsView.Cast<WorksetRow>().ToList();
        foreach (var r in rows) { r.Target = BatchTarget; r.ByRule = ""; }
    }

    [RelayCommand]
    private void ClearTargets()
    {
        foreach (var r in Rows) { r.Target = Keep; r.ByRule = ""; }
        foreach (var r in Rules) r.Hits = "";
    }

    [RelayCommand]
    private async Task NewWorksetAsync()
    {
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "New workset", "Name of the user workset:", "", "Create",
            s => s.Trim().Length == 0 ? "Enter a name." : WorksetNames.Contains(s.Trim()) ? "A workset with this name exists." : null);
        if (name is null) return;
        try
        {
            await RevitTask.RunAsync(app => WorksetService.Create(app.ActiveUIDocument.Document, name.Trim()));
            await LoadAsync();
            Status = $"Workset '{name.Trim()}' created.";
        }
        catch (Exception ex) { Fail("Creating the workset failed", ex); }
    }

    [RelayCommand]
    private async Task RenameWorksetAsync()
    {
        var ws = Worksets.FirstOrDefault(w => w.Id == BatchTarget);
        if (ws is null) { MessageBox.Show(Owner?.Invoke(), "Choose the workset in the list next to 'Set workset' first.", "DocumentLink"); return; }
        var name = ChoiceDialog.AskText(Owner?.Invoke(), "Rename workset", $"New name for '{ws.Label}':", ws.Label, "Rename",
            s => s.Trim().Length == 0 ? "Enter a name." : s.Trim() != ws.Label && WorksetNames.Contains(s.Trim()) ? "A workset with this name exists." : null);
        if (name is null || name.Trim() == ws.Label) return;
        try
        {
            var id = long.Parse(ws.Id);
            await RevitTask.RunAsync(app => WorksetService.Rename(app.ActiveUIDocument.Document, id, name.Trim()));
            foreach (var r in Rules.Where(r => r.Workset == ws.Label)) r.Workset = name.Trim();
            await LoadAsync();
        }
        catch (Exception ex) { Fail("Renaming the workset failed", ex); }
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        var moves = Rows.Where(r => r.IsChanged).Select(r => (r.Info, long.Parse(r.Target))).ToList();
        if (moves.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Nothing to apply – run Preview or set worksets first.", "DocumentLink"); return; }
        try
        {
            var report = await RevitTask.RunAsync(app => WorksetService.Apply(app.ActiveUIDocument.Document, moves));
            Log.Info($"Worksets: {moves.Count} types moved");
            ReportWindow.Open(Owner?.Invoke(), "Families – Worksets", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        await LoadAsync();
    }

    // ---------- Profile ----------

    public void CaptureProfile(ModuleProfile p)
    {
        p.Values["Worksets.Rules"] = JsonSerializer.Serialize(RuleSet());
        p.Values["Worksets.Scope"] = Scope;
    }

    public void ApplyProfile(ModuleProfile p)
    {
        if (p.Get("Worksets.Rules") is { Length: > 0 } json)
        {
            try
            {
                var set = JsonSerializer.Deserialize<WorksetRuleSet>(json);
                if (set is not null) { Rules.Clear(); foreach (var r in set.Rules) Rules.Add(RuleRow.From(r)); }
            }
            catch (JsonException) { /* old or broken profile value: keep the rules */ }
        }
        if (Scopes.Contains(p.Get("Worksets.Scope"))) Scope = p.Get("Worksets.Scope");
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
