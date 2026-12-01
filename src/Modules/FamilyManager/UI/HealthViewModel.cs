using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Text.Json;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Families;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.FamilyManager.UI;

/// <summary>A rule row in the Health rule panel.</summary>
public sealed partial class HealthRuleRow : ObservableObject
{
    public string Key { get; }
    public string Label { get; }
    public string Hint { get; }
    public bool HasValue => Hint.Length > 0;
    [ObservableProperty] private string _severity;
    [ObservableProperty] private string _value;

    public HealthRuleRow(string key, string label, string hint, HealthRule rule)
    {
        Key = key; Label = label; Hint = hint; _severity = rule.Severity; _value = rule.Value;
    }
}

public sealed partial class HealthRow : ObservableObject
{
    public HealthTypeInfo Info { get; }
    public HealthRow(HealthTypeInfo info) => Info = info;
    public string Category => Info.Category;
    public string Family => Info.FamilyName;
    public string Type => Info.TypeName;
    public int Instances => Info.Instances;
    [ObservableProperty] private string _status = HealthStatus.NotChecked;
    [ObservableProperty] private string _size = "";
    [ObservableProperty] private string _source = "";
    [ObservableProperty] private string _summary = "";
    public List<HealthMessage> Messages { get; set; } = new();
}

/// <summary>Health tab (docs/suite/40 cl. 5): read each family once, evaluate rules (re-evaluated live when rules change).</summary>
public sealed partial class HealthViewModel : ObservableObject
{
    private const string AllStatus = "All statuses";
    private readonly Dictionary<long, FamilyFacts> _facts = new();
    private CancellationTokenSource? _cts;
    private List<HealthRow> _selected = new();

    public ObservableCollection<HealthRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<HealthRuleRow> Rules { get; } = new();
    public ObservableCollection<string> Categories { get; } = new();
    public string[] Severities => Severity.All;
    public string[] Statuses { get; } = { AllStatus, HealthStatus.Error, HealthStatus.Warning, HealthStatus.Ok, HealthStatus.CouldNotCheck, "Not checked" };

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _categoryFilter = "All categories";
    [ObservableProperty] private string _statusFilter = AllStatus;
    [ObservableProperty] private string _status = "";
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _details = "Select a row to see its messages.";

    public Func<Window?>? Owner { get; set; }

