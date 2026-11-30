using Autodesk.Revit.UI;

namespace DocumentLink.Infrastructure;

/// <summary>
/// One DocumentLink module (Excel Sync, Sheets, Views, Parameters, Families).
/// Suite.App creates each module once at startup; the module adds its own panel to the DocumentLink tab.
/// </summary>
public interface IModule
{
    /// <summary>Module name used in the log, e.g. "Excel Sync".</summary>
    string Name { get; }

    /// <summary>Adds the module's panel and buttons to the ribbon tab <paramref name="tabName"/>.</summary>
    void CreateRibbon(UIControlledApplication app, string tabName);

    /// <summary>Called at startup and whenever Revit's UI theme changes (light/dark icon pairs).</summary>
    void ApplyTheme(bool dark);
}
