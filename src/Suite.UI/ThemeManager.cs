using System.Windows;
using DocumentLink.Infrastructure;

namespace DocumentLink.UI;

/// <summary>
/// Swaps the Colors.Light / Colors.Dark dictionary of our windows. Styles use DynamicResource, so a swap
/// recolours an open window. The theme follows Revit (App reports it via <see cref="SetRevitTheme"/>)
/// unless the user picked Light or Dark in the title bar (stored in settings).
/// </summary>
public static class ThemeManager
{
    public const string FollowRevit = "Revit";
    private const string ColorsPath = "/DocumentLink.UI;component/Theme/Colors.";
    private static readonly List<Window> Windows = new();
    private static bool _revitIsDark;

    public static bool IsDark => Mode switch
    {
        "Light" => false,
        "Dark" => true,
        _ => _revitIsDark,
    };

    /// <summary>"Revit", "Light" or "Dark".</summary>
    public static string Mode => SettingsStore.Current.Theme;

    /// <summary>Raised after the theme has been applied to all registered windows.</summary>
    public static event Action? ThemeChanged;

    /// <summary>Applies the current theme to the window and re-applies it on every theme change until it closes.</summary>
    public static void Register(Window window)
    {
        Apply(window, IsDark);
        WindowFit.Register(window); // every window registers here, so sizing to the screen is applied once for all
        Windows.Add(window);
        window.Closed += (_, _) => Windows.Remove(window);
    }

    public static void SetRevitTheme(bool dark)
    {
        _revitIsDark = dark;
        ApplyAll();
    }

    public static void SetMode(string mode)
    {
        SettingsStore.Current.Theme = mode;
        SettingsStore.Save();
        ApplyAll();
    }

    private static void ApplyAll()
    {
        foreach (var w in Windows.ToList()) Apply(w, IsDark);
        ThemeChanged?.Invoke();
    }

    private static void Apply(FrameworkElement root, bool dark)
    {
        var dicts = root.Resources.MergedDictionaries;
        var uri = new Uri(ColorsPath + (dark ? "Dark" : "Light") + ".xaml", UriKind.Relative);
        var current = dicts.FirstOrDefault(d => d.Source?.OriginalString.StartsWith(ColorsPath, StringComparison.Ordinal) == true);
        if (current?.Source?.OriginalString == uri.OriginalString) return;

        var index = current is null ? 0 : dicts.IndexOf(current);
        if (current is not null) dicts.Remove(current);
        dicts.Insert(index, new ResourceDictionary { Source = uri });
    }
}
