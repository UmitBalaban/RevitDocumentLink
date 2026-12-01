using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Sheets;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

/// <summary>A sheet row of the Views on Sheets tab.</summary>
public sealed partial class SheetViewRow : ObservableObject
{
    public SheetAssignment Sheet { get; }
    public SheetViewRow(SheetAssignment sheet) => Sheet = sheet;
    public string Number => Sheet.Number;
    public string Name => Sheet.Name;
    [ObservableProperty] private string _viewsText = "";
    [ObservableProperty] private string _pending = "";
    [ObservableProperty] private string _error = "";
    [ObservableProperty] private bool _isChanged;
}

/// <summary>A view of the selected sheet in the side list: on the sheet, staged to add (+) or to remove (−).</summary>
public sealed record SheetViewItem(PlaceableView View, string State)
{
    public string Text => $"{State}{(State.Length > 0 ? " " : "")}{View.Label}";
}

/// <summary>Views on Sheets tab (docs/suite/10 cl. 2).</summary>
public sealed partial class SheetViewsViewModel : ObservableObject
{
    private Dictionary<long, PlaceableView> _views = new();
    private List<SheetViewRow> _selected = new();
    private readonly Func<Window?> _owner;

    public ObservableCollection<SheetViewRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<SheetViewItem> SelectedViews { get; } = new();
    public ObservableCollection<LabeledId> LayoutSheets { get; } = new();

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private bool _emptyOnly;
    [ObservableProperty] private string _layoutSheet = "-1";
    [ObservableProperty] private bool _duplicateIfPlaced;
    /// <summary>Sheet set filter; the names and members come from the Sheets tab (its sets and Revit print sets).</summary>
    [ObservableProperty] private string _setFilter = SheetsViewModel.AnySet;
    public IEnumerable<string> SetNames => SetSource?.Invoke().Names ?? new[] { SheetsViewModel.AnySet };
    public Func<(IEnumerable<string> Names, Func<string, long, bool> InSet)>? SetSource { get; set; }
    partial void OnSetFilterChanged(string value) { if (string.IsNullOrEmpty(value)) SetFilter = SheetsViewModel.AnySet; else RowsView.Refresh(); }
    public void RefreshSets() => OnPropertyChanged(nameof(SetNames));

    [ObservableProperty] private string _status = "";

