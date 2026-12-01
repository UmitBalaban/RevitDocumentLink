using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shell;
using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;
using DocumentLink.UI.ViewModels;

namespace DocumentLink.UI;

public partial class MainWindow : Window
{
    private const int WmNcLButtonDblClk = 0x00A3;
    private const int HtCaption = 2;
    private const string DragFormat = "DocumentLink.ParamRows";

    private readonly MainViewModel _vm = new();
    private bool _collapsed;
    private double _expandedHeight;

    // Drag & drop state
    private Point _dragStart;
    private ListBox? _dragSource;
    private ParamRow? _pendingSingleSelect;

    /// <summary>The open window, as owner for dialogs (Application.Current is null inside Revit).</summary>
    public static MainWindow? Current { get; private set; }

    public MainWindow()
    {
        InitializeComponent();
        Current = this;
        Closed += (_, _) => { if (Current == this) Current = null; };
        Title = $"Tessera {AddinInfo.Version} – Excel Sync (Revit {AddinInfo.RevitVersion})";
        VersionText.Text = $"Excel Sync · {AddinInfo.Version} · Revit {AddinInfo.RevitVersion}";
        DataContext = _vm;

        ThemeManager.Register(this);
        UpdateLogo();
        ThemeManager.ThemeChanged += UpdateLogo;

        _vm.PropertyChanged += OnVmPropertyChanged;
        UpdateChips();
        RestoreLayout();

        SourceInitialized += (_, _) => HwndSource.FromHwnd(new WindowInteropHelper(this).Handle)?.AddHook(WndProc);
        StateChanged += (_, _) => OnStateChanged();
        Closing += (_, _) => SaveLayout();
        Closed += (_, _) => ThemeManager.ThemeChanged -= UpdateLogo;
        Loaded += async (_, _) => await _vm.LoadCategoriesAsync();
    }

    private void UpdateLogo() =>
        Logo.Source = new BitmapImage(new Uri(
            $"pack://application:,,,/Tessera.ExcelSync;component/Resources/Icons/icon_{(ThemeManager.IsDark ? "dark" : "light")}_32.png"));

    // ---------- Preview / Edit grid ----------

    /// <summary>Background of a preview cell: by kind (type yellow, read-only red, missing grey); edited cells are bold.</summary>
    private sealed class CellLook : IMultiValueConverter
    {
        private readonly FrameworkElement _host;
        private readonly int _column;
        private readonly bool _weight;
        public CellLook(FrameworkElement host, int column, bool weight) { _host = host; _column = column; _weight = weight; }

        public object? Convert(object[] values, Type targetType, object? parameter, System.Globalization.CultureInfo culture)
        {
            if (values.Length == 0 || values[0] is not PreviewRow row || _column >= row.Kinds.Length) return _weight ? FontWeights.Normal : DependencyProperty.UnsetValue;
            if (_weight) return row.IsCellEdited(_column) ? FontWeights.Bold : FontWeights.Normal;
            var key = row.Kinds[_column] switch
            {
                CellKind.Type => "TypeBg",
                CellKind.ReadOnly or CellKind.Linked => "RoBg",
                CellKind.Missing => "MissBg",
                _ => null,
            };
            return key is null ? DependencyProperty.UnsetValue : _host.TryFindResource(key);
        }

