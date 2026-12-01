using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI.Selection;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ParamManager.UI;

/// <summary>A parameter of the source family, with its name in the destination families.</summary>
public sealed partial class TransferParamRow : ObservableObject
{
    public required FamilyParamDef Def { get; init; }
    [ObservableProperty] private bool _isChecked;
    [ObservableProperty] private string _targetName = "";
    public string Name => Def.Name;
    public string Kind => (Def.IsShared ? "Shared" : "Family") + (Def.IsInstance ? " · instance" : " · type");
    public bool CanRename => !Def.IsShared;
    public string Formula => Def.Formula;
}

/// <summary>A destination family with a tick.</summary>
public sealed partial class FamilyNode : ObservableObject
{
    public required FamilyItem Item { get; set; }
    public string Name => Item.Name;
    public string Category => Item.Category;
    [ObservableProperty] private bool _isChecked;
}

/// <summary>Transfer tab (docs/suite/30 cl. 3): copy parameters of one family into many, with progress and cancel.</summary>
public sealed partial class TransferViewModel : ObservableObject
{
    private readonly ParamViewModel _owner;
    private CancellationTokenSource? _cts;

    public ObservableCollection<FamilyNode> Sources { get; } = new();
    public ICollectionView SourcesView { get; }
    public ObservableCollection<FamilyNode> Targets { get; } = new();
    public ICollectionView TargetsView { get; }
    public ObservableCollection<TransferParamRow> Params { get; } = new();

    [ObservableProperty] private FamilyNode? _source;
    [ObservableProperty] private string _sourceSearch = "";
    [ObservableProperty] private string _targetSearch = "";
    [ObservableProperty] private bool _targetsCheckedOnly;
    [ObservableProperty] private bool _copyFormulas = true;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private string _status = "Press Load families. Pick the source family, tick its parameters and the destination families.";