    public SheetViewsViewModel(Func<Window?> owner)
    {
        _owner = owner;
        RowsView = new ListCollectionView(Rows)
        {
            Filter = o => o is SheetViewRow r && (!EmptyOnly || r.Sheet.Views.Count == 0) &&
                (SetFilter == SheetsViewModel.AnySet || SetSource is null || SetSource().InSet(SetFilter, r.Sheet.SheetId)) &&
                (Search.Length == 0 || r.Number.ContainsIgnoreCase(Search) || r.Name.ContainsIgnoreCase(Search) || r.ViewsText.ContainsIgnoreCase(Search)),
        };
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnEmptyOnlyChanged(bool value) => RowsView.Refresh();
    partial void OnDuplicateIfPlacedChanged(bool value) => Revalidate();

    public int PendingCount => Rows.Count(r => r.Sheet.IsChanged);

    public void SetSelection(IEnumerable<SheetViewRow> rows)
    {
        _selected = rows.ToList();
        RefreshSelectedViews();
    }

    private void RefreshSelectedViews()
    {
        SelectedViews.Clear();
        var r = _selected.FirstOrDefault();
        if (r is null) return;
        foreach (var id in r.Sheet.Views.Where(_views.ContainsKey)) SelectedViews.Add(new SheetViewItem(_views[id], r.Sheet.Original.Contains(id) ? "" : "+"));
        foreach (var id in r.Sheet.Removed.Where(_views.ContainsKey)) SelectedViews.Add(new SheetViewItem(_views[id], "−"));
    }

    [RelayCommand]
    public async Task LoadAsync()
    {
        Status = "Reading sheets and views…";
        try
        {
            var (views, sheets) = await RevitTask.RunAsync(app => SheetViewsService.Read(app.ActiveUIDocument.Document));
            _views = views.ToDictionary(v => v.Id);
            Rows.Clear();
            foreach (var s in sheets) Rows.Add(new SheetViewRow(s));
            var keep = LayoutSheet;
            LayoutSheets.Clear();
            LayoutSheets.Add(new LabeledId("-1", "<None – title block centre, then a grid>"));
            foreach (var s in sheets.Where(s => s.Original.Count > 0)) LayoutSheets.Add(new LabeledId(s.SheetId.ToString(), $"{s.Number} - {s.Name}"));
            LayoutSheet = LayoutSheets.Any(l => l.Id == keep) ? keep : "-1";
            Revalidate();
            Status = $"{sheets.Count} sheets · {sheets.Sum(s => s.Original.Count)} placed views · {views.Count} placeable views";
        }
        catch (Exception ex) { Fail("Reading views on sheets failed", ex); }
    }

    /// <summary>Texts, pending counts and conflicts (a normal view on two sheets) for all rows.</summary>
    private void Revalidate()
    {
        var conflicts = Assignments.Conflicts(Rows.Select(r => r.Sheet), _views, DuplicateIfPlaced);
        foreach (var r in Rows)
        {
            r.ViewsText = Assignments.Cell(r.Sheet.Views, _views);
            int add = r.Sheet.Added.Count(), remove = r.Sheet.Removed.Count();
            r.Pending = (add > 0 ? $"+{add} " : "") + (remove > 0 ? $"−{remove}" : "");
            r.Error = conflicts.TryGetValue(r.Sheet.SheetId, out var e) ? e : "";
            r.IsChanged = r.Sheet.IsChanged;
        }
        OnPropertyChanged(nameof(PendingCount));
        RefreshSelectedViews();
    }

    /// <summary>View id → sheet numbers it is on in the staged state.</summary>
    private Dictionary<long, List<string>> PlacedOn()
    {
        var d = new Dictionary<long, List<string>>();
        foreach (var r in Rows)
            foreach (var v in r.Sheet.Views) { if (!d.TryGetValue(v, out var l)) d[v] = l = new List<string>(); l.Add(r.Number); }
        return d;
    }

    [RelayCommand]
    private void AddViews()
    {
        if (_selected.Count == 0) { MessageBox.Show(_owner(), "Select the sheet(s) to add views to.", "DocumentLink"); return; }
        var ids = ViewPickerDialog.Ask(_owner(), _selected.Count == 1 ? $"Add views to {_selected[0].Number}" : $"Add views to {_selected.Count} sheets",
            _views.Values.ToList(), PlacedOn());
        if (ids is null || ids.Count == 0) return;
        foreach (var r in _selected)
            foreach (var id in ids) if (!r.Sheet.Views.Contains(id)) r.Sheet.Views.Add(id);
        Revalidate();
        Status = $"{ids.Count} views staged on {_selected.Count} sheets.";
    }

    /// <summary>Toggles the selected side-list views: on the sheet → staged removal; staged → back.</summary>
    [RelayCommand]
    private void RemoveViews(System.Collections.IList? items)
    {
        var r = _selected.FirstOrDefault();
        if (r is null || items is null) return;
        foreach (var item in items.OfType<SheetViewItem>().ToList())
        {
            var id = item.View.Id;
            if (item.State == "−") r.Sheet.Views.Add(id);
            else r.Sheet.Views.Remove(id);
        }
        Revalidate();
    }

    [RelayCommand]
    private async Task OpenViewAsync(SheetViewItem? item)
    {
        if (item is null) return;
        var id = item.View.Id;
        try
        {
            await RevitTask.RunAsync(app =>
            {
                if (app.ActiveUIDocument.Document.GetElement(id.ToElementId()) is Autodesk.Revit.DB.View v) app.ActiveUIDocument.RequestViewChange(v);
            });
        }
        catch (Exception ex) { Fail("Open view failed", ex); }
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) r.Sheet.Views = r.Sheet.Original.ToList();
        Revalidate();
    }

