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