    public HealthViewModel()
    {
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is HealthRow r && (CategoryFilter == "All categories" || r.Category == CategoryFilter)
            && (StatusFilter == AllStatus || r.Status == (StatusFilter == "Not checked" ? HealthStatus.NotChecked : StatusFilter))
            && (Search.Length == 0 || r.Family.ContainsIgnoreCase(Search) || r.Type.ContainsIgnoreCase(Search) || r.Summary.ContainsIgnoreCase(Search));
        SetRules(HealthRuleSet.Default());
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnCategoryFilterChanged(string value) => RowsView.Refresh();
    partial void OnStatusFilterChanged(string value) => RowsView.Refresh();

    public int CheckedFamilies => _facts.Count;

    private void SetRules(HealthRuleSet set)
    {
        Rules.Clear();
        foreach (var (key, label, hint) in HealthRuleSet.Catalog)
        {
            var row = new HealthRuleRow(key, label, hint, set.Get(key));
            row.PropertyChanged += (_, _) => Evaluate();
            Rules.Add(row);
        }
        Evaluate();
    }

    public HealthRuleRow Rule(string key) => Rules.First(r => r.Key == key);

    public HealthRuleSet RuleSet() => new() { Rules = Rules.Select(r => new HealthRule { Key = r.Key, Severity = r.Severity, Value = r.Value }).ToList() };

    public void SetSelection(IEnumerable<HealthRow> rows)
    {
        _selected = rows.ToList();
        var r = _selected.FirstOrDefault();
        Details = r is null ? "Select a row to see its messages."
            : r.Status == HealthStatus.NotChecked ? $"{r.Family} : {r.Type} – not checked yet (Run check)."
            : r.Messages.Count == 0 ? $"{r.Family} : {r.Type} – no problems found."
            : $"{r.Family} : {r.Type}\n" + string.Join("\n", r.Messages.Select(m => $"[{m.Severity}] {m.Text}"));
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        Status = "Reading families…";
        try
        {
            var types = await RevitTask.RunAsync(app => HealthService.ListTypes(app.ActiveUIDocument.Document));
            Load(types);
        }
        catch (Exception ex) { Fail("Reading families failed", ex); }
    }

    public void Load(IReadOnlyList<HealthTypeInfo> types)
    {
        _facts.Clear();
        Rows.Clear();
        foreach (var t in types) Rows.Add(new HealthRow(t));
        var keep = CategoryFilter;
        Categories.Clear();
        Categories.Add("All categories");
        foreach (var c in types.Select(t => t.Category).Distinct().OrderBy(c => c)) Categories.Add(c);
        CategoryFilter = Categories.Contains(keep) ? keep : "All categories";
        Evaluate();
        Status = $"{types.Select(t => t.FamilyId).Distinct().Count()} families · {types.Count} types. Run check opens each family once (shown rows only).";
    }

    /// <summary>Applies the rules to every family read so far (no Revit call).</summary>
    public void Evaluate()
    {
        var rules = RuleSet();
        foreach (var r in Rows)
        {
            if (!_facts.TryGetValue(r.Info.FamilyId, out var f))
            {
                if (r.Info.IsInPlace) f = new FamilyFacts { Name = r.Family, IsInPlace = true };
                else { r.Status = HealthStatus.NotChecked; r.Summary = ""; r.Messages = new(); continue; }
            }
            r.Messages = HealthEvaluator.Evaluate(f, r.Type, r.Instances, rules);
            r.Status = HealthEvaluator.Status(r.Messages, f.OpenError.Length > 0);
            r.Size = f.FileSize > 0 ? $"{f.FileSize / 1024.0:0} KB" : "";
            r.Source = f.IsInPlace ? "in-place" : f.StoredPath.Length == 0 ? "" : f.StoredPathExists ? f.StoredPath : "missing: " + f.StoredPath;
            r.Summary = r.Messages.Count switch { 0 => "", 1 => r.Messages[0].Text, _ => $"{r.Messages[0].Text} (+{r.Messages.Count - 1})" };
        }
        if (_selected.Count > 0) SetSelection(_selected);
        OnPropertyChanged(nameof(CheckedFamilies));
    }

    [RelayCommand]
    private async Task RunAsync()
    {
        var families = RowsView.Cast<HealthRow>().Where(r => !r.Info.IsInPlace).GroupBy(r => r.Info.FamilyId).Select(g => g.First().Info).ToList();
        if (families.Count == 0) { MessageBox.Show(Owner?.Invoke(), "No families shown – clear the filters.", "DocumentLink"); return; }
        _cts = new CancellationTokenSource();
        IsRunning = true;
        var temp = Path.Combine(Path.GetTempPath(), "DocumentLink", "health");
        var watch = Stopwatch.StartNew();
        var done = 0;
        try
        {
            foreach (var f in families)
            {
                if (_cts.IsCancellationRequested) break;
                Status = $"[{done + 1}/{families.Count}] {f.FamilyName}…";
                var id = f.FamilyId;
                try { _facts[id] = await RevitTask.RunAsync(app => HealthService.Read(app.ActiveUIDocument.Document, id, temp)); }
                catch (Exception ex) { _facts[id] = new FamilyFacts { Name = f.FamilyName, OpenError = ex.Message }; }
                done++;
                if (done % 5 == 0) Evaluate();
            }
        }
        finally
        {
            IsRunning = false;
            _cts = null;
        }
        Evaluate();
        var shown = Rows.Where(r => r.Status != HealthStatus.NotChecked).ToList();
        Status = $"{done} of {families.Count} families checked in {watch.Elapsed.TotalSeconds:0} s · " +
                 $"{shown.Count(r => r.Status == HealthStatus.Error)} errors, {shown.Count(r => r.Status == HealthStatus.Warning)} warnings, " +
                 $"{shown.Count(r => r.Status == HealthStatus.Ok)} OK (types).";
        Log.Info($"Health: {done}/{families.Count} families, {watch.ElapsedMilliseconds} ms");
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        Status = "Stopping after the current family – results so far are kept…";
    }

    [RelayCommand]
    private void ResetRules() => SetRules(HealthRuleSet.Default());

    [RelayCommand]
    private async Task SelectInstancesAsync()
    {
        var typeIds = (_selected.Count > 0 ? _selected : RowsView.Cast<HealthRow>().ToList()).Select(r => r.Info.TypeId).ToList();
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

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Family health.xlsx" };
        if (dlg.ShowDialog(Owner?.Invoke()) != true) return;
        try
        {
            var cols = new[] { "Category", "Family", "Type", "Instances", "Status", "Size", "Source file", "Messages" }
                .Select(h => new GridColumn(h, ReadOnly: true, Width: h == "Messages" ? 80 : 22)).ToList();
            var rows = RowsView.Cast<HealthRow>().Select(r => (IReadOnlyList<string>)new[]
            {
                r.Category, r.Family, r.Type, r.Instances.ToString(), r.Status, r.Size, r.Source,
                string.Join("\n", r.Messages.Select(m => $"[{m.Severity}] {m.Text}")),
            });
            GridExcel.Write(dlg.FileName, "Health", cols, rows);
            Status = $"Written to {Path.GetFileName(dlg.FileName)}.";
        }
        catch (Exception ex) { Fail("Writing the workbook failed", ex); }
    }

    public void CaptureProfile(ModuleProfile p) => p.Values["Health.Rules"] = RuleSet().ToJson();

    public void ApplyProfile(ModuleProfile p)
    {
        if (p.Get("Health.Rules") is not { Length: > 0 } json) return;
        try { SetRules(HealthRuleSet.FromJson(json)); }
        catch (JsonException) { /* broken profile value: keep the rules */ }
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
