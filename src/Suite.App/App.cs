using Autodesk.Revit.UI;
using Autodesk.Revit.UI.Events;
using DocumentLink.Infrastructure;

namespace DocumentLink;

/// <summary>Revit entry point: hosts the ExternalEvent used by RevitTask and lets every module build its panel on the Tessera tab.</summary>
public class App : IExternalApplication
{
    public const string TabName = AddinInfo.ProductName;

    /// <summary>All modules, in ribbon order. Later modules (Parameters, Views, Sheets, Families) are added here.</summary>
    private static readonly IModule[] Modules = { new ExcelSyncModule(), new ParamManager.ParamManagerModule(), new ViewManager.ViewManagerModule(), new SheetBuilder.SheetBuilderModule(), new FamilyManager.FamilyManagerModule() };

    public Result OnStartup(UIControlledApplication application)
    {
        try
        {
            AppFolders.MigrateOldFolder(); // DocumentLink -> Tessera (1.0): keep settings, profiles and logs
            RevitTask.Initialize();
            var dark = Compat.IsDarkTheme();
            UI.ThemeManager.SetRevitTheme(dark);
            foreach (var m in Modules)
            {
                try
                {
                    m.CreateRibbon(application, TabName);
                    m.ApplyTheme(dark);
                }
                catch (Exception ex)
                {
                    Log.Error($"Module {m.Name} failed to start", ex);
                }
            }
#if !REVIT2023
            application.ThemeChanged += OnThemeChanged;
#endif
            Log.Info($"Tessera {AddinInfo.Version} started (build for Revit {AddinInfo.RevitVersion}, running in Revit {application.ControlledApplication.VersionNumber}); modules: {string.Join(", ", Modules.Select(m => m.Name))}");
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Log.Error("Startup failed", ex);
            return Result.Failed;
        }
    }

    public Result OnShutdown(UIControlledApplication application)
    {
#if !REVIT2023
        application.ThemeChanged -= OnThemeChanged;
#endif
        return Result.Succeeded;
    }

#if !REVIT2023
    private static void OnThemeChanged(object? sender, ThemeChangedEventArgs e)
    {
        var dark = Compat.IsDarkTheme();
        foreach (var m in Modules) m.ApplyTheme(dark);
        UI.ThemeManager.SetRevitTheme(dark);
    }
#endif
}
