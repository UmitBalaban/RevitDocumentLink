using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

/// <summary>A sheet in the Revisions tab; one check per revision through the indexer (binding "[revision id]").</summary>
public sealed class SheetRevRow : INotifyPropertyChanged
{
    private readonly Func<long, RevisionInfo?> _revision;
    public SheetRevisions Sheet { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Changed;

    public SheetRevRow(SheetRevisions sheet, Func<long, RevisionInfo?> revision)
    {
        Sheet = sheet;
        _revision = revision;
        Editable = new Dictionary<string, bool>();
    }

    public string Number => Sheet.Number;
    public string Name => Sheet.Name;
    public bool IsChanged => Sheet.IsChanged;
    /// <summary>Revision id → the check can be changed (false for revisions that come from clouds).</summary>
    public Dictionary<string, bool> Editable { get; }
    public string Current => _revision(Sheet.Current) is { } r ? (Sheet.CurrentNumber.Length > 0 ? $"{Sheet.CurrentNumber} · {r.Description}" : r.Label) : "";
    public string CurrentDate => _revision(Sheet.Current)?.Date ?? "";

    public bool this[string revisionId]
    {
        get => long.TryParse(revisionId, out var id) && (Sheet.Additional.Contains(id) || Sheet.Clouded.Contains(id));
        set
        {
            if (!long.TryParse(revisionId, out var id) || Sheet.Clouded.Contains(id) || value == Sheet.Additional.Contains(id)) return;
            if (value) Sheet.Additional.Add(id); else Sheet.Additional.Remove(id);
            Raise("Item[]");
            Raise(nameof(IsChanged));
            Changed?.Invoke();
        }
    }

    public void Refresh()
    {
        Raise("Item[]");
        Raise(nameof(IsChanged));
    }

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>Revisions tab (docs/suite/10 cl. 3).</summary>
public sealed partial class RevisionsViewModel : ObservableObject
{
    private readonly Func<Window?> _owner;
    private List<SheetRevRow> _selected = new();
    private Dictionary<long, RevisionInfo> _byId = new();

    public ObservableCollection<SheetRevRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<RevisionInfo> Revisions { get; } = new();
    public List<LabeledId> Numberings { get; private set; } = new();
    public event Action? RevisionsChanged;

    [ObservableProperty] private string _search = "";
    [ObservableProperty] private RevisionInfo? _batchRevision;
    [ObservableProperty] private string _status = "";

    public RevisionsViewModel(Func<Window?> owner)
    {
        _owner = owner;
        RowsView = new ListCollectionView(Rows)
        {
            Filter = o => o is SheetRevRow r && (Search.Length == 0 || r.Number.ContainsIgnoreCase(Search) || r.Name.ContainsIgnoreCase(Search)),
        };
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    public int PendingCount => Rows.Count(r => r.IsChanged);
    public void SetSelection(IEnumerable<SheetRevRow> rows) => _selected = rows.ToList();
    private List<SheetRevRow> SelectedOrShown => _selected.Count > 0 ? _selected : RowsView.Cast<SheetRevRow>().ToList();

    [RelayCommand]
    public async Task LoadAsync()
    {
        Status = "Reading revisions…";
        try
        {
            var (revs, numberings, sheets) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (RevisionService.ReadRevisions(doc), RevisionService.Numberings(doc), RevisionService.ReadSheets(doc));
            });
            Numberings = numberings;
            _byId = revs.ToDictionary(r => r.Id);
            var keep = BatchRevision?.Id;
            Revisions.Clear();
            foreach (var r in revs) Revisions.Add(r);
            BatchRevision = revs.FirstOrDefault(r => r.Id == keep) ?? revs.LastOrDefault();
            Rows.Clear();
            foreach (var s in sheets)
            {
                var row = new SheetRevRow(s, id => _byId.TryGetValue(id, out var r) ? r : null);
                foreach (var r in revs) row.Editable[r.Id.ToString()] = !s.Clouded.Contains(r.Id);
                row.Changed += () => OnPropertyChanged(nameof(PendingCount));
                Rows.Add(row);
            }
            RevisionsChanged?.Invoke();
            OnPropertyChanged(nameof(PendingCount));
            Status = $"{revs.Count} revisions · {sheets.Count} sheets · {sheets.Count(s => s.Original.Count + s.Clouded.Count > 0)} with revisions";
        }
        catch (Exception ex) { Fail("Reading revisions failed", ex); }
    }

    [RelayCommand]
    private void AddToSheets() => SetOnSheets(true);

    [RelayCommand]
    private void RemoveFromSheets() => SetOnSheets(false);

    private void SetOnSheets(bool on)
    {
        if (BatchRevision is null) return;
        var rows = SelectedOrShown;
        foreach (var r in rows) r[BatchRevision.Id.ToString()] = on;
        Status = $"{BatchRevision.Label} staged {(on ? "on" : "off")} {rows.Count} sheets.";
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in (_selected.Count > 0 ? _selected : Rows.ToList())) { r.Sheet.Additional = r.Sheet.Original.ToList(); r.Refresh(); }
        OnPropertyChanged(nameof(PendingCount));
    }

