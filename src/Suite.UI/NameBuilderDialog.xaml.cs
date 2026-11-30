using System.Collections.ObjectModel;
using System.Windows;
using DocumentLink.Core.Naming;

namespace DocumentLink.UI;

/// <summary>
/// Name / number builder (docs/suite/50 cl. 3): fields, fixed text and a counter in any order, with a live preview of the
/// first rows. Shared by Views, Sheets and Families; the caller supplies the field names and the values per row.
/// </summary>
public partial class NameBuilderDialog : Window
{
    private readonly ObservableCollection<NameToken> _tokens = new();
    private readonly Func<int, Func<string, string?>> _row;
    private readonly int _count;

    private NameBuilderDialog(string heading, IReadOnlyList<string> fields, int count, Func<int, Func<string, string?>> row, NameRecipe? start)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Heading.Text = heading;
        FieldBox.ItemsSource = fields;
        FieldBox.SelectedIndex = fields.Count > 0 ? 0 : -1;
        _row = row;
        _count = count;
        foreach (var t in start?.Tokens ?? new List<NameToken>()) _tokens.Add(t);
        Tokens.ItemsSource = _tokens;
        _tokens.CollectionChanged += (_, _) => Refresh();
        Refresh();
    }

    /// <summary>Returns the recipe, or null when cancelled. <paramref name="row"/>(i) gives the field values of the i-th row.</summary>
    public static NameRecipe? Ask(Window? owner, string heading, IReadOnlyList<string> fields, int count,
        Func<int, Func<string, string?>> row, NameRecipe? start = null)
    {
        var d = new NameBuilderDialog(heading, fields, count, row, start) { Owner = owner };
        return d.ShowDialog() == true ? new NameRecipe { Tokens = d._tokens.ToList() } : null;
    }

    private void Refresh()
    {
        var recipe = new NameRecipe { Tokens = _tokens.ToList() };
        var lines = Enumerable.Range(0, Math.Min(_count, 5)).Select(i => recipe.Build(_row(i), i)).ToList();
        var empty = Enumerable.Range(0, _count).Count(i => recipe.Build(_row(i), i).Length == 0);
        Preview.Text = _tokens.Count == 0 ? "Add fields, text and a counter."
            : string.Join("\n", lines) + (_count > 5 ? $"\n… {_count} names" : "") + (empty > 0 ? $"\n⚠ {empty} names would be empty" : "");
        OkButton.IsEnabled = _tokens.Count > 0 && empty == 0;
    }

    private void AddField_Click(object sender, RoutedEventArgs e)
    {
        if (FieldBox.SelectedItem is string f) _tokens.Add(new NameToken { Kind = TokenKind.Field, Value = f });
    }

    private void AddText_Click(object sender, RoutedEventArgs e)
    {
        if (TextBox.Text.Length > 0) _tokens.Add(new NameToken { Kind = TokenKind.Text, Value = TextBox.Text });
    }

    private void AddCounter_Click(object sender, RoutedEventArgs e)
    {
        int.TryParse(StartBox.Text, out var start);
        int.TryParse(StepBox.Text, out var step);
        int.TryParse(DigitsBox.Text, out var digits);
        _tokens.Add(new NameToken { Kind = TokenKind.Counter, Start = start, Step = step == 0 ? 1 : step, Digits = Math.Max(0, digits) });
    }

    private void Move(int delta)
    {
        var i = Tokens.SelectedIndex;
        var j = i + delta;
        if (i < 0 || j < 0 || j >= _tokens.Count) return;
        _tokens.Move(i, j);
        Tokens.SelectedIndex = j;
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Tokens.SelectedIndex >= 0) _tokens.RemoveAt(Tokens.SelectedIndex);
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
