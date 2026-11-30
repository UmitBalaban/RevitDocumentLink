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
        Loaded += async (_, _) => await _vm.LoadAsync();
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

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
        if (_vm.PendingCount > 0 &&
            MessageBox.Show(this, $"{_vm.PendingCount} staged changes are not applied. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
