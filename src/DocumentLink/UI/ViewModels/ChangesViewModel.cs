using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;

namespace DocumentLink.UI.ViewModels;

/// <summary>Changes preview (01 §6.2, mockup import-export-changes): review, untick, reset, apply.</summary>
public partial class ChangesViewModel : ObservableObject
{
    public ObservableCollection<CellChange> Changes { get; } = new();
    public ICollectionView View { get; }
    public string[] Filters { get; } = { "All", "Will apply", "Warnings", "Errors", "Selected" };
    /// <summary>"workbook.xlsx → model.rvt"</summary>
    public string Subtitle { get; }

    [ObservableProperty] private string _filter = "All";
    [ObservableProperty] private string _search = "";

    /// <summary>Set by Reset values; the caller re-reads workbook + model and opens a fresh window.</summary>
    public bool ResetRequested { get; private set; }
    public event Action? CloseRequested;

    public ChangesViewModel(IEnumerable<CellChange> changes, string subtitle = "")
    {
        Subtitle = subtitle;
        View = CollectionViewSource.GetDefaultView(Changes);
        View.Filter = o => o is CellChange c && MatchesFilter(c) && MatchesSearch(c);
        Load(changes);
    }

    private bool MatchesFilter(CellChange c) => Filter switch
    {
        "Will apply" => c.Status == ChangeStatus.WillApply,
        "Warnings" => c.Status == ChangeStatus.Warning,
        "Errors" => c.Status == ChangeStatus.Error,
        "Selected" => c.IsSelected,
        _ => true,
    };

    private bool MatchesSearch(CellChange c) =>
        string.IsNullOrWhiteSpace(Search) ||
        new[] { c.ElementId.ToString(), c.TypeName, c.ParameterName, c.OldValue, c.NewValue, c.Sheet, c.Reason }
            .Any(s => s.ContainsIgnoreCase(Search));

    private void Load(IEnumerable<CellChange> changes)
    {
        foreach (var c in Changes) c.PropertyChanged -= OnChangePropertyChanged;
        Changes.Clear();
        foreach (var c in changes)
        {
            c.PropertyChanged += OnChangePropertyChanged;
            Changes.Add(c);
        }
        RefreshCounters();
    }

    private void OnChangePropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(CellChange.IsSelected)) RefreshCounters();
    }

    partial void OnFilterChanged(string value) => View.Refresh();
    partial void OnSearchChanged(string value) => View.Refresh();

    public int WillApplyCount => Changes.Count(c => c.Status == ChangeStatus.WillApply);
    public int WarningCount => Changes.Count(c => c.Status == ChangeStatus.Warning);
    public int ErrorCount => Changes.Count(c => c.Status == ChangeStatus.Error);
    public int SelectedCount => Changes.Count(c => c.IsSelected && c.Status != ChangeStatus.Error);
    public string ApplyText => $"Apply {SelectedCount:N0} selected";

    /// <summary>Header checkbox: ticks / unticks every visible change that can be applied.</summary>
    public bool? AllSelected
    {
        get
        {
            var rows = View.Cast<CellChange>().Where(c => c.CanSelect).ToList();
            var n = rows.Count(c => c.IsSelected);
            return n == 0 ? false : n == rows.Count ? true : null;
        }
        set
        {
            foreach (var c in View.Cast<CellChange>().Where(c => c.CanSelect).ToList()) c.IsSelected = value == true;
        }
    }

    private void RefreshCounters()
    {
        OnPropertyChanged(nameof(WillApplyCount));
        OnPropertyChanged(nameof(WarningCount));
        OnPropertyChanged(nameof(ErrorCount));
        OnPropertyChanged(nameof(SelectedCount));
        OnPropertyChanged(nameof(ApplyText));
        OnPropertyChanged(nameof(AllSelected));
    }

    /// <summary>
    /// 01 §6.2 "Reset values": closes the window so the workbook and the model are read again.
    /// (Revit API calls can't run while this modal window is open.)
    /// </summary>
    [RelayCommand]
    private void Reset()
    {
        ResetRequested = true;
        CloseRequested?.Invoke();
    }
}
