using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using DocumentLink.Core.Models;
using DocumentLink.UI.ViewModels;

namespace DocumentLink.UI;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm = new();

    public MainWindow()
    {
        InitializeComponent();
        Title = $"DocumentLink {App.Version} – Excel Sync (Revit {App.RevitVersion})";
        VersionText.Text = $"Excel Sync · {App.Version} · Revit {App.RevitVersion}";
        DataContext = _vm;

        ThemeManager.Register(this);
        UpdateLogo();
        ThemeManager.ThemeChanged += UpdateLogo;
        Closed += (_, _) => ThemeManager.ThemeChanged -= UpdateLogo;

        _vm.PropertyChanged += OnVmPropertyChanged;
        UpdateChips();
        Loaded += async (_, _) => await _vm.LoadCategoriesAsync();
    }

    private void UpdateLogo() =>
        Logo.Source = new BitmapImage(new Uri(
            $"pack://application:,,,/DocumentLink;component/Resources/Icons/icon_{(ThemeManager.IsDark ? "dark" : "light")}_32.png"));

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.ShowInstance) or nameof(MainViewModel.ShowType) or nameof(MainViewModel.ShowReadOnly))
            UpdateChips();
    }

    private void UpdateChips()
    {
        ChipInstance.Tag = _vm.ShowInstance ? "On" : "Off";
        ChipType.Tag = _vm.ShowType ? "On" : "Off";
        ChipReadOnly.Tag = _vm.ShowReadOnly ? "On" : "Off";
    }

    private void Tabs_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (e.OriginalSource != Tabs) return;
        _vm.Tab = (SourceTab)Tabs.SelectedIndex;
    }

    private void Scope_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _vm.Scope = sender == ScopeView ? ElementScope.ActiveView
                  : sender == ScopeSel ? ElementScope.Selection
                  : ElementScope.WholeModel;
    }

    /// <summary>Click: show/hide the kind · Ctrl+click: show only this kind · Double-click: add all shown rows of the kind.</summary>
    private void Chip_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var kind = sender == ChipType ? ParamKind.Type : sender == ChipReadOnly ? ParamKind.ReadOnly : ParamKind.Instance;
        if (e.ClickCount == 2)
        {
            _vm.ToggleKind(kind); // undo the toggle of the first click
            _vm.AddAllOfKind(kind);
        }
        else if ((Keyboard.Modifiers & ModifierKeys.Control) != 0) _vm.ShowOnlyKind(kind);
        else _vm.ToggleKind(kind);
        e.Handled = true;
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ParamRow row }) _vm.Highlighted = row;
    }

    private void Available_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(e)) _vm.AddCommand.Execute(AvailableList.SelectedItems);
    }

    private void Selected_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(e)) _vm.RemoveCommand.Execute(SelectedList.SelectedItems);
    }

    private void Available_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        _vm.AddCommand.Execute(AvailableList.SelectedItems);
        e.Handled = true;
    }

    private void Selected_KeyDown(object sender, KeyEventArgs e)
    {
        var ctrl = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.Delete) _vm.RemoveCommand.Execute(SelectedList.SelectedItems);
        else if (ctrl && e.Key == Key.Up) _vm.MoveUpCommand.Execute(SelectedList.SelectedItems);
        else if (ctrl && e.Key == Key.Down) _vm.MoveDownCommand.Execute(SelectedList.SelectedItems);
        else return;
        e.Handled = true;
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if ((Keyboard.Modifiers & ModifierKeys.Control) == 0) return;
        if (e.Key == Key.F) { ParamSearchBox.Focus(); ParamSearchBox.SelectAll(); e.Handled = true; }
        else if (e.Key == Key.E) { _vm.ExportCommand.Execute(null); e.Handled = true; }
    }

    /// <summary>True when the double-click hit a list row (not the scrollbar or a group header).</summary>
    private static bool IsOnItem(MouseButtonEventArgs e)
    {
        // A Run is not a Visual, so walk its logical parent until we are back in the visual tree.
        for (var d = e.OriginalSource as DependencyObject; d is not null;
             d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d))
        {
            if (d is ListBoxItem) return true;
            if (d is System.Windows.Controls.Primitives.ScrollBar or GroupItem) return false;
        }
        return false;
    }
}
