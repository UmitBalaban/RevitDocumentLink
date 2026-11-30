using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

/// <summary>Align Views window (docs/suite/20 cl. 5).</summary>
public sealed partial class AlignViewModel : ObservableObject
{
    private List<ViewportItem> _all = new();
    public Func<Window?>? Owner { get; set; }

    public ObservableCollection<string> Sheets { get; } = new();
    public ObservableCollection<ViewportItem> ReferenceViewports { get; } = new();
    public ObservableCollection<Tick<ViewportItem>> Targets { get; } = new();
    public ICollectionView TargetsView { get; }

    [ObservableProperty] private string? _referenceSheet;
    [ObservableProperty] private ViewportItem? _reference;
    [ObservableProperty] private bool _byModel = true;
    [ObservableProperty] private bool _applyScopeBox;
    [ObservableProperty] private bool _similarOnly = true;
    [ObservableProperty] private bool _checkedOnly;
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _status = "";

    public AlignViewModel()
    {
        TargetsView = new ListCollectionView(Targets);
        TargetsView.GroupDescriptions.Add(new PropertyGroupDescription("Group"));
        TargetsView.Filter = o => o is Tick<ViewportItem> t && t.Item.Id != Reference?.Id && (!CheckedOnly || t.IsChecked) &&
            (!SimilarOnly || Reference is null || Similar(t.Item, Reference)) &&
            (Search.Length == 0 || t.Label.ContainsIgnoreCase(Search) || t.Group.ContainsIgnoreCase(Search));
    }

    /// <summary>Same view family (plan types count as one); scale must match except drafting views.</summary>
    private static bool Similar(ViewportItem a, ViewportItem r) => a.Family == r.Family && (a.Scale == 0 || r.Scale == 0 || a.Scale == r.Scale);

    partial void OnReferenceSheetChanged(string? value)
    {
        ReferenceViewports.Clear();
        foreach (var v in _all.Where(v => v.Sheet == value)) ReferenceViewports.Add(v);
        Reference = ReferenceViewports.FirstOrDefault();
    }

    partial void OnReferenceChanged(ViewportItem? value) { TargetsView.Refresh(); OnPropertyChanged(nameof(TargetCount)); }
    partial void OnSimilarOnlyChanged(bool value) => TargetsView.Refresh();
    partial void OnCheckedOnlyChanged(bool value) => TargetsView.Refresh();
    partial void OnSearchChanged(string value) => TargetsView.Refresh();
    public int TargetCount => Targets.Count(t => t.IsChecked && t.Item.Id != Reference?.Id);

    public async Task LoadAsync()
    {
        try
        {
            var (list, active) = await RevitTask.RunAsync(app =>
                (AlignService.ListViewports(app.ActiveUIDocument.Document), AlignService.ActiveReference(app.ActiveUIDocument)));
            _all = list;
            var ticked = Targets.Where(t => t.IsChecked).Select(t => t.Item.Id).ToHashSet();
            Targets.Clear();
            foreach (var v in list)
            {
                var t = new Tick<ViewportItem> { Item = v, Label = $"{v.View}  ({v.ViewType}{(v.Scale > 0 ? $", 1:{v.Scale}" : "")})", Group = v.Sheet, IsChecked = ticked.Contains(v.Id) };
                t.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Tick<ViewportItem>.IsChecked)) OnPropertyChanged(nameof(TargetCount)); };
                Targets.Add(t);
            }
            Sheets.Clear();
            foreach (var s in list.Select(v => v.Sheet).Distinct()) Sheets.Add(s);
            var keep = Reference?.Id;
            ReferenceSheet = list.FirstOrDefault(v => v.Id == (keep ?? active.ViewportId))?.Sheet ?? Sheets.FirstOrDefault();
            Reference = ReferenceViewports.FirstOrDefault(v => v.Id == (keep ?? active.ViewportId)) ?? Reference;
            Status = $"{list.Count} viewports on {Sheets.Count} sheets.";
        }
        catch (Exception ex) { Fail("Reading sheets failed", ex); }
    }

    [RelayCommand]
    private void CheckShown(string? on)
    {
        foreach (var t in TargetsView.Cast<Tick<ViewportItem>>()) t.IsChecked = on != "false";
    }

    [RelayCommand]
    private async Task AlignAsync()
    {
        if (Reference is null) { MessageBox.Show(Owner?.Invoke(), "Pick the reference sheet and viewport.", "DocumentLink"); return; }
        var ids = Targets.Where(t => t.IsChecked && t.Item.Id != Reference.Id).Select(t => t.Item.Id).ToList();
        if (ids.Count == 0) { MessageBox.Show(Owner?.Invoke(), "Tick the viewports to align.", "DocumentLink"); return; }
        var (refId, byModel, scope) = (Reference.Id, ByModel, ApplyScopeBox);
        try
        {
            var report = await RevitTask.RunAsync(app => AlignService.Align(app.ActiveUIDocument.Document, refId, ids, byModel, scope));
            Log.Info($"Align views: {ids.Count} targets, by model {byModel}");
            ReportWindow.Open(Owner?.Invoke(), "Align views", report);
        }
        catch (Exception ex) { Fail("Align failed", ex); }
        await LoadAsync();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner?.Invoke(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