        public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, System.Globalization.CultureInfo culture) => throw new NotSupportedException();
    }

    /// <summary>One text column per sheet column, bound to the row indexer; colours by cell kind.</summary>
    private void BuildPreviewColumns()
    {
        PreviewGrid.Columns.Clear();
        PreviewEmpty.Visibility = _vm.HasPreview ? Visibility.Collapsed : Visibility.Visible;
        if (_vm.CurrentPreview is not { } sheet) return;
        var titles = Core.Excel.WorkbookWriter.HeaderTitles(sheet.Data.Columns);
        for (var i = 0; i < sheet.Data.Columns.Count; i++)
        {
            var info = sheet.Data.Columns[i];
            var col = i;
            MultiBinding Look(bool weight)
            {
                var mb = new MultiBinding { Converter = new CellLook(this, col, weight) };
                mb.Bindings.Add(new Binding("."));
                mb.Bindings.Add(new Binding($"[{col}]"));
                return mb;
            }
            var style = new Style(typeof(DataGridCell));
            style.Setters.Add(new Setter(BackgroundProperty, Look(false)));
            style.Setters.Add(new Setter(FontWeightProperty, Look(true)));
            PreviewGrid.Columns.Add(new DataGridTextColumn
            {
                Header = titles[i], Width = i == 0 ? 80 : 130, CellStyle = style,
                IsReadOnly = info.Key.Origin == ParamOrigin.Pseudo && !info.Key.Equals(ParamKey.TypeName),
                Binding = new Binding($"[{col}]") { Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            });
        }
    }

    /// <summary>Read-only and missing cells can't be edited.</summary>
    private void PreviewGrid_BeginningEdit(object? sender, DataGridBeginningEditEventArgs e)
    {
        var col = PreviewGrid.Columns.IndexOf(e.Column);
        if (e.Row.Item is PreviewRow row && col >= 0 && col < row.Kinds.Length && !PreviewRow.CanEdit(row.Kinds[col])) e.Cancel = true;
    }

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MainViewModel.CurrentPreview) or nameof(MainViewModel.HasPreview)) BuildPreviewColumns();
        if (e.PropertyName is nameof(MainViewModel.ShowInstance) or nameof(MainViewModel.ShowType) or nameof(MainViewModel.ShowReadOnly))
            UpdateChips();
        else if (e.PropertyName == nameof(MainViewModel.Scope)) // a profile can change the scope
        {
            var target = _vm.Scope switch
            {
                ElementScope.ActiveView => ScopeView,
                ElementScope.Selection => ScopeSel,
                _ => ScopeModel,
            };
            if (target.IsChecked != true) target.IsChecked = true;
        }
    }

    private void UpdateChips()
    {
        ChipInstance.Tag = _vm.ShowInstance ? "On" : "Off";
        ChipType.Tag = _vm.ShowType ? "On" : "Off";
        ChipReadOnly.Tag = _vm.ShowReadOnly ? "On" : "Off";
    }

    // ---------- Title bar ----------

    /// <summary>Double-click on the title bar collapses / expands instead of maximizing (07_UI_V2 §8).</summary>
    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WmNcLButtonDblClk && wParam.ToInt32() == HtCaption)
        {
            if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
            else ToggleCollapse();
            handled = true;
        }
        return IntPtr.Zero;
    }

    private void ToggleCollapse()
    {
        var chrome = WindowChrome.GetWindowChrome(this);
        if (!_collapsed)
        {
            _expandedHeight = ActualHeight;
            MainContent.Visibility = Visibility.Collapsed;
            MinHeight = 0;
            Height = TitleBar.ActualHeight + Root.BorderThickness.Top + Root.BorderThickness.Bottom;
            chrome.ResizeBorderThickness = new Thickness(6, 0, 6, 0);
            CollapseButton.Content = "";
            CollapseButton.ToolTip = "Expand (or double-click the title bar)";
        }
        else
        {
            MainContent.Visibility = Visibility.Visible;
            MinHeight = 640;
            Height = Math.Max(_expandedHeight, 640);
            chrome.ResizeBorderThickness = new Thickness(6);
            CollapseButton.Content = "";
            CollapseButton.ToolTip = "Collapse to the title bar (or double-click the title bar)";
        }
        _collapsed = !_collapsed;
    }

    private void OnStateChanged()
    {
        // A maximized chrome-less window overhangs the screen by the resize border.
        Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
        MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
        MaximizeButton.ToolTip = WindowState == WindowState.Maximized ? "Restore" : "Maximize";
        if (WindowState == WindowState.Maximized && _collapsed) ToggleCollapse();
    }

    private void Collapse_Click(object sender, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) WindowState = WindowState.Normal;
        ToggleCollapse();
    }

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        foreach (var (mode, label) in new[] { (ThemeManager.FollowRevit, "Follow Revit"), ("Light", "Light"), ("Dark", "Dark") })
            menu.Items.Add(MenuItem(label, () => ThemeManager.SetMode(mode), isChecked: ThemeManager.Mode == mode));
        OpenBelow(menu, ThemeButton);
    }

    private void Help_Click(object sender, RoutedEventArgs e) => HelpPopup.IsOpen = !HelpPopup.IsOpen;

    // ---------- Layout memory ----------

    private void RestoreLayout()
    {
        var s = SettingsStore.Current;
        if (s.Width is > 0 && s.Height is > 0)
        {
            Width = Math.Max(s.Width.Value, MinWidth);
            Height = Math.Max(s.Height.Value, MinHeight);
        }
        if (s.Left is { } left && s.Top is { } top &&
            new Rect(left, top, Width, Height).IntersectsWith(new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight)))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        if (s.Maximized) Loaded += (_, _) => WindowState = WindowState.Maximized;
        BodyGrid.ColumnDefinitions[0].Width = new GridLength(Math.Max(200, Math.Min(520, s.CategoriesWidth)));
    }

    private void SaveLayout()
    {
        var s = SettingsStore.Current;
        var bounds = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        s.Left = bounds.Left;
        s.Top = bounds.Top;
        s.Width = bounds.Width;
        s.Height = _collapsed ? _expandedHeight : bounds.Height;
        s.Maximized = WindowState == WindowState.Maximized;
        s.CategoriesWidth = BodyGrid.ColumnDefinitions[0].ActualWidth;
        SettingsStore.Save();
    }

    // ---------- Tabs, scope, bottom bar ----------

    private void Tabs_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<TabItem>(e.OriginalSource) is not { DataContext: TabInfo tab }) return;
        var index = _vm.Tabs.IndexOf(tab);
        var menu = NewMenu();
        menu.Items.Add(MenuItem("Open on start", () => _vm.SetDefaultTab(index), isChecked: tab.IsDefault));
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void Scope_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsLoaded) return;
        _vm.Scope = sender == ScopeView ? ElementScope.ActiveView
                  : sender == ScopeSel ? ElementScope.Selection
                  : ElementScope.WholeModel;
    }

    private void PreviewTab_Click(object sender, RoutedEventArgs e) => _vm.SelectedTabIndex = MainViewModel.PreviewTabIndex;

    private void ImportArrow_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        menu.Items.Add(MenuItem("Import from Excel…", () => _vm.ImportCommand.Execute(null), gesture: "Ctrl+I"));
        menu.Items.Add(MenuItem("Preview import…", () => _ = _vm.PreviewImportAsync(),
            tooltip: "Opens the workbook in Preview / Edit to check and edit it before updating the model"));
        if (_vm.RecentFiles.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "RECENT", IsEnabled = false, FontSize = 10 });
            foreach (var r in _vm.RecentFiles.ToList())
            {
                var path = r.Path;
                menu.Items.Add(MenuItem(Path.GetFileName(path), () => _ = _vm.ImportFileAsync(path), gesture: When(r.When), tooltip: path));
            }
        }
        OpenBelow(menu, ImportArrow);
    }

    private void ProfileMore_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        menu.Items.Add(MenuItem("Rename profile…", () => _vm.RenameProfileCommand.Execute(null), enabled: _vm.HasProfile));
        menu.Items.Add(MenuItem("Export profile (.json)…", () => _vm.ExportProfileCommand.Execute(null), enabled: _vm.HasProfile));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Open profiles folder", () => _vm.OpenProfilesFolderCommand.Execute(null)));
        OpenBelow(menu, ProfileMore);
    }

    private async void ExportArrow_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.IsExportPopupOpen) { _vm.IsExportPopupOpen = false; return; }
        await _vm.OpenExportPopupAsync();
    }

    private void ExportPopupCancel_Click(object sender, RoutedEventArgs e) => _vm.IsExportPopupOpen = false;

    private static string When(DateTime t) =>
        t.Date == DateTime.Today ? $"today {t:HH:mm}"
        : t.Date == DateTime.Today.AddDays(-1) ? "yesterday"
        : t.ToString("d MMM yyyy");

    // ---------- Legend chips, lists, keyboard ----------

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

    private void SortName_Click(object sender, MouseButtonEventArgs e) => _vm.SortBy(ParamSortColumn.Name);
    private void SortDataType_Click(object sender, MouseButtonEventArgs e) => _vm.SortBy(ParamSortColumn.DataType);
    private void SortCoverage_Click(object sender, MouseButtonEventArgs e) => _vm.SortBy(ParamSortColumn.Coverage);

    private void GroupToggle_Loaded(object sender, RoutedEventArgs e)
    {
        if (sender is ToggleButton { DataContext: CollectionViewGroup g } t)
            t.IsChecked = !_vm.CollapsedGroups.Contains(g.Name?.ToString() ?? "");
    }

    private void GroupToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is not ToggleButton { DataContext: CollectionViewGroup g } t) return;
        var name = g.Name?.ToString() ?? "";
        if (t.IsChecked == true) _vm.CollapsedGroups.Remove(name);
        else _vm.CollapsedGroups.Add(name);
    }

    private void List_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (sender is ListBox { SelectedItem: ParamRow row }) _vm.Highlighted = row;
    }

    private void Available_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(e.OriginalSource)) _vm.AddCommand.Execute(AvailableList.SelectedItems);
    }

    private void Selected_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsOnItem(e.OriginalSource)) _vm.RemoveCommand.Execute(SelectedList.SelectedItems);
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
        if (e.Key == Key.F) { ParamSearchBox.Focus(); ParamSearchBox.SelectAll(); }
        else if (e.Key == Key.E) _vm.ExportCommand.Execute(null);
        else if (e.Key == Key.I) _vm.ImportCommand.Execute(null);
        else return;
        e.Handled = true;
    }

    // ---------- Context menus ----------

    private void CategoryList_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        if (FindAncestor<ListBoxItem>(e.OriginalSource) is not { DataContext: CategoryRow row } item) return;
        if (!item.IsSelected) { CategoryList.SelectedItems.Clear(); item.IsSelected = true; }
        var rows = CategoryList.SelectedItems.OfType<CategoryRow>().ToList();

        var menu = NewMenu();
        menu.Items.Add(MenuItem("Check only this", () => _vm.CheckOnly(row), enabled: rows.Count == 1));
        menu.Items.Add(MenuItem(rows.Count == 1 ? "Select elements in model" : $"Select elements of {rows.Count} categories in model",
            () => _ = _vm.SelectCategoriesInModelAsync(rows)));
        menu.Items.Add(MenuItem("Show elements", () => _ = _vm.ViewToolAsync("Show", rows)));
        menu.Items.Add(MenuItem("Isolate in active view", () => _ = _vm.ViewToolAsync("Isolate", rows)));
        menu.Items.Add(MenuItem("Section box (3D view)", () => _ = _vm.ViewToolAsync("Section box", rows)));
        if (_vm.Tab is SourceTab.Schedules or SourceTab.Panels)
            menu.Items.Add(MenuItem(_vm.Tab == SourceTab.Panels ? "Open panel schedule" : "Open schedule", () => _ = _vm.OpenScheduleAsync(row), enabled: rows.Count == 1));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Check all shown", () => _vm.AllCategoriesChecked = true));
        menu.Items.Add(MenuItem("Uncheck all shown", () => _vm.AllCategoriesChecked = false));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Order rows by instance", () => _vm.SortByType = false, isChecked: !_vm.SortByType, tooltip: "Export rows sorted by family, then element"));
        menu.Items.Add(MenuItem("Order rows by type", () => _vm.SortByType = true, isChecked: _vm.SortByType, tooltip: "Export rows grouped by type"));
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void ParamList_PreviewMouseRightButtonUp(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        if (FindAncestor<ListBoxItem>(e.OriginalSource) is not { DataContext: ParamRow row } item) return;
        if (!item.IsSelected) { list.SelectedItems.Clear(); item.IsSelected = true; }
        var rows = list.SelectedItems.OfType<ParamRow>().ToList();
        var isAvailable = list == AvailableList;
        var shared = rows.Where(r => r.Info.Origin == ParamOrigin.Shared).ToList();

        var menu = NewMenu();
        menu.Items.Add(isAvailable
            ? MenuItem("Add", () => _vm.AddCommand.Execute(AvailableList.SelectedItems), gesture: "Enter")
            : MenuItem("Remove", () => _vm.RemoveCommand.Execute(SelectedList.SelectedItems), gesture: "Del"));
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem(rows.Count == 1 ? "Copy name" : "Copy names",
            () => CopyText(string.Join(Environment.NewLine, rows.Select(r => r.Name)))));
        menu.Items.Add(MenuItem(shared.Count <= 1 ? "Copy GUID" : "Copy GUIDs",
            () => CopyText(string.Join(Environment.NewLine, shared.Select(r => r.Info.Key.Id))),
            enabled: shared.Count > 0, tooltip: shared.Count > 0 ? null : "Only shared parameters have a GUID"));
        menu.Items.Add(MenuItem("Show elements missing it", () => _ = _vm.SelectElementsMissingAsync(row),
            enabled: rows.Count == 1 && row.IsPartial,
            tooltip: row.IsPartial ? "Selects them in Revit" : "Every element in scope has this parameter"));
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void Guide_Click(object sender, RoutedEventArgs e) { HelpPopup.IsOpen = false; DocumentLink.UI.HelpGuide.Open("excel-sync"); }

    private void ProjectStandards_Click(object sender, RoutedEventArgs e)
    {
        var menu = NewMenu();
        menu.Items.Add(MenuItem("Export project standards…", () => _ = _vm.ExportObjectStylesAsync(), tooltip: "Object Styles, Line Styles and Families in one workbook"));
        menu.Items.Add(MenuItem("Import project standards…", () => _ = _vm.ImportObjectStylesAsync(), tooltip: "Writes changed Object Styles and Line Styles; new Line Styles rows are created"));
        OpenBelow(menu, (UIElement)sender);
    }

    private static void CopyText(string text)
    {
        try { Clipboard.SetText(text); }
        catch (Exception ex) { Log.Error("Clipboard copy failed", ex); }
    }

    /// <summary>Menus are built in code; they share the window's resources so they follow the theme.</summary>
    private ContextMenu NewMenu() => new() { Resources = Resources, PlacementTarget = this };

    private static void OpenBelow(ContextMenu menu, UIElement target)
    {
        menu.PlacementTarget = target;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private static MenuItem MenuItem(string header, Action action, bool enabled = true, string? gesture = null,
        bool? isChecked = null, string? tooltip = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, InputGestureText = gesture ?? "", IsChecked = isChecked == true };
        if (tooltip is not null)
        {
            item.ToolTip = tooltip;
            ToolTipService.SetShowOnDisabled(item, true);
        }
        item.Click += (_, _) => action();
        return item;
    }

    // ---------- Drag & drop (Available → Selected adds, Selected → Available removes, inside Selected reorders) ----------

    private void List_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        var list = (ListBox)sender;
        _dragSource = null;
        _pendingSingleSelect = null;
        if (FindAncestor<ListBoxItem>(e.OriginalSource) is not { DataContext: ParamRow row } item) return;
        _dragStart = e.GetPosition(this);
        _dragSource = list;

        // Keep a multi-selection when pressing on one of its rows, so the whole selection can be dragged.
        if (e.ClickCount == 1 && item.IsSelected && list.SelectedItems.Count > 1 && Keyboard.Modifiers == ModifierKeys.None)
        {
            _pendingSingleSelect = row;
            e.Handled = true;
        }
    }

    private void List_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Plain click on a row of a multi-selection without dragging: select just that row.
        if (_pendingSingleSelect is { } row && sender is ListBox list)
        {
            list.SelectedItems.Clear();
            list.SelectedItem = row;
        }
        _pendingSingleSelect = null;
        _dragSource = null;
    }

    private void List_PreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed || _dragSource != sender) return;
        var d = e.GetPosition(this) - _dragStart;
        if (Math.Abs(d.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(d.Y) < SystemParameters.MinimumVerticalDragDistance) return;

        var list = (ListBox)sender;
        var rows = InListOrder(list);
        _pendingSingleSelect = null;
        _dragSource = null;
        if (rows.Count == 0) return;
        var data = new DataObject(DragFormat, rows);
        data.SetData("Source", list.Name);
        DragDrop.DoDragDrop(list, data, DragDropEffects.Move);
    }

    private void List_DragOver(object sender, DragEventArgs e)
    {
        var source = e.Data.GetData("Source") as string;
        var ok = e.Data.GetDataPresent(DragFormat) &&
                 (sender == SelectedList || source == SelectedList.Name); // nothing to do for Available → Available
        e.Effects = ok ? DragDropEffects.Move : DragDropEffects.None;
        e.Handled = true;
    }

    private void Selected_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DragFormat) is not List<ParamRow> rows) return;
        var index = _vm.Selected.Count;
        if (FindAncestor<ListBoxItem>(e.OriginalSource) is { DataContext: ParamRow target } item)
        {
            index = _vm.Selected.IndexOf(target);
            if (e.GetPosition(item).Y > item.ActualHeight / 2) index++;
        }
        _vm.DropOnSelected(rows, index);
    }

    private void Available_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData("Source") as string == SelectedList.Name && e.Data.GetData(DragFormat) is List<ParamRow> rows)
            _vm.RemoveSelectedRows(rows);
    }

    /// <summary>The list's selected rows in display order (not click order).</summary>
    private static List<ParamRow> InListOrder(ListBox list)
    {
        var selected = new HashSet<object>(list.SelectedItems.Cast<object>());
        return list.Items.Cast<object>().Where(selected.Contains).OfType<ParamRow>().ToList();
    }

    // ---------- Visual-tree helpers ----------

    /// <summary>True when the click hit a list row (not the scrollbar or a group header).</summary>
    private static bool IsOnItem(object source)
    {
        for (var d = source as DependencyObject; d is not null; d = TreeParent(d))
        {
            if (d is ListBoxItem) return true;
            if (d is ScrollBar or GroupItem) return false;
        }
        return false;
    }

    private static T? FindAncestor<T>(object source) where T : DependencyObject
    {
        for (var d = source as DependencyObject; d is not null; d = TreeParent(d))
            if (d is T t) return t;
        return null;
    }

    // A Run is not a Visual, so walk its logical parent until we are back in the visual tree.
    private static DependencyObject? TreeParent(DependencyObject d) =>
        d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
}
