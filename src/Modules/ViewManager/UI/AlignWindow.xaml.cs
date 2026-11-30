using System.Windows;
using DocumentLink.Infrastructure;
using DocumentLink.UI;

namespace DocumentLink.ViewManager.UI;

public partial class AlignWindow : Window
{
    private readonly AlignViewModel _vm = new();

    public AlignWindow()
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Title = $"DocumentLink {AddinInfo.Version} – Align Views (Revit {AddinInfo.RevitVersion})";
        TitleText.Text = $"Align Views · {AddinInfo.Version}";
        _vm.Owner = () => this;
        DataContext = _vm;
        Loaded += async (_, _) => await _vm.LoadAsync();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
