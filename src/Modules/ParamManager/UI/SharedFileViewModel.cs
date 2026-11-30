using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using DocumentLink.Core.Models;
using DocumentLink.Core.Revit;
using DocumentLink.Core.SharedParams;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ParamManager.UI;

/// <summary>One definition of the shared parameter file in the editor.</summary>
public sealed class SpRow : StagedRow
{
    /// <summary>The PARAM line as loaded (null for new rows); keeps DATACATEGORY and unknown columns.</summary>
    public SpParam? Source { get; }

    public SpRow(RowState state, SpParam p, string groupName, string specId) : base(state)
    {
        Source = state == RowState.Existing ? p.Clone() : null;
        Token = p.DataType;
        Init(nameof(Name), p.Name);
        Init(nameof(GroupName), groupName);
        Init(nameof(DataType), specId);
        Init(nameof(Guid), p.Guid.ToString());
        Init(nameof(Description), p.Description);
        Init(nameof(Visible), p.Visible);
        Init(nameof(UserModifiable), p.UserModifiable);
        Init(nameof(HideWhenNoValue), p.HideWhenNoValue);
        PropertyChanged += (_, e) => { if (e.PropertyName == nameof(State)) Raise(nameof(StateGlyph)); };
    }

    /// <summary>DATATYPE token from the file (kept when the data type isn't changed).</summary>
    public string Token { get; }
    public string? Name { get => Get<string>(); set => Set(value); }
    public string? GroupName { get => Get<string>(); set => Set(value); }
    /// <summary>Spec ForgeTypeId, or the raw token when Revit doesn't know it.</summary>
    public string? DataType { get => Get<string>(); set => Set(value); }
    public string? Guid { get => Get<string>(); set => Set(value); }
    public string? Description { get => Get<string>(); set => Set(value); }
    public bool Visible { get => Get<bool>(); set => Set(value); }
    public bool UserModifiable { get => Get<bool>(); set => Set(value); }
    public bool HideWhenNoValue { get => Get<bool>(); set => Set(value); }

    private string _inProject = "";
    /// <summary>"bound", "bound – differs: …" or "" (diff with the project, docs/suite/30 improvements).</summary>
    public string InProject { get => _inProject; set { _inProject = value; Raise(); } }

    public string StateGlyph => State switch
    {
        RowState.ToCreate or RowState.ToDuplicate => "+",
        RowState.Modified => "✎",
        RowState.ToDelete => "✕",
        RowState.Error => "!",
        _ => "",
    };
}

/// <summary>Shared File Editor tab: load, edit and save a shared parameter file with backup.</summary>
public sealed partial class SharedFileViewModel : ObservableObject
{
    private readonly ParamViewModel _owner;
    private SharedParamFile? _file;
    private Dictionary<string, string> _specToToken = new();
    private Dictionary<string, string> _tokenToSpec = new(StringComparer.OrdinalIgnoreCase);
    private List<SpRow> _selected = new();

    public ObservableCollection<SpRow> Rows { get; } = new();
    public ICollectionView RowsView { get; }
    public ObservableCollection<string> GroupNames { get; } = new();

    [ObservableProperty] private string _loadedPath = "";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private string _groupFilter = AllGroups;
    [ObservableProperty] private string _status = "Press Load to open the shared parameter file.";
    public const string AllGroups = "All groups";
    public ObservableCollection<string> GroupFilters { get; } = new() { AllGroups };

    public SharedFileViewModel(ParamViewModel owner)
    {
        _owner = owner;
        RowsView = CollectionViewSource.GetDefaultView(Rows);
        RowsView.Filter = o => o is SpRow r &&
            (GroupFilter == AllGroups || r.GroupName == GroupFilter) &&
            (Search.Length == 0 || (r.Name ?? "").ContainsIgnoreCase(Search) || (r.Description ?? "").ContainsIgnoreCase(Search) ||
             (r.Guid ?? "").ContainsIgnoreCase(Search));
    }

    partial void OnSearchChanged(string value) => RowsView.Refresh();
    partial void OnGroupFilterChanged(string value) => RowsView.Refresh();

    public int PendingCount => Rows.Count(r => r.State != RowState.Existing);
    public ParamLookups Lookups => _owner.Lookups;
    private Window? Owner => _owner.Owner?.Invoke();

