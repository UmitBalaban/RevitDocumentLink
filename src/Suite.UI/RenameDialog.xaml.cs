using System.Windows;
using DocumentLink.Core.Naming;

namespace DocumentLink.UI;

/// <summary>Batch rename (prefix, suffix, find → replace) with a live preview of the first names. Shared by all modules.</summary>
public partial class RenameDialog : Window
{
    private readonly IReadOnlyList<string> _names;
    private RenameRule? _rule;

    private RenameDialog(string heading, IReadOnlyList<string> names)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Heading.Text = heading;
        _names = names;
        Changed(this, new RoutedEventArgs());
        Loaded += (_, _) => PrefixBox.Focus();
    }

    /// <summary>Returns the rule, or null when cancelled.</summary>
    public static RenameRule? Ask(Window? owner, string heading, IReadOnlyList<string> names)
    {
        var d = new RenameDialog(heading, names) { Owner = owner };
        return d.ShowDialog() == true ? d._rule : null;
    }

    private void Changed(object sender, RoutedEventArgs e)
    {
        if (Preview is null) return;
        _rule = new RenameRule
        {
            Prefix = PrefixBox.Text, Suffix = SuffixBox.Text, Find = FindBox.Text, Replace = ReplaceBox.Text,
            UseRegex = RegexBox.IsChecked == true, MatchCase = CaseBox.IsChecked == true,
        };
        try
        {
            var sample = _names.Take(3).Select(n => $"{n}  →  {_rule.Apply(n)}");
            var changed = _names.Count(n => _rule.Apply(n) != n);
            Preview.Text = $"{changed} of {_names.Count} names change\n" + string.Join("\n", sample);
            OkButton.IsEnabled = changed > 0;
        }
        catch (ArgumentException ex)
        {
            Preview.Text = "Invalid regular expression: " + ex.Message;
            OkButton.IsEnabled = false;
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
