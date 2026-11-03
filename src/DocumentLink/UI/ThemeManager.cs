using System.Windows;

namespace DocumentLink.UI;

/// <summary>
/// Swaps the Colors.Light / Colors.Dark dictionary of our windows. Styles use DynamicResource, so a swap
/// recolours an open window. App updates <see cref="IsDark"/> from Revit's theme (Compat.IsDarkTheme).
/// </summary>
public static class ThemeManager
{
    private const string ColorsPath = "/DocumentLink;component/UI/Theme/Colors.";
    private static readonly List<Window> Windows = new();

    public static bool IsDark { get; private set; }

    /// <summary>Raised after the theme has been applied to all registered windows.</summary>
    public static event Action? ThemeChanged;

    /// <summary>Applies the current theme to the window and re-applies it on every theme change until it closes.</summary>
    public static void Register(Window window)
    {
        Apply(window, IsDark);
        Windows.Add(window);
        window.Closed += (_, _) => Windows.Remove(window);
    }

    public static void SetTheme(bool dark)
    {
        IsDark = dark;
        foreach (var w in Windows.ToList()) Apply(w, dark);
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
