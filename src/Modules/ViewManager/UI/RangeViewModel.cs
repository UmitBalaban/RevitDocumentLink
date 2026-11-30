using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

/// <summary>View range of one plan view; offsets as text in project units.</summary>
public sealed class RangeRow : StagedRow
{
    public RangeInfo Info { get; }

    public RangeRow(RangeInfo info) : base(RowState.Existing)
    {
        Info = info;
        void I(string n, RangePlane p) { Init(n + "Level", p.LevelId); Init(n + "Offset", Fmt(p.Offset)); }
        I("Top", info.Top); I("Cut", info.Cut); I("Bottom", info.Bottom); I("Depth", info.Depth);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    public static string Fmt(double v) => v.ToString("0.###", CultureInfo.CurrentCulture);
    public static bool TryParse(string? s, out double v) =>
        double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.CurrentCulture, out v) ||
        double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v);

    public string Name => Info.Name;
    public string ViewType => Info.ViewType;
    public string Level => Info.Level;
    public string ControlledBy => Info.ControlledBy;
    public bool IsEditable => Info.ControlledBy.Length == 0;
    public string? TopLevel { get => Get<string>(); set => Set(value); }
    public string? TopOffset { get => Get<string>(); set => Set(value); }
    public string? CutLevel { get => Get<string>(); set => Set(value); }
    public string? CutOffset { get => Get<string>(); set => Set(value); }
    public string? BottomLevel { get => Get<string>(); set => Set(value); }
    public string? BottomOffset { get => Get<string>(); set => Set(value); }
    public string? DepthLevel { get => Get<string>(); set => Set(value); }
    public string? DepthOffset { get => Get<string>(); set => Set(value); }
    public string StateGlyph => State switch { RowState.Modified => "✎", RowState.Error => "!", _ => "" };

    public string? Offset(string plane) => plane switch { "Top" => TopOffset, "Cut" => CutOffset, "Bottom" => BottomOffset, _ => DepthOffset };
    public void SetOffset(string plane, string v)
    {
        switch (plane) { case "Top": TopOffset = v; break; case "Cut": CutOffset = v; break; case "Bottom": BottomOffset = v; break; default: DepthOffset = v; break; }
    }

    public RangeChange? ToChange()
    {
        RangePlane? P(string level, string? lv, string? off, RangePlane orig)
        {
            if (lv == orig.LevelId && off == Fmt(orig.Offset)) return null;
            return TryParse(off, out var d) ? new RangePlane { LevelId = lv ?? "", Offset = d } : throw new FormatException($"'{off}' is not a number ({level})");
        }
        var c = new RangeChange
        {
            Id = Info.Id,
            Top = P("Top", TopLevel, TopOffset, Info.Top), Cut = P("Cut", CutLevel, CutOffset, Info.Cut),
            Bottom = P("Bottom", BottomLevel, BottomOffset, Info.Bottom), Depth = P("Depth", DepthLevel, DepthOffset, Info.Depth),
        };
        return c.Top is null && c.Cut is null && c.Bottom is null && c.Depth is null ? null : c;
    }
}

/// <summary>View Range tab (docs/suite/20 cl. 4).</summary>
public sealed partial class RangeViewModel : ObservableObject
{
    private readonly Func<Window?> _owner;
    private List<RangeRow> _selected = new();

    public ObservableCollection<RangeRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<LabeledId> Levels { get; } = new();
    public string[] Planes { get; } = { "Top", "Cut", "Bottom", "Depth" };
    public string[] Modes { get; } = { "Add", "Set to" };

    [ObservableProperty] private string _unit = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _plane = "Cut";
    [ObservableProperty] private string _mode = "Add";
    [ObservableProperty] private string _amount = "300";
    [ObservableProperty] private bool _editTemplates;
    [ObservableProperty] private string _status = "";

    public RangeViewModel(Func<Window?> owner)
    {
        _owner = owner;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is RangeRow r && (Search.Length == 0 || r.Name.ContainsIgnoreCase(Search) || r.Level.ContainsIgnoreCase(Search) || r.ControlledBy.ContainsIgnoreCase(Search));
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    public int PendingCount => Rows.Count(r => r.State == RowState.Modified);
    public void SetSelection(IEnumerable<RangeRow> rows) => _selected = rows.ToList();

    public async Task LoadAsync()
    {
        try
        {
            var (rows, levels, unit) = await RevitTask.RunAsync(app =>
            {
                var doc = app.ActiveUIDocument.Document;
                return (ViewRangeService.Read(doc), ViewRangeService.LevelChoices(doc), ViewRangeService.UnitLabel(doc));
            });
            Unit = unit;
            Levels.Clear();
            foreach (var l in levels) Levels.Add(l);
            Rows.Clear();
            foreach (var r in rows)
            {
                var row = new RangeRow(r);
                row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RangeRow.State)) OnPropertyChanged(nameof(PendingCount)); };
                Rows.Add(row);
            }
            Status = $"{rows.Count} plan views · {rows.Count(r => r.ControlledBy.Length > 0)} controlled by a template · offsets in {unit}";
        }
        catch (Exception ex) { Fail("Reading view ranges failed", ex); }
    }

    /// <summary>Adds to / sets the chosen plane's offset on the selected rows (all shown rows when nothing is selected).</summary>
    [RelayCommand]
    private void Stage()
    {
        if (!RangeRow.TryParse(Amount, out var amount)) { MessageBox.Show(_owner(), $"'{Amount}' is not a number.", "DocumentLink"); return; }
        var rows = (_selected.Count > 0 ? _selected : RowsView.Cast<RangeRow>().ToList()).Where(r => r.IsEditable || EditTemplates).ToList();
        foreach (var r in rows)
        {
            if (!RangeRow.TryParse(r.Offset(Plane), out var current)) continue;
            r.SetOffset(Plane, RangeRow.Fmt(Mode == "Add" ? current + amount : amount));
        }
        Status = $"{Plane} offset staged on {rows.Count} views.";
    }

    [RelayCommand]
    private void RevertEdits()
    {
        foreach (var r in Rows) r.RevertEdits();
    }

    [RelayCommand]
    private async Task ApplyAsync()
    {
        List<RangeChange> changes;
        try { changes = Rows.Where(r => r.State == RowState.Modified).Select(r => r.ToChange()).Where(c => c is not null).Select(c => c!).ToList(); }
        catch (FormatException ex) { MessageBox.Show(_owner(), ex.Message, "DocumentLink"); return; }
        if (changes.Count == 0) { MessageBox.Show(_owner(), "Nothing to apply.", "DocumentLink"); return; }
        var viaTemplate = Rows.Count(r => r.State == RowState.Modified && !r.IsEditable);
        if (viaTemplate > 0 && EditTemplates && MessageBox.Show(_owner(),
                $"{viaTemplate} views are controlled by a template – their templates are changed, which affects every view using them. Continue?",
                "DocumentLink", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        var edit = EditTemplates;
        try
        {
            var report = await RevitTask.RunAsync(app => ViewRangeService.Apply(app.ActiveUIDocument.Document, changes, edit));
            ReportWindow.Open(_owner(), "View range – Apply", report);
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
