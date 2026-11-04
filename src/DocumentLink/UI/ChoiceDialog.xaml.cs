using System.Windows;
using System.Windows.Controls;

namespace DocumentLink.UI;

/// <summary>Themed question with custom buttons, optionally with a text field. Returns the clicked button, or -1 when closed.</summary>
public partial class ChoiceDialog : Window
{
    private int _choice = -1;
    /// <summary>Text mode: returns an error message for invalid input, null when the input can be accepted.</summary>
    private Func<string, string?>? _validate;

    private ChoiceDialog()
    {
        InitializeComponent();
        ThemeManager.Register(this);
    }

    /// <param name="buttons">Captions; the first one is the primary (accent) button; "Cancel" / "Close" also answer Esc.</param>
    public static int Ask(Window? owner, string heading, string message, params string[] buttons) =>
        Create(owner, heading, message, buttons).Run();

    /// <summary>Asks for a text (e.g. a profile name). Returns null when cancelled.</summary>
    public static string? AskText(Window? owner, string heading, string message, string initial, string okCaption,
        Func<string, string?> validate)
    {
        var dlg = Create(owner, heading, message, new[] { okCaption, "Cancel" });
        dlg._validate = validate;
        dlg.Input.Text = initial;
        dlg.Input.Visibility = Visibility.Visible;
        dlg.Input.TextChanged += (_, _) => dlg.InputError.Visibility = Visibility.Collapsed;
        dlg.Loaded += (_, _) => { dlg.Input.Focus(); dlg.Input.SelectAll(); };
        return dlg.Run() == 0 ? dlg.Input.Text.Trim() : null;
    }

    private static ChoiceDialog Create(Window? owner, string heading, string message, string[] buttons)
    {
        var dlg = new ChoiceDialog { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.Heading.Text = heading;
        dlg.Message.Text = message;
        dlg.Message.Visibility = string.IsNullOrEmpty(message) ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < buttons.Length; i++)
        {
            var index = i;
            var b = new Button
            {
                Content = buttons[i],
                Style = (Style)dlg.FindResource(i == 0 ? "PbPrimary" : "PbButton"),
                Margin = new Thickness(6, 0, 0, 0),
                IsDefault = i == 0,
                IsCancel = buttons[i] is "Cancel" or "Close",
            };
            b.Click += (_, _) => dlg.Choose(index);
            dlg.Buttons.Children.Add(b);
        }
        return dlg;
    }

    private void Choose(int index)
    {
        if (index == 0 && _validate is not null && _validate(Input.Text.Trim()) is { } error)
        {
            InputError.Text = error;
            InputError.Visibility = Visibility.Visible;
            Input.Focus();
            return;
        }
        _choice = index;
        Close();
    }

    private int Run()
    {
        ShowDialog();
        return _choice;
    }
}