    /// <summary>Opens the revision editor; its OK applies the changes (one Undo) and reloads. Staged sheet checks are kept.</summary>
    [RelayCommand]
    private async Task ManageRevisionsAsync()
    {
        var edit = RevisionEditorDialog.Ask(_owner(), Revisions.ToList(), Numberings);
        if (edit is null) return;
        try
        {
            var report = await RevitTask.RunAsync(app => RevisionService.ApplyRevisions(app.ActiveUIDocument.Document, edit));
            Log.Info($"Revisions edit: {edit.Revisions.Count} revisions, {edit.Deleted.Count} deleted, {report.Count(r => r.Result == ReportResult.Error)} errors");
            if (report.Count > 0) ReportWindow.Open(_owner(), "Revisions – edit", report);
        }
        catch (Exception ex) { Fail("Changing revisions failed", ex); }
        var keep = Rows.Where(r => r.IsChanged).ToDictionary(r => r.Sheet.SheetId, r => r.Sheet.Additional.ToList());
        await LoadAsync();
        foreach (var r in Rows)
            if (keep.TryGetValue(r.Sheet.SheetId, out var a)) { r.Sheet.Additional = a.Where(_byId.ContainsKey).ToList(); r.Refresh(); }
        OnPropertyChanged(nameof(PendingCount));
    }

    [RelayCommand]
    private void ExportExcel()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx", FileName = "Revisions on Sheets.xlsx" };
        if (dlg.ShowDialog(_owner()) != true) return;
        try
        {
            SheetRevisionsExcel.Write(dlg.FileName, RowsView.Cast<SheetRevRow>().Select(r => r.Sheet), Revisions.ToList());
            Status = $"Exported to {System.IO.Path.GetFileName(dlg.FileName)}. Put x in the revision columns, then Import.";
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
            var errors = SheetRevisionsExcel.Import(dlg.FileName, Rows.Select(r => r.Sheet).ToList(), Revisions.ToList());
            foreach (var r in Rows) r.Refresh();
            OnPropertyChanged(nameof(PendingCount));
            var report = errors.Select(e => new ReportRow(e.Split(':')[0], "import", ReportResult.Error, e)).ToList();
            report.Add(new ReportRow("Import", "staged", ReportResult.Ok, $"{PendingCount} sheets changed"));
            ReportWindow.Open(_owner(), "Revisions – Excel import", report);
            Status = $"Imported: {PendingCount} sheets changed, {errors.Count} rows/columns skipped.";
        }
        catch (Exception ex) { Fail("Import failed", ex); }
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        var changed = Rows.Where(r => r.IsChanged).Select(r => r.Sheet).ToList();
        if (changed.Count == 0) { MessageBox.Show(_owner(), "Nothing to apply.", "DocumentLink"); return; }
        Status = $"Applying {changed.Count} sheets…";
        try
        {
            var report = await RevitTask.RunAsync(app => RevisionService.ApplySheets(app.ActiveUIDocument.Document, changed));
            Log.Info($"Revisions on sheets: {changed.Count} sheets, {report.Count(r => r.Result == ReportResult.Error)} errors");
            ReportWindow.Open(_owner(), "Revisions – Apply", report);
        }
        catch (Exception ex) { Fail("Apply failed", ex); }
        await LoadAsync();
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(_owner(), $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