    public TransferViewModel(ParamViewModel owner)
    {
        _owner = owner;
        SourcesView = new ListCollectionView(Sources);
        SourcesView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FamilyNode.Category)));
        SourcesView.Filter = o => o is FamilyNode n && (SourceSearch.Length == 0 || n.Name.ContainsIgnoreCase(SourceSearch) || n.Category.ContainsIgnoreCase(SourceSearch));
        TargetsView = new ListCollectionView(Targets);
        TargetsView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(FamilyNode.Category)));
        TargetsView.Filter = o => o is FamilyNode n && (!TargetsCheckedOnly || n.IsChecked) && n.Item.Id != Source?.Item.Id &&
            (TargetSearch.Length == 0 || n.Name.ContainsIgnoreCase(TargetSearch) || n.Category.ContainsIgnoreCase(TargetSearch));
    }

    private Window? Owner => _owner.Owner?.Invoke();
    partial void OnSourceSearchChanged(string value) => SourcesView.Refresh();
    partial void OnTargetSearchChanged(string value) => TargetsView.Refresh();
    partial void OnTargetsCheckedOnlyChanged(bool value) => TargetsView.Refresh();

    // ---------- Families ----------

    [RelayCommand]
    public async Task LoadFamiliesAsync()
    {
        try
        {
            var list = await RevitTask.RunAsync(app => FamilyDocs.ListFamilies(app.ActiveUIDocument.Document));
            // Ids change when a family is loaded back, so ticks and the source are kept by name.
            var ticked = new HashSet<string>(Targets.Where(t => t.IsChecked).Select(t => t.Name));
            var sourceName = Source?.Name;
            Sources.Clear();
            Targets.Clear();
            foreach (var f in list)
            {
                Sources.Add(new FamilyNode { Item = f });
                var t = new FamilyNode { Item = f, IsChecked = ticked.Contains(f.Name) };
                t.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(FamilyNode.IsChecked)) OnPropertyChanged(nameof(TargetCount)); };
                Targets.Add(t);
            }
            if (sourceName is not null) { _keepParams = true; Source = Sources.FirstOrDefault(s => s.Name == sourceName); _keepParams = false; }
            OnPropertyChanged(nameof(TargetCount));
            Status = $"{list.Count} editable families in the project.";
        }
        catch (Exception ex) { Fail("Reading families failed", ex); }
    }

    private bool _keepParams;
    public int TargetCount => Targets.Count(t => t.IsChecked && t.Item.Id != Source?.Item.Id);

    partial void OnSourceChanged(FamilyNode? value)
    {
        TargetsView.Refresh();
        OnPropertyChanged(nameof(TargetCount));
        if (!_keepParams) _ = LoadParamsAsync();
    }

    private async Task LoadParamsAsync()
    {
        Params.Clear();
        if (Source is null) return;
        var id = Source.Item.Id;
        Status = $"Opening {Source.Name}…";
        try
        {
            var ps = await RevitTask.RunAsync(app => FamilyDocs.ReadParameters(app.ActiveUIDocument.Document, id));
            if (Source?.Item.Id != id) return;
            foreach (var p in ps) Params.Add(new TransferParamRow { Def = p, TargetName = p.TargetName });
            Status = $"{ps.Count} parameters in {Source.Name}.";
        }
        catch (Exception ex) { Fail("Reading the family failed", ex); }
    }

    /// <summary>Pick an element in the model; its family becomes the source.</summary>
    [RelayCommand]
    private async Task PickSourceAsync()
    {
        try
        {
            var name = await RevitTask.RunAsync(app =>
            {
                var uidoc = app.ActiveUIDocument;
                var r = uidoc.Selection.PickObject(ObjectType.Element, new FamilyInstanceFilter(), "Pick an element of the source family");
                return (uidoc.Document.GetElement(r) as FamilyInstance)?.Symbol?.Family?.Name;
            });
            var hit = Sources.FirstOrDefault(s => s.Name == name);
            if (hit is not null) Source = hit;
        }
        catch (Autodesk.Revit.Exceptions.OperationCanceledException) { /* Esc */ }
        catch (Exception ex) { Fail("Pick failed", ex); }
    }

    private sealed class FamilyInstanceFilter : ISelectionFilter
    {
        public bool AllowElement(Element elem) => elem is FamilyInstance;
        public bool AllowReference(Reference reference, XYZ position) => false;
    }

    // ---------- Params ----------

    [RelayCommand]
    private void RenameChecked()
    {
        var rows = Params.Where(p => p.IsChecked && p.CanRename).ToList();
        if (rows.Count == 0) { MessageBox.Show(Owner, "Tick family parameters to rename (shared parameters keep their name).", "DocumentLink"); return; }
        var rule = RenameDialog.Ask(Owner, $"Rename {rows.Count} copies", rows.Select(r => r.TargetName).ToList());
        if (rule is null) return;
        foreach (var r in rows) r.TargetName = rule.Apply(r.TargetName);
    }

    /// <summary>Right-click on a family list: "select" or "isolate" the instances (source = selected source, targets = ticked ones).</summary>
    [RelayCommand]
    private async Task FamilyInstancesAsync(string? what)
    {
        var parts = (what ?? "").Split(':');
        var ids = parts.Length > 1 && parts[1] == "source"
            ? (Source is null ? new List<long>() : new List<long> { Source.Item.Id })
            : Targets.Where(t => t.IsChecked).Select(t => t.Item.Id).ToList();
        if (ids.Count == 0) { Status = "Pick the source family or tick destination families first."; return; }
        var isolate = parts[0] == "isolate";
        try
        {
            var n = await RevitTask.RunAsync(app =>
            {
                var elements = FamilyService.InstancesOfFamilies(app.ActiveUIDocument.Document, ids);
                return isolate ? ViewTools.Isolate(app, elements) : ElementSource.SelectInRevit(app, elements);
            });
            Status = isolate ? $"{n} instances isolated in the active view." : $"{n} instances selected in Revit.";
        }
        catch (Exception ex) { Fail(isolate ? "Isolating failed" : "Selecting failed", ex); }
    }

    [RelayCommand]
    private void RevertNames()
    {
        foreach (var r in Params) r.TargetName = r.Name;
    }

    // ---------- Transfer ----------

    [RelayCommand]
    private async Task TransferAsync()
    {
        var ps = Params.Where(p => p.IsChecked).Select(p =>
        {
            var d = p.Def;
            return new FamilyParamDef
            {
                Name = d.Name, TargetName = d.IsShared ? d.Name : (p.TargetName.Trim().Length == 0 ? d.Name : p.TargetName.Trim()),
                IsShared = d.IsShared, Guid = d.Guid, DataType = d.DataType, Group = d.Group, IsInstance = d.IsInstance,
                Formula = d.Formula, IsReporting = d.IsReporting,
            };
        }).ToList();
        var targets = Targets.Where(t => t.IsChecked && t.Item.Id != Source?.Item.Id).Select(t => t.Item).ToList();
        if (ps.Count == 0 || targets.Count == 0)
        {
            MessageBox.Show(Owner, "Tick at least one parameter and one destination family.", "DocumentLink");
            return;
        }
        var bad = ps.Where(p => Core.Naming.NameRules.Check(p.TargetName).Length > 0).Select(p => p.TargetName).ToList();
        if (bad.Count > 0) { MessageBox.Show(Owner, $"Invalid names: {string.Join(", ", bad)}", "DocumentLink"); return; }
        if (MessageBox.Show(Owner, $"Add {ps.Count} parameters to {targets.Count} families?\n\nEach family is opened, edited and loaded back " +
                "(values in the project are kept). Cancel stops after the current family; finished families stay loaded.",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;

        _cts = new CancellationTokenSource();
        IsRunning = true;
        var report = new List<ReportRow>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var copyFormulas = CopyFormulas;
        try
        {
            for (var i = 0; i < targets.Count; i++)
            {
                if (_cts.IsCancellationRequested)
                {
                    report.AddRange(targets.Skip(i).Select(t => new ReportRow(t.Name, "not processed", ReportResult.Warning, "cancelled")));
                    break;
                }
                var t = targets[i];
                Status = $"[{i + 1}/{targets.Count}] {t.Name}…";
                try
                {
                    // Ids change when a family is loaded back, so each family is looked up by name right before its turn.
                    report.AddRange(await RevitTask.RunAsync(app =>
                    {
                        var doc = app.ActiveUIDocument.Document;
                        var id = FamilyDocs.ListFamilies(doc).FirstOrDefault(f => f.Name == t.Name)?.Id ?? t.Id;
                        return FamilyDocs.Transfer(app.Application, doc, id, ps, copyFormulas);
                    }));
                }
                catch (Exception ex) { report.Add(new ReportRow(t.Name, "failed", ReportResult.Error, ex.Message)); }
            }
        }
        finally
        {
            IsRunning = false;
            _cts = null;
        }
        var loaded = report.Count(r => r.Action == "loaded");
        Status = $"{loaded} of {targets.Count} families updated in {watch.Elapsed.TotalSeconds:0} s.";
        Log.Info($"Transfer: {ps.Count} parameters, {loaded}/{targets.Count} families, {watch.ElapsedMilliseconds} ms");
        ReportWindow.Open(Owner, "Transfer parameters", report);
        await LoadFamiliesAsync();
    }

    [RelayCommand]
    private void Cancel()
    {
        _cts?.Cancel();
        Status = "Stopping after the current family…";
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner, $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
