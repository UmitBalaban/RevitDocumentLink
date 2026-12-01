using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.Win32;
using DocumentLink.Core;
using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Infrastructure;

namespace DocumentLink.UI.ViewModels;

/// <summary>A row of the Preview / Edit grid: the cells as text (binding "[column index]"), editable unless read-only / missing.</summary>
public sealed class PreviewRow : INotifyPropertyChanged
{
    public RowData Data { get; }
    private readonly string[] _cells;
    private readonly string[] _original;
    public event PropertyChangedEventHandler? PropertyChanged;
    /// <summary>Raised with the column after a cell is edited.</summary>
    public event Action<PreviewRow, int>? Edited;

    public PreviewRow(RowData data, CultureInfo culture)
    {
        Data = data;
        _cells = data.Values.Select(v => DiffEngine.Format(v, culture)).ToArray();
        _original = _cells.ToArray();
    }

    public CellKind[] Kinds => Data.Kinds;
    public static bool CanEdit(CellKind k) => k is CellKind.Editable or CellKind.Type;

    public string this[int column]
    {
        get => column < _cells.Length ? _cells[column] : "";
        set
        {
            if (column >= _cells.Length || !CanEdit(Kinds[column]) || _cells[column] == (value ?? "")) return;
            _cells[column] = value ?? "";
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsEdited)));
            Edited?.Invoke(this, column);
        }
    }

    public bool IsEdited => EditCount > 0;
    public int EditCount => _cells.Where((c, i) => c != _original[i]).Count();
    public bool IsCellEdited(int column) => _cells[column] != _original[column];

    /// <summary>Writes the edited cells back into <see cref="Data"/> (as text, parsed later with the preview culture).</summary>
    public void CommitEdits()
    {
        for (var i = 0; i < _cells.Length; i++)
            if (_cells[i] != _original[i]) Data.Values[i] = _cells[i];
    }
}

/// <summary>A worksheet in Preview / Edit.</summary>
public sealed class PreviewSheet
{
    public required SheetData Data { get; init; }
    public string Name => Data.Name;
    public ObservableCollection<PreviewRow> Rows { get; } = new();
    public override string ToString() => $"{Name} ({Rows.Count:N0})";
    /// <summary>Raised after any edit (including the ones copied to rows of the same type).</summary>
    public event Action? Changed;
    private bool _syncing;

    /// <summary>Wraps the sheet's rows (once).</summary>
    public PreviewSheet Fill(CultureInfo culture)
    {
        foreach (var r in Data.Rows)
        {
            var row = new PreviewRow(r, culture);
            row.Edited += OnEdited;
            Rows.Add(row);
        }
        return this;
    }

    /// <summary>
    /// A type value (yellow cell) belongs to every element of the type: the edit is copied to the other rows of the same
    /// type (same category, family and type), as the import requires all rows of a type to agree.
    /// </summary>
    private void OnEdited(PreviewRow row, int column)
    {
        if (!_syncing && row.Kinds[column] == CellKind.Type)
        {
            int Col(ParamKey k) => Data.Columns.FindIndex(c => c.Key.Equals(k));
            int cat = Col(ParamKey.Category), fam = Col(ParamKey.Family), type = Col(ParamKey.TypeName);
            if (cat >= 0 && fam >= 0 && type >= 0)
            {
                string Key(PreviewRow r) => $"{r[cat]}\u0001{r[fam]}\u0001{r[type]}";
                var key = Key(row);
                _syncing = true;
                try { foreach (var other in Rows.Where(r => r != row && Key(r) == key && r.Kinds[column] == CellKind.Type)) other[column] = row[column]; }
                finally { _syncing = false; }
            }
        }
        Changed?.Invoke();
    }
}

/// <summary>
/// Preview / Edit tab (comparison 2026-12-01, P1; SheetLink Preview/Edit): the sheets exactly as they would be exported,
/// edited in the grid and written to the model with Update Model (same change review as an Excel import); or a workbook
/// opened here first (Preview import) to check and edit before updating the model.
/// </summary>
public partial class MainViewModel
{
    public ObservableCollection<PreviewSheet> PreviewSheets { get; } = new();
    [ObservableProperty] private PreviewSheet? _currentPreview;
    [ObservableProperty] private string _previewSource = "";
    [ObservableProperty] private int _previewEditCount;
    private CultureInfo _previewCulture = CultureInfo.CurrentCulture;
    /// <summary>The workbook shown in the preview (null = built from the model).</summary>
    private string? _previewFile;

    public bool HasPreview => PreviewSheets.Count > 0;

    private void FillPreview(IEnumerable<SheetData> sheets, CultureInfo culture, string source, string? file)
    {
        _previewCulture = culture;
        _previewFile = file;
        PreviewSheets.Clear();
        foreach (var s in sheets)
        {
            var ps = new PreviewSheet { Data = s }.Fill(culture);
            ps.Changed += () => PreviewEditCount = PreviewSheets.Sum(x => x.Rows.Sum(y => y.EditCount));
            PreviewSheets.Add(ps);
        }
        PreviewEditCount = 0;
        PreviewSource = source;
        CurrentPreview = PreviewSheets.FirstOrDefault();
        OnPropertyChanged(nameof(HasPreview));
    }

