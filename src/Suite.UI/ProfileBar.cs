using System.Windows;
using System.Windows.Controls;
using DocumentLink.Infrastructure;

namespace DocumentLink.UI;

/// <summary>
/// Profile picker for a module window (comparison 2026-12-01, shared by all modules): pick a profile to load it, Save,
/// Save as, Import / Export (.json, e.g. on a team share), Delete. The window says what goes into a profile
/// (<see cref="Attach"/>). The last profile per module is loaded again when the window opens.
/// Built in code so it takes the window's theme styles (no own resource dictionary).
/// </summary>
public sealed class ProfileBar : StackPanel
{
    private const string None = "<No profile>";
    private readonly ComboBox _box = new() { Width = 170, Background = System.Windows.Media.Brushes.Transparent, BorderBrush = System.Windows.Media.Brushes.Transparent };
    private string _module = "";
    private Func<ModuleProfile>? _capture;
    private Action<ModuleProfile>? _apply;
    private bool _loading;

    /// <summary>Tooltip of the Save button: what a profile contains in this window.</summary>
    public string Contents { get; set; } = "Save profile";

    public ProfileBar()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        Loaded += (_, _) => Build();
    }

    /// <param name="capture">Current window settings as a profile (Lists / Values / Recipes; name and module are set here).</param>
    /// <param name="apply">Loads a profile into the window.</param>
    public void Attach(string module, Func<ModuleProfile> capture, Action<ModuleProfile> apply)
    {
        _module = module;
        _capture = capture;
        _apply = apply;
    }

    /// <summary>Loads the module's last profile (call once the window has its data).</summary>
    public void LoadLast()
    {
        Refresh(SettingsStore.Current.LastProfile.TryGetValue(_module, out var last) ? last : null);
        if (Current is { } p) _apply?.Invoke(p);
    }

    public ModuleProfile? Current => _box.SelectedItem as ModuleProfile;

    private bool _built;
    private void Build()
    {
        if (_built) return;
        _built = true;
        var pill = new Border
        {
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 1, 4, 1), Margin = new Thickness(0, 0, 4, 0),
        };
        pill.SetResourceReference(Border.BorderBrushProperty, "Border");
        pill.SetResourceReference(Border.BackgroundProperty, "Surface2");
        var label = new TextBlock { Text = "Profile", Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
        label.SetResourceReference(StyleProperty, "Muted");
        _box.DisplayMemberPath = nameof(ModuleProfile.Name);
        _box.SelectionChanged += (_, _) =>
        {
            if (_loading) return;
            Remember();
            if (Current is { } p) _apply?.Invoke(p);
        };
        pill.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { label, _box } };
        Children.Add(pill);
        Children.Add(Icon("", Contents, Save));
        Children.Add(Icon("", "Save as a new profile…", SaveAs));
        Children.Add(Icon("", "Import a profile (.json)…", Import));
        Children.Add(Icon("", "Export the profile (.json), e.g. to a team folder…", Export));
        Children.Add(Icon("", "Delete the profile", Delete));
        if (_box.Items.Count == 0) Refresh(Current?.Name);
    }

    private Button Icon(string glyph, string tip, Action click)
    {
        var b = new Button { Content = glyph, ToolTip = tip };
        b.SetResourceReference(StyleProperty, "PbIcon");
        b.Click += (_, _) =>
        {
            try { click(); }
            catch (Exception ex)
            {
                Log.Error("Profile action failed", ex);
                MessageBox.Show(Window.GetWindow(this), ex.Message, "DocumentLink", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        };
        return b;
    }

    private void Refresh(string? select)
    {
        _loading = true;
        var items = new List<object> { new ModuleProfile { Module = _module, Name = None } };
        items.AddRange(ModuleProfileStore.LoadAll(_module));
        _box.ItemsSource = items;
        _box.SelectedItem = items.OfType<ModuleProfile>().FirstOrDefault(p => p.Name == select && p.Name != None) ?? items[0];
        _loading = false;
        Remember();
    }

    private bool IsReal => Current is { } p && p.Name != None;

    private void Remember()
    {
        if (_module.Length == 0) return;
        if (IsReal) SettingsStore.Current.LastProfile[_module] = Current!.Name;
        else SettingsStore.Current.LastProfile.Remove(_module);
        SettingsStore.Save();
    }

    private ModuleProfile Capture(string name)
    {
        var p = _capture?.Invoke() ?? new ModuleProfile();
        p.Module = _module;
        p.Name = name;
        return p;
    }

    private void Save()
    {
        if (!IsReal) { SaveAs(); return; }
        ModuleProfileStore.Save(Capture(Current!.Name));
    }

    private void SaveAs()
    {
        var name = ChoiceDialog.AskText(Window.GetWindow(this), "Save profile", "Name of the new profile:",
            ModuleProfileStore.UniqueName(_module, IsReal ? Current!.Name : $"{_module} profile"), "Save",
            s => ModuleProfileStore.Validate(_module, s, mustBeNew: true));
        if (name is null) return;
        ModuleProfileStore.Save(Capture(name));
        Refresh(name);
    }

    private void Import()
    {
        var dlg = new Microsoft.Win32.OpenFileDialog { Filter = "DocumentLink profile (*.json)|*.json" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        var p = ModuleProfileStore.Import(_module, dlg.FileName);
        if (ModuleProfileStore.Exists(_module, p.Name))
        {
            var choice = ChoiceDialog.Ask(Window.GetWindow(this), "Import profile", $"A profile named '{p.Name}' exists.", "Replace it", "Keep both", "Cancel");
            if (choice is < 0 or 2) return;
            if (choice == 1) p.Name = ModuleProfileStore.UniqueName(_module, p.Name);
        }
        ModuleProfileStore.Save(p);
        Refresh(p.Name);
        _apply?.Invoke(p);
    }

    private void Export()
    {
        var p = IsReal ? Capture(Current!.Name) : Capture($"{_module} profile");
        var dlg = new Microsoft.Win32.SaveFileDialog { Filter = "DocumentLink profile (*.json)|*.json", FileName = p.Name + ".json" };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        ModuleProfileStore.Export(p, dlg.FileName);
    }

    private void Delete()
    {
        if (!IsReal) return;
        if (MessageBox.Show(Window.GetWindow(this), $"Delete the profile '{Current!.Name}'?", "DocumentLink", MessageBoxButton.OKCancel) != MessageBoxResult.OK) return;
        ModuleProfileStore.Delete(_module, Current!.Name);
        Refresh(null);
    }
}
