using System.Windows;
using System.Windows.Input;
using DocumentLink.Core.Models;
using DocumentLink.UI.ViewModels;

namespace DocumentLink.UI;

public partial class ChangesWindow : Window
{
    public ChangesWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is ChangesViewModel old) old.CloseRequested -= Close;
            if (e.NewValue is ChangesViewModel vm) vm.CloseRequested += Close;
        };
    }

    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ChangesViewModel vm && vm.SelectedCount == 0)
        {
            MessageBox.Show(this, "No applicable changes are selected.", "DocumentLink");
            return;
        }
        DialogResult = true;
    }

    /// <summary>Space ticks / unticks the highlighted rows.</summary>
    private void Grid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Space) return;
        var rows = Grid.SelectedItems.OfType<CellChange>().Where(c => c.CanSelect).ToList();
        if (rows.Count == 0) return;
        var check = !rows.All(c => c.IsSelected);
        foreach (var c in rows) c.IsSelected = check;
        e.Handled = true;
    }
}