    /// <summary>Builds the preview from the current source tab's checked categories / schedules and selected parameters.</summary>
    [RelayCommand]
    private async Task RefreshPreviewAsync()
    {
        if (!Categories.Any(c => c.IsChecked)) { Status = $"Tick categories on the {Tab} tab first, then open Preview / Edit."; return; }
        var req = BuildRequest();
        var columns = ValueReader.Columns(req, _infoByKey);
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;
        CanCancel = true;
        try
        {
            await Busy("Collecting elements…", async () =>
            {
                var plan = await RevitTask.RunAsync(app => ElementSource.PlanSheets(app, req));
                var sheets = await ReadSheetsAsync(plan, columns, ct);
                var what = req.ByType ? "types" : "elements";
                FillPreview(sheets, CultureInfo.CurrentCulture, $"{Tab} tab · {sheets.Sum(s => s.Rows.Count):N0} {what} · from the model", null);
                Status = "Preview ready – edit white (instance) and yellow (type) cells, then Update Model.";
            });
        }
        finally
        {
            CanCancel = false;
            Progress = -1;
            _cts.Dispose();
            _cts = null;
        }
    }

    /// <summary>Import ▾ → Preview import: opens a workbook in Preview / Edit instead of applying it straight away.</summary>
    [RelayCommand]
    public async Task PreviewImportAsync()
    {
        var dlg = new OpenFileDialog { Filter = "Excel workbook (*.xlsx)|*.xlsx" };
        if (dlg.ShowDialog() != true) return;
        var file = dlg.FileName;
        if (IsFileLocked(file)) { MessageBox.Show($"{System.IO.Path.GetFileName(file)} is open in Excel. Save and close it, then try again.", "DocumentLink"); return; }
        await Busy("Reading workbook…", async () =>
        {
            var read = await Task.Run(() => WorkbookReader.Read(file));
            if (read.Problems.Count > 0)
                MessageBox.Show(string.Join(Environment.NewLine + Environment.NewLine, read.Problems), "DocumentLink – preview import", MessageBoxButton.OK, MessageBoxImage.Warning);
            if (read.Sheets.Count == 0) return;
            FillPreview(read.Sheets, WorkbookCulture(read.Meta), $"{System.IO.Path.GetFileName(file)} · {read.Sheets.Sum(s => s.Rows.Count):N0} rows · workbook", file);
            SelectedTabIndex = PreviewTabIndex;
            Status = "Workbook opened in Preview / Edit – check and edit, then Update Model.";
        });
    }

    /// <summary>Back to how the preview was loaded: rebuilt from the model, or the workbook read again.</summary>
    [RelayCommand]
    private async Task ResetPreviewAsync()
    {
        if (_previewFile is null) { await RefreshPreviewAsync(); return; }
        var read = await Task.Run(() => WorkbookReader.Read(_previewFile));
        FillPreview(read.Sheets, WorkbookCulture(read.Meta), PreviewSource, _previewFile);
    }

    /// <summary>Writes the preview to the model: same comparison and change review as an Excel import, one Undo.</summary>
    [RelayCommand]
    private async Task UpdateModelAsync()
    {
        if (!HasPreview) return;
        foreach (var r in PreviewSheets.SelectMany(s => s.Rows)) r.CommitEdits();
        var sheets = PreviewSheets.Select(s => s.Data).ToList();
        var culture = _previewCulture;
        var label = _previewFile is null ? "Preview / Edit" : System.IO.Path.GetFileName(_previewFile);
        var applied = false;
        await Busy("Comparing with the model…", async () =>
        {
            var (changes, docTitle) = await RevitTask.RunAsync(app =>
                (DiffEngine.Diff(app.ActiveUIDocument.Document, sheets, culture), app.ActiveUIDocument.Document.Title));
            if (changes.Count == 0) { MessageBox.Show("No changes – the model already matches the preview.", "DocumentLink"); return; }
            var vm = new ChangesViewModel(changes, $"{label} → {docTitle}");
            var win = new ChangesWindow { DataContext = vm, Owner = DialogOwner };
            if (win.ShowDialog() != true) { Status = "Update cancelled – nothing was changed."; return; }
            BusyText = "Updating the model…";
            var result = await RevitTask.RunAsync(app => ChangeApplier.Apply(app.ActiveUIDocument.Document, changes, culture));
            Status = $"Update Model: {result.Applied:N0} updated, {result.Failed:N0} failed.";
            Log.Info($"Preview update ({label}): applied {result.Applied}, failed {result.Failed}, skipped {result.Skipped}");
            ShowImportResult(label, changes, result);
            applied = true;
        });
        // A model preview shows the model again (with Revit's own values after the update); a workbook preview stays as edited.
        if (applied && _previewFile is null) await RefreshPreviewAsync();
    }
}