    // ---------- Excel ----------

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Views on Sheets.xlsx" };
        if (dlg.ShowDialog(_owner()) != true) return;
        try
        {
            SheetViewsExcel.Write(dlg.FileName, RowsView.Cast<SheetViewRow>().Select(r => r.Sheet), _views.Values.ToList());
            Status = $"Exported {RowsView.Cast<object>().Count()} sheets to {System.IO.Path.GetFileName(dlg.FileName)}. Edit the Views column, then Import.";
        }
        catch (Exception ex) { Fail("Export failed", ex); }
    }

    [RelayCommand]
    private void ImportExcel()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog(_owner()) != true) return;
        try
        {
            var rows = SheetViewsExcel.Read(dlg.FileName);
            var errors = Assignments.Import(rows, Rows.Select(r => r.Sheet).ToList(), _views.Values);
            Revalidate();
            var report = errors.Select(e => new ReportRow(e.Split(':')[0], "import", ReportResult.Error, e)).ToList();
            report.AddRange(Rows.Where(r => r.Error.Length > 0).Select(r => new ReportRow(r.Number, "conflict", ReportResult.Warning, r.Error)));
            report.Add(new ReportRow("Import", "staged", ReportResult.Ok, $"{rows.Count} rows read, {PendingCount} sheets changed"));
            ReportWindow.Open(_owner(), "Views on Sheets – Excel import", report);
            Status = $"Imported: {PendingCount} sheets changed, {errors.Count} rows skipped, {Rows.Count(r => r.Error.Length > 0)} sheets with conflicts.";
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    // ---------- Apply ----------

    [RelayCommand]
    private async Task ApplyAsync()
    {
        Revalidate();
        var changed = Rows.Where(r => r.Sheet.IsChanged).ToList();
        var blocked = changed.Where(r => r.Error.Length > 0).ToList();
        var go = changed.Except(blocked).ToList();
        if (go.Count == 0)
        {
            MessageBox.Show(_owner(), blocked.Count > 0 ? "Nothing to apply – the changed sheets have conflicts (see the Error column)." : "Nothing to apply.", "DocumentLink");
            return;
        }
        if (blocked.Count > 0 && MessageBox.Show(_owner(), $"{blocked.Count} sheets have conflicts and are skipped:\n{string.Join("\n", blocked.Take(10).Select(b => $"{b.Number}: {b.Error}"))}\n\nApply the other {go.Count} sheets?",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

        long.TryParse(LayoutSheet, out var layout);
        var changes = go.Select(r => new SheetViewsChange
        {
            SheetId = r.Sheet.SheetId, Add = r.Sheet.Added.ToList(), Remove = r.Sheet.Removed.ToList(), LayoutSheetId = layout, DuplicateIfPlaced = DuplicateIfPlaced,
        }).ToList();
        Status = $"Applying {changes.Count} sheets…";
        try
        {
            var report = await RevitTask.RunAsync(app => SheetViewsService.Apply(app.ActiveUIDocument.Document, changes));
            Log.Info($"Views on sheets apply: {changes.Count} sheets, {report.Count(r => r.Result == ReportResult.Error)} errors; {report.LastOrDefault()?.Message}");
            ReportWindow.Open(_owner(), "Views on Sheets – Apply", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        // Skipped sheets keep their staged views after the reload.
        var keep = blocked.ToDictionary(b => b.Sheet.SheetId, b => b.Sheet.Views.ToList());
        await LoadAsync();
        foreach (var r in Rows) if (keep.TryGetValue(r.Sheet.SheetId, out var v)) r.Sheet.Views = v;
        if (keep.Count > 0) Revalidate();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(_owner(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
