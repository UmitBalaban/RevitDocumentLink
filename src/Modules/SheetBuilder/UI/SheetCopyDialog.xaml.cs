using System.Windows;
using DocumentLink.Core.Models;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

/// <summary>What to stage: source sheet (-1 = empty), how many, title block ("" = same as source) and copy options.</summary>
public sealed record SheetCopyRequest(long SourceId, int Count, string TitleBlock, SheetCopyOptions Options);

/// <summary>New sheets from a template sheet, empty sheets, or duplicates of selected sheets (docs/suite/10 cl. 1).</summary>
public partial class SheetCopyDialog : Window
{
    public enum Mode { FromTemplate, Empty, Duplicate, Convert }

    private const string NoTemplate = "<No template – empty sheet>";
    private List<string> AllLabels() => (_mode == Mode.Convert ? new[] { NoTemplate } : Array.Empty<string>()).Concat(_sheets.Select(Label)).ToList();

    private static readonly LabeledId SameAsSource = new("", "<Same as the source sheet>");
    private static SheetCopyOptions _last = new();
    /// <summary>Options the dialog starts with (last used; profiles set them).</summary>
    public static SheetCopyOptions LastOptions { get => _last; set => _last = value; }
    private readonly Mode _mode;
    private readonly IReadOnlyList<SheetInfo> _sheets;
    private SheetCopyRequest? _result;

    private SheetCopyDialog(Mode mode, IReadOnlyList<SheetInfo> sheets, IReadOnlyList<LabeledId> titleBlocks, SheetInfo? preselect)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        _mode = mode;
        _sheets = sheets;
        TemplateList.ItemsSource = AllLabels();
        TemplateList.SelectionChanged += (_, _) => { if (TemplateList.SelectedItem is string s) { _chosen = s; TemplateChosen.Text = "Template: " + s; } };
        if (preselect is not null) TemplateList.SelectedItem = Label(preselect);
        else if (mode == Mode.Convert) TemplateList.SelectedItem = NoTemplate;
        if (TemplateList.SelectedItem is not null) TemplateList.ScrollIntoView(TemplateList.SelectedItem);
        var tbs = mode == Mode.Empty ? titleBlocks.ToList() : new[] { SameAsSource }.Concat(titleBlocks).ToList();
        TitleBlockBox.ItemsSource = tbs;
        TitleBlockBox.SelectedIndex = mode == Mode.Empty && tbs.Count > 1 ? 1 : 0;
        ViewsBox.ItemsSource = ViewCopy.All.Select(ViewCopy.Label).ToList();
        ViewsBox.SelectedItem = ViewCopy.Label(_last.Views);
        LegendsBox.IsChecked = _last.KeepLegends;
        SchedulesBox.IsChecked = _last.KeepSchedules;
        TitleValuesBox.IsChecked = _last.CopyTitleBlockValues;
        RevisionsBox.IsChecked = _last.CopyRevisions;
        if (mode is not (Mode.FromTemplate or Mode.Convert)) { TemplateLabel.Visibility = Visibility.Collapsed; TemplatePanel.Visibility = Visibility.Collapsed; }
        if (mode == Mode.Convert) { CountLabel.Visibility = Visibility.Collapsed; CountBox.Visibility = Visibility.Collapsed; }
        if (mode == Mode.Empty) { ViewsLabel.Visibility = Visibility.Collapsed; ViewsBox.Visibility = Visibility.Collapsed; Options.Visibility = Visibility.Collapsed; }
        Loaded += (_, _) => (mode is Mode.FromTemplate or Mode.Convert ? (UIElement)TemplateSearch : CountBox).Focus();
    }

    private static string Label(SheetInfo s) => $"{s.Number} - {s.Name}";

    /// <summary>The picked template stays chosen while the search filters the list.</summary>
    private string? _chosen;

    private void TemplateSearch_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
    {
        var q = TemplateSearch.Text.Trim();
        TemplateList.ItemsSource = AllLabels().Where(l => q.Length == 0 || l.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0).ToList();
        if (_chosen is not null) TemplateList.SelectedItem = _chosen;
        if (TemplateList.SelectedItem is null && TemplateList.Items.Count == 1) TemplateList.SelectedIndex = 0;
    }

    /// <param name="sheets">Sheets to pick the template from (FromTemplate only).</param>
    public static SheetCopyRequest? Ask(Window? owner, Mode mode, string heading, IReadOnlyList<SheetInfo> sheets, IReadOnlyList<LabeledId> titleBlocks, SheetInfo? preselect = null)
    {
        var dlg = new SheetCopyDialog(mode, sheets, titleBlocks, preselect) { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.Heading.Text = heading;
        dlg.ShowDialog();
        return dlg._result;
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string? error = null;
        long source = -1;
        if (_mode == Mode.Convert && _chosen == NoTemplate) source = -1;
        else if (_mode is Mode.FromTemplate or Mode.Convert)
        {
            var hit = _sheets.FirstOrDefault(s => Label(s) == _chosen);
            if (hit is null) error = "Pick the template sheet from the list.";
            else source = hit.Id;
        }
        var count = 1;
        if (_mode != Mode.Convert && (!int.TryParse(CountBox.Text.Trim(), out count) || count < 1 || count > 500)) error ??= "Number of sheets: 1 to 500.";
        if (error is not null) { Error.Text = error; Error.Visibility = Visibility.Visible; return; }

        var views = ViewCopy.All.FirstOrDefault(v => ViewCopy.Label(v) == (string?)ViewsBox.SelectedItem) ?? ViewCopy.WithDetailing;
        _last = new SheetCopyOptions
        {
            Views = views, KeepLegends = LegendsBox.IsChecked == true, KeepSchedules = SchedulesBox.IsChecked == true,
            CopyTitleBlockValues = TitleValuesBox.IsChecked == true, CopyRevisions = RevisionsBox.IsChecked == true,
        };
        _result = new SheetCopyRequest(source, count, (TitleBlockBox.SelectedItem as LabeledId)?.Id ?? "", _last);
        Close();
    }
}
