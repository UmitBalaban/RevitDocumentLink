using System.ComponentModel;
using System.Runtime.CompilerServices;

namespace DocumentLink.Core.Staging;

/// <summary>State of a staged row (docs/suite/50 cl. 1). Nothing touches the model until Apply.</summary>
public enum RowState { Existing, ToCreate, Modified, ToDuplicate, ToDelete, Error }

/// <summary>
/// Base for rows that are edited in bulk and applied in one go (parameters, views, sheets, families).
/// Keeps the original values so edits can be reverted and the state derived.
/// </summary>
public abstract class StagedRow : INotifyPropertyChanged
{
    private readonly Dictionary<string, object?> _original = new();
    private readonly Dictionary<string, object?> _values = new();
    private RowState _baseState;
    private string _error = "";
    private bool _isChecked;

    protected StagedRow(RowState baseState) => _baseState = baseState;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Existing (from the model) or ToCreate / ToDuplicate (new row). ToDelete is set by <see cref="MarkDelete"/>.</summary>
    public RowState State =>
        _error.Length > 0 ? RowState.Error
        : _baseState is RowState.ToDelete ? RowState.ToDelete
        : _baseState is RowState.Existing && IsModified ? RowState.Modified
        : _baseState;

    public bool IsModified => _values.Any(kv => !Equals(kv.Value, _original.TryGetValue(kv.Key, out var o) ? o : null));

    /// <summary>Validation message; non-empty puts the row into <see cref="RowState.Error"/> and blocks only this row.</summary>
    public string Error
    {
        get => _error;
        set { if (_error == value) return; _error = value ?? ""; Raise(); Raise(nameof(State)); }
    }

    public bool IsChecked
    {
        get => _isChecked;
        set { if (_isChecked == value) return; _isChecked = value; Raise(); }
    }

    public void MarkDelete(bool delete)
    {
        if (delete) _baseState = RowState.ToDelete;
        else if (_baseState == RowState.ToDelete) _baseState = RowState.Existing;
        Raise(nameof(State));
    }

    /// <summary>Sets the value read from the model (also the value <see cref="RevertEdits"/> goes back to).</summary>
    protected void Init(string name, object? value)
    {
        _original[name] = value;
        _values[name] = value;
    }

    protected T? Get<T>([CallerMemberName] string name = "") =>
        _values.TryGetValue(name, out var v) && v is T t ? t : default;

    protected void Set(object? value, [CallerMemberName] string name = "")
    {
        if (_values.TryGetValue(name, out var old) && Equals(old, value)) return;
        if (!_original.ContainsKey(name)) _original[name] = _baseState == RowState.Existing ? old : null;
        _values[name] = value;
        Raise(name);
        Raise(nameof(State));
        Raise(nameof(IsModified));
    }

    /// <summary>Undo all edits of this row (new rows keep their state, values go back to how they were staged).</summary>
    public void RevertEdits()
    {
        foreach (var k in _values.Keys.ToList())
        {
            _values[k] = _original.TryGetValue(k, out var o) ? o : null;
            Raise(k);
        }
        if (_baseState == RowState.ToDelete) _baseState = RowState.Existing;
        Raise(nameof(State));
        Raise(nameof(IsModified));
    }

    /// <summary>After a successful Apply the current values become the original ones.</summary>
    public void AcceptChanges()
    {
        foreach (var kv in _values) _original[kv.Key] = kv.Value;
        _baseState = RowState.Existing;
        Raise(nameof(State));
        Raise(nameof(IsModified));
    }

    protected void Raise([CallerMemberName] string name = "") => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One line of the shared report window (docs/suite/50 cl. 7).</summary>
public enum ReportResult { Ok, Warning, Error }

public sealed record ReportRow(string Item, string Action, ReportResult Result, string Message = "", long ElementId = -1);
