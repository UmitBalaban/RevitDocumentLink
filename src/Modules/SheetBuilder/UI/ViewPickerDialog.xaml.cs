using System.ComponentModel;
using System.Windows;
using System.Windows.Data;
using DocumentLink.Core.Models;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

/// <summary>Pick views to place: view type filter, "hide views already on a sheet", search (docs/suite/10 cl. 2).</summary>
public partial class ViewPickerDialog : Window
{
    public sealed class Item : INotifyPropertyChanged
    {
        private bool _isChecked;
        public required PlaceableView View { get; init; }
        public string OnSheet { get; init; } = "";
        public bool IsChecked { get => _isChecked; set { _isChecked = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private const string AllTypes = "All view types";
    private readonly List<Item> _items;
    private readonly ICollectionView _view;
    private bool _ok;

    private ViewPickerDialog(IReadOnlyList<PlaceableView> views, IReadOnlyDictionary<long, List<string>> placedOn)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        _items = views.OrderBy(v => v.ViewType).ThenBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(v => new Item { View = v, OnSheet = placedOn.TryGetValue(v.Id, out var s) ? string.Join(", ", s) : "" }).ToList();
        TypeBox.ItemsSource = new[] { AllTypes }.Concat(views.Select(v => v.ViewType).Distinct().OrderBy(t => t)).ToList();
        TypeBox.SelectedIndex = 0;
        _view = new ListCollectionView(_items) { Filter = Keep };
        List.ItemsSource = _view;
        UpdateCount();
        Loaded += (_, _) => SearchBox.Focus();
    }

    private bool Keep(object o)
    {
        var i = (Item)o;
        if (TypeBox.SelectedItem is string t && t != AllTypes && i.View.ViewType != t) return false;
        if (HidePlaced.IsChecked == true && i.OnSheet.Length > 0 && !ViewKind.CanRepeat(i.View.Kind) && !i.IsChecked) return false;
        var q = SearchBox.Text.Trim();
        return q.Length == 0 || i.View.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    /// <returns>Checked view ids (in list order), or null when cancelled.</returns>
    public static List<long>? Ask(Window? owner, string heading, IReadOnlyList<PlaceableView> views, IReadOnlyDictionary<long, List<string>> placedOn)
    {
        var dlg = new ViewPickerDialog(views, placedOn) { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.Heading.Text = heading;
        dlg.ShowDialog();
        return dlg._ok ? dlg._items.Where(i => i.IsChecked).Select(i => i.View.Id).ToList() : null;
    }

    private void UpdateCount() => Count.Text = $"{_items.Count(i => i.IsChecked)} selected · {_view?.Cast<object>().Count() ?? 0} shown";
    private void Item_Changed(object sender, RoutedEventArgs e) => UpdateCount();
    private void Filter_Changed(object sender, RoutedEventArgs e) { if (_view is null) return; _view.Refresh(); UpdateCount(); }
    private void Ok_Click(object sender, RoutedEventArgs e) { _ok = true; Close(); }
}
