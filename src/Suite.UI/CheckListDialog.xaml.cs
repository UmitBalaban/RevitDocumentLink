using System.ComponentModel;
using System.Windows;
using System.Windows.Data;

namespace DocumentLink.UI;

/// <summary>Themed multi-select list with search (e.g. which parameter columns to show). Returns null when cancelled.</summary>
public partial class CheckListDialog : Window
{
    public sealed class Item : INotifyPropertyChanged
    {
        private bool _isChecked;
        public string Label { get; init; } = "";
        public bool IsChecked { get => _isChecked; set { _isChecked = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsChecked))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private readonly List<Item> _items;
    private readonly ICollectionView _view;
    private bool _ok;

    private CheckListDialog(IEnumerable<string> items, ICollection<string> selected)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        _items = items.Select(i => new Item { Label = i, IsChecked = selected.Contains(i) }).ToList();
        _view = new ListCollectionView(_items) { Filter = o => SearchBox.Text.Length == 0 || ((Item)o).Label.IndexOf(SearchBox.Text, StringComparison.OrdinalIgnoreCase) >= 0 };
        List.ItemsSource = _view;
        UpdateCount();
        Loaded += (_, _) => SearchBox.Focus();
    }

    public static List<string>? Ask(Window? owner, string heading, IEnumerable<string> items, ICollection<string> selected)
    {
        var dlg = new CheckListDialog(items, selected) { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.Heading.Text = heading;
        dlg.ShowDialog();
        return dlg._ok ? dlg._items.Where(i => i.IsChecked).Select(i => i.Label).ToList() : null;
    }

    private void UpdateCount() => Count.Text = $"{_items.Count(i => i.IsChecked)} of {_items.Count} selected";
    private void Item_Changed(object sender, RoutedEventArgs e) => UpdateCount();
    private void Search_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e) => _view.Refresh();
    private void Ok_Click(object sender, RoutedEventArgs e) { _ok = true; Close(); }
}
