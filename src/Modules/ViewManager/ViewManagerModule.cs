using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.ViewManager.Commands;

namespace DocumentLink.ViewManager;

/// <summary>Module 3: views, view templates, template transfer, view range, align views (docs/suite/20).</summary>
public sealed class ViewManagerModule : IModule
{
    private const string AssemblyName = "DocumentLink.ViewManager";
    private PushButton? _button;

    public string Name => "Views";

    public void CreateRibbon(UIControlledApplication app, string tabName)
    {
        var panel = RibbonUtil.GetOrCreatePanel(app, tabName, "Views");
        var data = new PushButtonData("DL_Views", "Views", typeof(OpenViewWindowCommand).Assembly.Location, typeof(OpenViewWindowCommand).FullName)
        {
            ToolTip = "All views in one table: edit template, scope box, detail level, scale, phase… in the cells, rename and build names in bulk, duplicate, delete, sets.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _button = (PushButton)panel.AddItem(data);
    }

    public void ApplyTheme(bool dark) => RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/views", dark);
}
