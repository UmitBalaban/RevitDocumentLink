using System.Windows;
using System.Windows.Controls;

namespace DocumentLink.UI;

/// <summary>Themed question with custom buttons. Returns the index of the clicked button, or -1 when closed.</summary>
public partial class ChoiceDialog : Window
{
    private int _choice = -1;

    private ChoiceDialog()
    {
        InitializeComponent();
        ThemeManager.Register(this);
    }

    /// <param name="buttons">Captions; the first one is the primary (accent) button; "Cancel" / "Close" also answer Esc.</param>
    public static int Ask(Window? owner, string heading, string message, params string[] buttons)
    {
        var dlg = new ChoiceDialog { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.Heading.Text = heading;
        dlg.Message.Text = message;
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
            b.Click += (_, _) => { dlg._choice = index; dlg.Close(); };
            dlg.Buttons.Children.Add(b);
        }
        dlg.ShowDialog();
        return dlg._choice;
    }
}
