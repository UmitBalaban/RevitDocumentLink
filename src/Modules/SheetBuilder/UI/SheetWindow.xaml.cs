using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

public partial class SheetWindow : Window
{
    private readonly SheetsViewModel _vm = new();
    private readonly List<DataGridColumn> _paramColumns = new();

    public SheetWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Sheets (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Sheets · {AddinInfo.Version}";
        _vm.Owner = () => this;
        _vm.ColumnsChanged += BuildParamColumns;
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SheetsViewModel.NameLocked)) NameColumn.IsReadOnly = _vm.NameLocked; };
        DataContext = _vm;
        Loaded += async (_, _) =>
        {
            await _vm.LoadAsync();
            await _vm.SheetViews.LoadAsync();
            await _vm.Revisions.LoadAsync();
        };
        _vm.Revisions.RevisionsChanged += BuildRevisionColumns;
        // The bottom Apply bar belongs to the Sheets tab; the other tabs have their own.
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource == Tabs) BottomBar.Visibility = Tabs.SelectedIndex == 0 ? Visibility.Visible : Visibility.Collapsed;
        };
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    private readonly List<DataGridColumn> _revColumns = new();

    /// <summary>One check column per project revision (header "Seq n · description"); cloud revisions are checked and locked.</summary>
    private void BuildRevisionColumns()
    {
        foreach (var c in _revColumns) RevGrid.Columns.Remove(c);
        _revColumns.Clear();
        var at = RevGrid.Columns.IndexOf(CurrentRevColumn);
        foreach (var r in _vm.Revisions.Revisions)
        {
            var id = r.Id.ToString();
            var box = new FrameworkElementFactory(typeof(CheckBox));
            box.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
            box.SetBinding(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, new Binding($"[{id}]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            box.SetBinding(IsEnabledProperty, new Binding($"Editable[{id}]"));
            var col = new DataGridTemplateColumn
            {
                Header = new TextBlock { Text = r.Label, TextWrapping = TextWrapping.Wrap, MaxWidth = 110, ToolTip = $"{r.Label}\n{r.Date}{(r.Issued ? " · issued" : "")}" },
                Width = 90, CellTemplate = new DataTemplate { VisualTree = box },
            };
            RevGrid.Columns.Insert(at++, col);
            _revColumns.Add(col);
        }
    }

    private void RevGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.Revisions.SetSelection(RevGrid.SelectedItems.OfType<SheetRevRow>());

    /// <summary>One text column per chosen sheet parameter, before the Error column; read-only when no sheet can edit it.</summary>
    private void BuildParamColumns()
    {
        foreach (var c in _paramColumns) Grid.Columns.Remove(c);
        _paramColumns.Clear();
        var at = Grid.Columns.IndexOf(ErrorColumn);
        foreach (var name in _vm.Columns)
        {
            var readOnly = _vm.Rows.Where(r => r.HasParam(name)).All(r => r.Info.ReadOnly.Contains(name));
            var col = new DataGridTextColumn
            {
                Header = name, Width = 130, IsReadOnly = readOnly, SortMemberPath = $"[{name}]",
                Binding = new Binding($"[{name}]") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            };
            Grid.Columns.Insert(at++, col);
            _paramColumns.Add(col);
        }
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.SetSelection(Grid.SelectedItems.OfType<SheetRow>());
    private void SheetViewsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.SheetViews.SetSelection(SheetViewsGrid.SelectedItems.OfType<SheetViewRow>());

    /// <summary>Double-click on read-only text opens the sheet.</summary>
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock { DataContext: SheetRow } && Grid.CurrentColumn?.IsReadOnly == true) _vm.OpenSheetCommand.Execute(null);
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
        var pending = _vm.PendingCount + _vm.SheetViews.PendingCount + _vm.Revisions.PendingCount;
        if (pending > 0 &&
            MessageBox.Show(this, $"{pending} staged changes are not applied. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
