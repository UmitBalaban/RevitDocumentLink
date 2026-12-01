using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.FamilyManager.UI;

/// <summary>Window model: one model per tab.</summary>
public sealed class FamiliesViewModel : ObservableObject
{
    public RenameViewModel Rename { get; } = new();
    public WorksetsViewModel Worksets { get; } = new();
    public LibraryState Library { get; }
    public LibraryExportViewModel LibraryExport { get; }
    public LibraryImportViewModel LibraryImport { get; }
    public HealthViewModel Health { get; } = new();
    public bool IsRunning => LibraryExport.IsRunning || LibraryImport.IsRunning || Health.IsRunning;

    public FamiliesViewModel()
    {
        Library = new LibraryState();
        LibraryExport = new LibraryExportViewModel(Library);
        LibraryImport = new LibraryImportViewModel(Library);
    }
    public int PendingCount => Rename.PendingCount + Worksets.PendingCount;
}

public partial class FamilyWindow : Window
{
    private readonly FamiliesViewModel _vm = new();

    public FamilyWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Families (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Families · {AddinInfo.Version}";
        _vm.Rename.Owner = () => this;
        _vm.Worksets.Owner = () => this;
        _vm.Library.Owner = () => this;
        _vm.LibraryExport.Owner = () => this;
        _vm.LibraryImport.Owner = () => this;
        _vm.Health.Owner = () => this;
        DataContext = _vm;
        Profiles.Attach("Families", () => { var p = new ModuleProfile(); _vm.Rename.CaptureProfile(p); _vm.Worksets.CaptureProfile(p);
                _vm.Library.CaptureProfile(p); _vm.LibraryExport.CaptureProfile(p); _vm.LibraryImport.CaptureProfile(p); _vm.Health.CaptureProfile(p); return p; },
            p => { _vm.Rename.ApplyProfile(p); _vm.Worksets.ApplyProfile(p); _vm.Library.ApplyProfile(p); _vm.LibraryExport.ApplyProfile(p); _vm.LibraryImport.ApplyProfile(p); _vm.Health.ApplyProfile(p); });
        Loaded += async (_, _) =>
        {
            if (!RevitTask.IsReady) return;
            await _vm.Rename.LoadAsync();
            await _vm.Worksets.LoadAsync();
            await _vm.LibraryExport.LoadAsync();
            await _vm.Health.LoadAsync();
            Profiles.LoadLast();
        };
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    private void RenameGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Rename.SetSelection(RenameGrid.SelectedItems.OfType<FamilyRow>());
    private void WorksetGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Worksets.SetSelection(WorksetGrid.SelectedItems.OfType<WorksetRow>());
    /// <summary>
    /// A grouped DataGrid first laid out on a hidden tab keeps collapsed columns (WPF); re-applying the widths when it
    /// becomes visible fixes them.
    /// </summary>
    private void ImportGrid_IsVisibleChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (e.NewValue is not true) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            foreach (var c in ImportGrid.Columns) { var w = c.Width; c.Width = 0; c.Width = w; }
        }), System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void HealthGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Health.SetSelection(HealthGrid.SelectedItems.OfType<HealthRow>());

    /// <summary>Family names of system families, groups and assemblies can't be edited.</summary>
    private void RenameGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        if (e.Column == FamilyColumn && e.Row.Item is FamilyRow { CanRenameFamily: false }) e.Cancel = true;
    }

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Maximize_Click(sender, e);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsRunning)
        {
            MessageBox.Show(this, "A library export or import is running. Press Cancel and wait for the current family to finish.", "DocumentLink");
            return;
        }
        if (_vm.PendingCount > 0 &&
            MessageBox.Show(this, $"{_vm.PendingCount} staged changes are not applied. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