    public void SetSelection(IEnumerable<SpRow> rows) => _selected = rows.ToList();

    // ---------- Load ----------

    [RelayCommand]
    public async Task LoadAsync()
    {
        var path = _owner.SharedFile;
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
        {
            MessageBox.Show(Owner, "Choose an existing shared parameter file in the title bar first.", "DocumentLink");
            return;
        }
        if (PendingCount > 0 && MessageBox.Show(Owner, $"{PendingCount} unsaved edits are lost. Load anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try
        {
            var (tokens, existing) = await RevitTask.RunAsync(app =>
                (SharedFileService.SpecTokens(app.Application), ParameterService.ReadExisting(app.ActiveUIDocument.Document)));
            _specToToken = tokens;
            _tokenToSpec = tokens.GroupBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First().Key, StringComparer.OrdinalIgnoreCase);

            _file = SharedParamFile.Load(path);
            LoadedPath = path;
            Rows.Clear();
            foreach (var p in _file.Params)
            {
                var spec = _tokenToSpec.TryGetValue(p.DataType, out var s) ? s : p.DataType;
                Track(new SpRow(RowState.Existing, p, _file.GroupName(p.GroupId), spec));
            }
            RefreshGroups();
            Diff(existing);
            var problems = _file.Check();
            Status = $"{_file.Params.Count} definitions in {_file.Groups.Count} groups · {Path.GetFileName(path)}" +
                     (problems.Count > 0 ? $" · {problems.Count} problems in the file" : "");
            if (problems.Count > 0)
                ReportWindow.Open(Owner, "Shared parameter file – problems",
                    problems.Select(p => new ReportRow(Path.GetFileName(path), "check", ReportResult.Warning, p)).ToList());
        }
        catch (Exception ex) { Fail("Load failed", ex); }
    }

    private void Track(SpRow r)
    {
        r.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(SpRow.Name) or nameof(SpRow.Guid) or nameof(SpRow.GroupName)) Revalidate();
            if (e.PropertyName == nameof(SpRow.State)) OnPropertyChanged(nameof(PendingCount));
        };
        Rows.Add(r);
    }

    private void RefreshGroups()
    {
        var names = Rows.Select(r => r.GroupName ?? "").Concat(_file?.Groups.Select(g => g.Name) ?? Enumerable.Empty<string>())
            .Where(n => n.Length > 0).Distinct().OrderBy(n => n).ToList();
        GroupNames.Clear();
        foreach (var n in names) GroupNames.Add(n);
        var keep = GroupFilter;
        GroupFilters.Clear();
        GroupFilters.Add(AllGroups);
        foreach (var n in names) GroupFilters.Add(n);
        GroupFilter = GroupFilters.Contains(keep) ? keep : AllGroups;
    }

    /// <summary>Marks definitions that are bound in the project, and where name or data type differ.</summary>
    private void Diff(List<(long Id, ParamDef Def)> existing)
    {
        var byGuid = existing.Where(e => e.Def.Guid.Length > 0)
            .GroupBy(e => e.Def.Guid, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First().Def, StringComparer.OrdinalIgnoreCase);
        foreach (var r in Rows)
        {
            if (!byGuid.TryGetValue(r.Guid ?? "", out var d)) { r.InProject = ""; continue; }
            var diffs = new List<string>();
            if (d.Name != r.Name) diffs.Add($"name '{d.Name}'");
            if (d.DataType != r.DataType) diffs.Add("data type");
            r.InProject = diffs.Count == 0 ? "bound" : $"bound – differs: {string.Join(", ", diffs)}";
        }
    }

    private void Revalidate()
    {
        var active = Rows.Where(r => r.State != RowState.ToDelete).ToList();
        var guidDupes = active.GroupBy(r => r.Guid ?? "", StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        var nameDupes = active.GroupBy(r => (r.GroupName ?? "") + "\n" + (r.Name ?? "")).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        foreach (var r in Rows)
        {
            if (r.State == RowState.ToDelete) { r.Error = ""; continue; }
            var e = Core.Naming.NameRules.Check(r.Name);
            if (e.Length == 0 && !System.Guid.TryParse(r.Guid, out _)) e = "invalid GUID";
            if (e.Length == 0 && guidDupes.Contains(r.Guid ?? "")) e = "GUID used twice";
            if (e.Length == 0 && nameDupes.Contains((r.GroupName ?? "") + "\n" + (r.Name ?? ""))) e = "name used twice in the group";
            if (e.Length == 0 && string.IsNullOrWhiteSpace(r.GroupName)) e = "no group";
            r.Error = e;
        }
        OnPropertyChanged(nameof(PendingCount));
    }

    // ---------- Row commands ----------

    [RelayCommand]
    private void Add()
    {
        if (_file is null) { MessageBox.Show(Owner, "Load a file first.", "DocumentLink"); return; }
        var group = GroupFilter != AllGroups ? GroupFilter : GroupNames.FirstOrDefault() ?? "DocumentLink";
        var text = Lookups.DataTypes.FirstOrDefault(d => d.Label == "Text")?.Id ?? "TEXT";
        var n = 1;
        while (Rows.Any(r => r.Name == $"New Parameter {n}")) n++;
        Track(new SpRow(RowState.ToCreate, new SpParam { Guid = System.Guid.NewGuid(), Name = $"New Parameter {n}" }, group, text));
        RefreshGroups();
        Revalidate();
    }

    [RelayCommand]
    private void Duplicate()
    {
        foreach (var r in _selected.ToList())
        {
            var p = new SpParam
            {
                Guid = System.Guid.NewGuid(), Name = $"{r.Name} copy", Description = r.Description ?? "",
                Visible = r.Visible, UserModifiable = r.UserModifiable, HideWhenNoValue = r.HideWhenNoValue,
            };
            Track(new SpRow(RowState.ToDuplicate, p, r.GroupName ?? "", r.DataType ?? ""));
        }
        Revalidate();
    }

    [RelayCommand]
    private void Delete()
    {
        foreach (var r in _selected.ToList())
        {
            if (r.Source is null) Rows.Remove(r);
            else r.MarkDelete(r.State != RowState.ToDelete);
        }
        Revalidate();
    }

    [RelayCommand]
    private void NewGuid()
    {
        if (_selected.Count == 0) return;
        var bound = _selected.Count(r => r.InProject.Length > 0);
        var msg = $"Give {_selected.Count} definitions a NEW GUID?\n\n" +
                  "Revit identifies shared parameters by GUID. Projects, families and schedules that use the old GUID " +
                  "will NOT recognise the new one – their data stays with the old definition." +
                  (bound > 0 ? $"\n\n{bound} of them are bound in the open project." : "");
        if (MessageBox.Show(Owner, msg, "DocumentLink – new GUID", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;
        foreach (var r in _selected) r.Guid = System.Guid.NewGuid().ToString();
    }

    [RelayCommand]
    private void Rename()
    {
        if (_selected.Count == 0) return;
        var rule = RenameDialog.Ask(Owner, $"Rename {_selected.Count} definitions", _selected.Select(r => r.Name ?? "").ToList());
        if (rule is null) return;
        foreach (var r in _selected) r.Name = rule.Apply(r.Name ?? "");
    }

    [RelayCommand]
    private void MoveToGroup()
    {
        if (_selected.Count == 0) return;
        var name = ChoiceDialog.AskText(Owner, "Move to group",
            $"Group for {_selected.Count} definitions (existing: {string.Join(", ", GroupNames)}). A new name creates the group.",
            _selected[0].GroupName ?? "", "Move", s => s.Trim().Length == 0 ? "Enter a group name." : null);
        if (name is null) return;
        foreach (var r in _selected) r.GroupName = name.Trim();
        RefreshGroups();
    }

    [RelayCommand]
    private void RenameGroup()
    {
        var old = GroupFilter != AllGroups ? GroupFilter : _selected.FirstOrDefault()?.GroupName;
        if (string.IsNullOrEmpty(old)) { MessageBox.Show(Owner, "Pick a group in the group filter first.", "DocumentLink"); return; }
        var name = ChoiceDialog.AskText(Owner, "Rename group", $"New name for group '{old}':", old!, "Rename",
            s => s.Trim().Length == 0 ? "Enter a name." : GroupNames.Contains(s.Trim()) && s.Trim() != old ? "That group exists – use Move to group." : null);
        if (name is null || name.Trim() == old) return;
        foreach (var r in Rows.Where(r => r.GroupName == old)) r.GroupName = name.Trim();
        var g = _file?.Groups.FirstOrDefault(x => x.Name == old);
        if (g is not null) g.Name = name.Trim();
        GroupFilter = name.Trim();
        RefreshGroups();
    }

    /// <summary>Copies the selected definitions to the Parameters tab as new rows (same GUID), ready to bind.</summary>
    [RelayCommand]
    private void StageForBinding()
    {
        if (_selected.Count == 0) return;
        var n = _owner.StageFromSharedFile(_selected.Where(r => r.State != RowState.ToDelete).Select(r => new ParamDef
        {
            Name = r.Name ?? "", SharedGroup = r.GroupName ?? "", Guid = r.Guid ?? "", DataType = r.DataType ?? "",
            Description = r.Description ?? "", Visible = r.Visible, UserModifiable = r.UserModifiable, HideWhenNoValue = r.HideWhenNoValue,
        }));
        Status = $"{n} definitions staged on the Parameters tab – assign categories there and Apply.";
    }

    // ---------- Save ----------

    [RelayCommand]
    private async Task SaveAsync() => await SaveToAsync(LoadedPath);

    [RelayCommand]
    private async Task SaveAsAsync()
    {
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "Shared parameter file (*.txt)|*.txt", FileName = Path.GetFileName(LoadedPath) };
        if (dlg.ShowDialog(Owner) == true) await SaveToAsync(dlg.FileName);
    }

    private async Task SaveToAsync(string path)
    {
        if (_file is null || path.Length == 0) return;
        Revalidate();
        var errors = Rows.Count(r => r.State == RowState.Error);
        if (errors > 0) { MessageBox.Show(Owner, $"{errors} rows have errors (see the ! column). Fix them before saving.", "DocumentLink"); return; }
        try
        {
            var file = BuildFile();
            string? backup = null;
            if (File.Exists(path)) { backup = SharedParamFile.BackupPath(path); File.Copy(path, backup, true); }
            file.Save(path);

            // Let Revit read the result once, so a broken file is noticed now and not in the next project.
            var count = await RevitTask.RunAsync(app => SharedFileService.RevitCanRead(app.Application, path));
            if (count is null)
            {
                if (backup is not null) File.Copy(backup, path, true);
                MessageBox.Show(Owner, "Revit could not read the saved file – the previous version was restored.", "DocumentLink",
                    MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            _file = file;
            foreach (var r in Rows.Where(r => r.State == RowState.ToDelete).ToList()) Rows.Remove(r);
            foreach (var r in Rows) r.AcceptChanges();
            LoadedPath = path;
            Status = $"Saved {count} definitions to {Path.GetFileName(path)}" + (backup is null ? "" : $" · backup: {Path.GetFileName(backup)}");
            Log.Info($"Shared file saved: {path} ({count} definitions), backup {backup}");
        }
        catch (Exception ex) { Fail("Save failed", ex); }
    }

    private SharedParamFile BuildFile()
    {
        var f = new SharedParamFile { MetaVersion = _file!.MetaVersion, MetaMinVersion = _file.MetaMinVersion };
        f.Header.Clear();
        f.Header.AddRange(_file.Header);
        f.ParamColumns.Clear();
        f.ParamColumns.AddRange(_file.ParamColumns);
        foreach (var g in _file.Groups) f.Groups.Add(new SpGroup { Id = g.Id, Name = g.Name });
        foreach (var r in Rows.Where(r => r.State != RowState.ToDelete))
        {
            var p = r.Source?.Clone() ?? new SpParam();
            p.Guid = System.Guid.Parse(r.Guid!);
            p.Name = r.Name ?? "";
            p.GroupId = f.GetOrAddGroup(r.GroupName ?? "DocumentLink").Id;
            p.DataType = r.Source is not null && r.DataType == (_tokenToSpec.TryGetValue(r.Token, out var s) ? s : r.Token)
                ? r.Token
                : _specToToken.TryGetValue(r.DataType ?? "", out var t) ? t : r.DataType ?? "TEXT";
            p.Description = r.Description ?? "";
            p.Visible = r.Visible;
            p.UserModifiable = r.UserModifiable;
            p.HideWhenNoValue = r.HideWhenNoValue;
            f.Params.Add(p);
        }
        return f;
    }

    private void Fail(string what, Exception ex)
    {
        Log.Error(what, ex);
        Status = $"{what}: {ex.Message}";
        MessageBox.Show(Owner, $"{what}:\n{ex.Message}", "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
