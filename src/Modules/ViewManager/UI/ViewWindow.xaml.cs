using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

public partial class ViewWindow : Window
{
    private readonly ViewsViewModel _vm = new();

    public ViewWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Views (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Views · {AddinInfo.Version}";
        _vm.Owner = () => this;
        _vm.ColumnsChanged += BuildParamColumns;
        DataContext = _vm;
        Profiles.Attach("Views", () => { var p = new ModuleProfile(); _vm.CaptureProfile(p); return p; }, p => _vm.ApplyProfile(p));
        Loaded += async (_, _) =>
        {
            if (!RevitTask.IsReady) return;
            await _vm.LoadAsync();
            await _vm.Templates.LoadAsync();
            await _vm.Ranges.LoadAsync();
            Profiles.LoadLast();
        };
        // The bottom Apply bar belongs to the Views tab; the template tabs have their own.
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource == Tabs) BottomBar.Visibility = Tabs.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    private readonly List<DataGridColumn> _paramColumns = new();

    /// <summary>One text column per extra parameter, before the Error column; read-only when no shown view can edit it.</summary>
    private void BuildParamColumns()
    {
        foreach (var c in _paramColumns) Grid.Columns.Remove(c);
        _paramColumns.Clear();
        var at = Grid.Columns.IndexOf(ErrorColumn);
        foreach (var name in _vm.Columns)
        {
            var readOnly = _vm.Rows.Where(r => r.HasParam(name)).All(r => r.Info.ReadOnlyParams.Contains(name));
            var col = new DataGridTextColumn
            {
                Header = name, Width = 130, IsReadOnly = readOnly, SortMemberPath = $"[{name}]",
                Binding = new System.Windows.Data.Binding($"[{name}]") { UpdateSourceTrigger = System.Windows.Data.UpdateSourceTrigger.LostFocus },
            };
            Grid.Columns.Insert(at++, col);
            _paramColumns.Add(col);
        }
    }

    /// <summary>Right-click on a column header: add parameter columns, or remove this one.</summary>
    private void Grid_HeaderRightClick(object sender, MouseButtonEventArgs e)
    {
        DependencyObject? d = e.OriginalSource as DependencyObject;
        while (d is not null and not System.Windows.Controls.Primitives.DataGridColumnHeader) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is not System.Windows.Controls.Primitives.DataGridColumnHeader header) return;
        var menu = new ContextMenu { Resources = Resources, PlacementTarget = header };
        var add = new MenuItem { Header = "Parameter columns…" };
        add.Click += (_, _) => _vm.ChooseColumnsCommand.Execute(null);
        menu.Items.Add(add);
        if (header.Column is { } col && _paramColumns.Contains(col))
        {
            var name = (string)col.Header;
            var remove = new MenuItem { Header = $"Remove '{name}' column" };
            remove.Click += async (_, _) => await _vm.RemoveColumnAsync(name);
            menu.Items.Add(remove);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.SetSelection(Grid.SelectedItems.OfType<ViewRow>());
    private void RangeGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Ranges.SetSelection(RangeGrid.SelectedItems.OfType<RangeRow>());
    private void TemplateGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Templates.SetSelection(TemplateGrid.SelectedItems.OfType<TemplateRow>());

    /// <summary>Double-click on the row header area / read-only cells opens the view.</summary>
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is FrameworkElement { DataContext: ViewRow } fe && fe is TextBlock) _vm.OpenViewCommand.Execute(null);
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
        if (_vm.PendingCount + _vm.Templates.PendingCount + _vm.Ranges.PendingCount > 0 &&
            MessageBox.Show(this, $"{_vm.PendingCount + _vm.Templates.PendingCount + _vm.Ranges.PendingCount} staged changes are not applied. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
