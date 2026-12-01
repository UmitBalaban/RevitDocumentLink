using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using DocumentLink.Infrastructure;

namespace DocumentLink.UI;

/// <summary>
/// The user guide shipped with the add-in: &lt;add-in folder&gt;\Help\Tessera User Guide.html. Opened at a section
/// (an anchor such as "excel-sync"); the shell drops #anchors on file paths, so a tiny redirect page is opened instead.
/// </summary>
public static class HelpGuide
{
    public const string FileName = "Tessera User Guide.html";

    public static string Path =>
        System.IO.Path.Combine(System.IO.Path.GetDirectoryName(typeof(HelpGuide).Assembly.Location) ?? "", "Help", FileName);

    public static void Open(string section = "")
    {
        try
        {
            if (!File.Exists(Path)) { MessageBox.Show($"The user guide was not found:\n{Path}", "Tessera"); return; }
            var target = new Uri(Path).AbsoluteUri + (section.Length > 0 ? "#" + section : "");
            var redirect = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Tessera-help.html");
            File.WriteAllText(redirect, $"<!doctype html><meta charset=\"utf-8\"><meta http-equiv=\"refresh\" content=\"0;url={target}\"><title>Tessera help</title>");
            Process.Start(new ProcessStartInfo(redirect) { UseShellExecute = true });
        }
        catch (Exception ex) { Log.Error("Opening the user guide failed", ex); }
    }
}

/// <summary>"?" button for a window's title bar: opens the user guide at <see cref="Section"/>.</summary>
public sealed class HelpButton : Button
{
    public string Section { get; set; } = "";

    public HelpButton()
    {
        Content = "";
        ToolTip = "User guide";
        VerticalAlignment = VerticalAlignment.Center;
        Margin = new Thickness(0, 0, 8, 0);
        Loaded += (_, _) => { if (TryFindResource("PbIcon") is Style s) Style = s; };
        Click += (_, _) => HelpGuide.Open(Section);
        System.Windows.Shell.WindowChrome.SetIsHitTestVisibleInChrome(this, true);
    }
}
