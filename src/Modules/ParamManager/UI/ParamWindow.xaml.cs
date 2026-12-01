using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ParamManager.UI;

public partial class ParamWindow : Window
{
    private readonly ParamViewModel _vm = new();

    public ParamWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Parameters (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Parameters · {AddinInfo.Version}";
        _vm.Owner = () => this;
        _vm.RowAdded += row =>
        {
            Grid.SelectedItem = row;
            Grid.ScrollIntoView(row);
            Grid.CurrentCell = new DataGridCellInfo(row, Grid.Columns[1]);
            Grid.BeginEdit();
        };
        DataContext = _vm;
        Loaded += async (_, _) => { if (RevitTask.IsReady) await _vm.LoadAsync(); };
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
        InputBindings.Add(new KeyBinding(_vm.AddCommand, Key.N, ModifierKeys.Control));
        _vm.PropertyChanged += (_, e) =>
        {
            // A family document shows Family Parameters / Nested / Shared File; open on the first of them.
            if (e.PropertyName == nameof(ParamViewModel.IsFamily) && _vm.IsFamily) Tabs.SelectedItem = FamilyTab;
        };
        Tabs.SelectionChanged += (_, e) =>
        {
            // Families are listed the first time the Transfer tab is opened (not at start).
            if (e.OriginalSource == Tabs && Tabs.SelectedItem == TransferTab && _vm.Transfer.Sources.Count == 0)
                _ = _vm.Transfer.LoadFamiliesAsync();
        };
    }

    // ---------- Drag categories from one parameter onto others (Ctrl = replace) ----------

    private const string DragFormat = "DocumentLink.Categories";
    private Point? _dragStart;
    private ParamRow? _dragRow;

    private static T? Up<T>(object source) where T : DependencyObject
    {
        var d = source as DependencyObject;
        while (d is not null and not T) d = d is System.Windows.Media.Visual or System.Windows.Media.Media3D.Visual3D ? System.Windows.Media.VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        return d as T;
    }

    private void Grid_DragStart(object sender, MouseButtonEventArgs e)
    {
        _dragStart = null;
        if (e.OriginalSource is FrameworkElement { Tag: "DragCategories", DataContext: ParamRow row })
        {
            _dragStart = e.GetPosition(Grid);
            _dragRow = row;
        }
    }

    private void Grid_DragMove(object sender, MouseEventArgs e)
    {
        if (_dragStart is not { } start || _dragRow is null || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(Grid);
        if (Math.Abs(p.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(p.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance) return;
        _dragStart = null;
        if (_dragRow.Categories.Count == 0) return;
        DragDrop.DoDragDrop(Grid, new DataObject(DragFormat, _dragRow.Categories.ToList()), DragDropEffects.Copy);
    }

    private void Grid_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DragFormat) && Up<DataGridRow>(e.OriginalSource) is not null ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Drop on a row: that row (or all selected rows when it is one of them) gets the categories; Ctrl replaces.</summary>
    private void Grid_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is not List<string> cats || Up<DataGridRow>(e.OriginalSource)?.Item is not ParamRow target) return;
        var rows = Grid.SelectedItems.Contains(target) ? Grid.SelectedItems.OfType<ParamRow>().Where(r => r != _dragRow).ToList() : new List<ParamRow> { target };
        _vm.GiveCategories(cats, rows, (e.KeyStates & DragDropKeyStates.ControlKey) != 0);
        e.Handled = true;
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SetSelection(Grid.SelectedItems.OfType<ParamRow>());

    private void FamGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.FamilyDoc.SetSelection(FamGrid.SelectedItems.OfType<FamRow>());

    private void SpGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SharedFileEditor.SetSelection(SpGrid.SelectedItems.OfType<SpRow>());

    private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 2) Maximize_Click(sender, e);
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Transfer.IsRunning)
        {
            MessageBox.Show(this, "A transfer is running. Press Cancel and wait for the current family to finish.", "DocumentLink");
            return;
        }
        var pending = _vm.PendingCount + _vm.SharedFileEditor.PendingCount + _vm.FamilyDoc.PendingCount;
        if (pending > 0 &&
            MessageBox.Show(this, $"{pending} staged changes are not applied / saved. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
