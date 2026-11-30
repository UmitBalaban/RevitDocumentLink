using System.Windows;
using System.Windows.Controls;
using DocumentLink.Core.Staging;

namespace DocumentLink.UI;

/// <summary>One report window for every module (docs/suite/50 cl. 7): rows = item, action, result, message; filter by result.</summary>
public partial class ReportWindow : Window
{
    private readonly IReadOnlyList<ReportRow> _rows;

    private ReportWindow(string heading, IReadOnlyList<ReportRow> rows)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        _rows = rows;
        Heading.Text = heading;
        int ok = rows.Count(r => r.Result == ReportResult.Ok), warn = rows.Count(r => r.Result == ReportResult.Warning),
            err = rows.Count(r => r.Result == ReportResult.Error);
        Summary.Text = $"{ok} OK · {warn} warnings · {err} errors";
        Grid.ItemsSource = rows;
        if (err > 0) Filter.SelectedIndex = 0;
    }

    public static void Open(Window? owner, string heading, IReadOnlyList<ReportRow> rows)
    {
        var w = new ReportWindow(heading, rows) { Owner = owner };
        w.ShowDialog();
    }

    private void Filter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (Grid is null) return;
        Grid.ItemsSource = Filter.SelectedIndex switch
        {
            1 => _rows.Where(r => r.Result == ReportResult.Ok).ToList(),
            2 => _rows.Where(r => r.Result == ReportResult.Warning).ToList(),
            3 => _rows.Where(r => r.Result == ReportResult.Error).ToList(),
            _ => _rows,
        };
    }

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        var lines = Grid.Items.OfType<ReportRow>().Select(r => $"{r.Item}\t{r.Action}\t{r.Result}\t{r.Message}");
        try { Clipboard.SetText("Item\tAction\tResult\tMessage\r\n" + string.Join("\r\n", lines)); } catch { /* clipboard busy */ }
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
