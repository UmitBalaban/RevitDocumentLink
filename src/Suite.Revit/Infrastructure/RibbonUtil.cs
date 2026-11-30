using System.Windows.Media.Imaging;
using Autodesk.Revit.UI;

namespace DocumentLink.Infrastructure;

/// <summary>Ribbon helpers shared by all modules.</summary>
public static class RibbonUtil
{
    /// <summary>Returns the panel <paramref name="panelName"/> on <paramref name="tabName"/>, creating tab and panel when missing.</summary>
    public static RibbonPanel GetOrCreatePanel(UIControlledApplication app, string tabName, string panelName)
    {
        try { app.CreateRibbonTab(tabName); }
        catch (Autodesk.Revit.Exceptions.ArgumentException) { /* tab already exists */ }
        foreach (var p in app.GetRibbonPanels(tabName))
            if (p.Name == panelName) return p;
        return app.CreateRibbonPanel(tabName, panelName);
    }

    /// <summary>Sets the 16/32 px images of <paramref name="button"/> from "prefix_light|dark_16|32.png" resources in <paramref name="assemblyName"/>.</summary>
    public static void ApplyIcons(PushButton? button, string assemblyName, string folderAndPrefix, bool dark)
    {
        if (button is null) return;
        var theme = dark ? "dark" : "light";
        button.LargeImage = LoadIcon(assemblyName, $"{folderAndPrefix}_{theme}_32.png");
        button.Image = LoadIcon(assemblyName, $"{folderAndPrefix}_{theme}_16.png");
    }

    public static BitmapImage? LoadIcon(string assemblyName, string path)
    {
        try
        {
            return new BitmapImage(new Uri($"pack://application:,,,/{assemblyName};component/{path}", UriKind.Absolute));
        }
        catch (Exception ex)
        {
            Log.Error($"Icon {assemblyName}/{path} not loaded", ex);
            return null;
        }
    }
}
