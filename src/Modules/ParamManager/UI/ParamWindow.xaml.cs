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
        Loaded += async (_, _) => await _vm.LoadAsync();
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
        InputBindings.Add(new KeyBinding(_vm.AddCommand, Key.N, ModifierKeys.Control));
        Tabs.SelectionChanged += (_, e) =>
        {
            // Families are listed the first time the Transfer tab is opened (not at start).
            if (e.OriginalSource == Tabs && Tabs.SelectedItem == TransferTab && _vm.Transfer.Sources.Count == 0)
                _ = _vm.Transfer.LoadFamiliesAsync();
        };
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        _vm.SetSelection(Grid.SelectedItems.OfType<ParamRow>());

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
        var pending = _vm.PendingCount + _vm.SharedFileEditor.PendingCount;
        if (pending > 0 &&
            MessageBox.Show(this, $"{pending} staged changes are not applied / saved. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
