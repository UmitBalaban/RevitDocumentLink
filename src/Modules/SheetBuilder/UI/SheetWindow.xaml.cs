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
    private readonly SheetsViewModel _placeholders = new(placeholders: true);
    /// <summary>The model the shared sheet table shows: <see cref="_vm"/> (Sheets tab) or <see cref="_placeholders"/>.</summary>
    private SheetsViewModel _active;
    private readonly List<DataGridColumn> _paramColumns = new();

    public SheetWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Sheets (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Sheets · {AddinInfo.Version}";
        _active = _vm;
        foreach (var m in new[] { _vm, _placeholders })
        {
            var model = m;
            model.Owner = () => this;
            model.ColumnsChanged += () => { if (_active == model) BuildParamColumns(); };
            model.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(SheetsViewModel.NameLocked) && _active == model) NameColumn.IsReadOnly = model.NameLocked; };
        }
        _placeholders.TemplateSheets = () => _vm.Rows.Where(r => !r.IsNew).Select(r => r.Info).ToList();
        // Converted placeholders are sheets now; new sheets take numbers placeholders can't use.
        _placeholders.Applied += async () => { if (_vm.PendingCount == 0) await _vm.LoadAsync(); if (_vm.SheetViews.PendingCount == 0) await _vm.SheetViews.LoadAsync(); };
        _vm.Applied += async () => { if (_placeholders.PendingCount == 0) await _placeholders.LoadAsync(); };
        DataContext = _vm;
        Loaded += async (_, _) =>
        {
            if (!RevitTask.IsReady) return;
            await LoadAllAsync();
        };
        async Task LoadAllAsync()
        {
            await _vm.LoadAsync();
            await _vm.SheetViews.LoadAsync();
            await _vm.Revisions.LoadAsync();
            await _placeholders.LoadAsync();
            Profiles.LoadLast();
        }
        _vm.Revisions.RevisionsChanged += BuildRevisionColumns;
        Profiles.Attach("Sheets", CaptureProfile, async p => await ApplyProfileAsync(p));
        // The sheet table and the bottom Apply bar serve the Sheets and the Placeholders tab; the other tabs have their own.
        Tabs.SelectionChanged += (_, e) =>
        {
            if (e.OriginalSource != Tabs) return;
            var index = Tabs.SelectedIndex;
            BottomBar.Visibility = index is 0 or 3 ? Visibility.Visible : Visibility.Collapsed;
            if (index is 0 or 3) Show(index == 3 ? _placeholders : _vm, index == 3 ? PlaceholdersTab : (TabItem)Tabs.Items[0]);
        };
        StateChanged += (_, _) => MaximizeButton.Content = WindowState == WindowState.Maximized ? "" : "";
    }

    private ModuleProfile CaptureProfile()
    {
        var p = new ModuleProfile();
        _vm.CaptureProfile(p);
        _placeholders.CaptureProfile(p);
        var o = SheetCopyDialog.LastOptions;
        p.Values["Copy.Views"] = o.Views;
        p.Values["Copy.KeepLegends"] = o.KeepLegends.ToString();
        p.Values["Copy.KeepSchedules"] = o.KeepSchedules.ToString();
        p.Values["Copy.TitleBlockValues"] = o.CopyTitleBlockValues.ToString();
        p.Values["Copy.Revisions"] = o.CopyRevisions.ToString();
        p.Values["ViewsOnSheets.DuplicateIfPlaced"] = _vm.SheetViews.DuplicateIfPlaced.ToString();
        return p;
    }

    private async Task ApplyProfileAsync(ModuleProfile p)
    {
        var o = SheetCopyDialog.LastOptions;
        SheetCopyDialog.LastOptions = new Core.Models.SheetCopyOptions
        {
            Views = p.Get("Copy.Views", o.Views), KeepLegends = p.GetBool("Copy.KeepLegends", o.KeepLegends),
            KeepSchedules = p.GetBool("Copy.KeepSchedules", o.KeepSchedules), CopyTitleBlockValues = p.GetBool("Copy.TitleBlockValues", o.CopyTitleBlockValues),
            CopyRevisions = p.GetBool("Copy.Revisions", o.CopyRevisions),
        };
        _vm.SheetViews.DuplicateIfPlaced = p.GetBool("ViewsOnSheets.DuplicateIfPlaced", _vm.SheetViews.DuplicateIfPlaced);
        await _vm.ApplyProfileAsync(p);
        await _placeholders.ApplyProfileAsync(p);
        _vm.Status = $"Profile '{p.Name}' loaded.";
    }

    /// <summary>Moves the shared sheet table into <paramref name="tab"/> and binds it (and the bottom bar) to <paramref name="model"/>.</summary>
    private void Show(SheetsViewModel model, TabItem tab)
    {
        if (SheetsContent.Parent is TabItem old && old != tab) { old.Content = null; tab.Content = SheetsContent; }
        _active = model;
        SheetsContent.DataContext = model;
        BottomBar.DataContext = model;
        var sheetsOnly = model.IsSheets ? Visibility.Visible : Visibility.Collapsed;
        TitleBlockColumn.Visibility = ViewsColumn.Visibility = RevisionsColumn.Visibility = sheetsOnly;
        NameColumn.IsReadOnly = model.NameLocked;
        BuildParamColumns();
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
        foreach (var name in _active.Columns)
        {
            var readOnly = _active.Rows.Where(r => r.HasParam(name)).All(r => r.Info.ReadOnly.Contains(name));
            var col = new DataGridTextColumn
            {
                Header = name, Width = 130, IsReadOnly = readOnly, SortMemberPath = $"[{name}]",
                Binding = new Binding($"[{name}]") { UpdateSourceTrigger = UpdateSourceTrigger.LostFocus },
            };
            Grid.Columns.Insert(at++, col);
            _paramColumns.Add(col);
        }
    }

    /// <summary>Right-click on a column header: parameter columns, or remove this one (the row menu stays for cells).</summary>
    private void Grid_HeaderRightClick(object sender, MouseButtonEventArgs e)
    {
        DependencyObject? d = e.OriginalSource as DependencyObject;
        while (d is not null and not System.Windows.Controls.Primitives.DataGridColumnHeader) d = System.Windows.Media.VisualTreeHelper.GetParent(d);
        if (d is not System.Windows.Controls.Primitives.DataGridColumnHeader header) return;
        var menu = new ContextMenu { Resources = Resources, PlacementTarget = header };
        var add = new MenuItem { Header = "Parameter columns…" };
        add.Click += (_, _) => _active.ChooseColumnsCommand.Execute(null);
        menu.Items.Add(add);
        if (header.Column is { } col && _paramColumns.Contains(col))
        {
            var name = (string)col.Header;
            var remove = new MenuItem { Header = $"Remove '{name}' column" };
            remove.Click += async (_, _) => await _active.SetColumnsAsync(_active.Columns.Where(c => c != name).ToList());
            menu.Items.Add(remove);
        }
        menu.IsOpen = true;
        e.Handled = true;
    }

    private void Grid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _active.SetSelection(Grid.SelectedItems.OfType<SheetRow>());
    private void SheetViewsGrid_SelectionChanged(object sender, SelectionChangedEventArgs e) => _vm.SheetViews.SetSelection(SheetViewsGrid.SelectedItems.OfType<SheetViewRow>());

    /// <summary>Double-click on read-only text opens the sheet.</summary>
    private void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is TextBlock { DataContext: SheetRow } && Grid.CurrentColumn?.IsReadOnly == true && _active.IsSheets) _active.OpenSheetCommand.Execute(null);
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
        var pending = _vm.PendingCount + _vm.SheetViews.PendingCount + _vm.Revisions.PendingCount + _placeholders.PendingCount;
        if (pending > 0 &&
            MessageBox.Show(this, $"{pending} staged changes are not applied. Close anyway?", "DocumentLink",
                MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        Close();
    }
}
