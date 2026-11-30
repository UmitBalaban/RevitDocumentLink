using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.ViewManager.Commands;

namespace DocumentLink.ViewManager;

/// <summary>Module 3: views, view templates, template transfer, view range, align views (docs/suite/20).</summary>
public sealed class ViewManagerModule : IModule
{
    private const string AssemblyName = "DocumentLink.ViewManager";
    private PushButton? _button;
    private PushButton? _align;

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
        var align = new PushButtonData("DL_AlignViews", "Align\nViews", typeof(OpenAlignWindowCommand).Assembly.Location, typeof(OpenAlignWindowCommand).FullName)
        {
            ToolTip = "Align viewports across sheets to a reference: by model coordinates (plans) or by viewport position; optional scope box.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _align = (PushButton)panel.AddItem(align);
    }

    public void ApplyTheme(bool dark)
    {
        RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/views", dark);
        RibbonUtil.ApplyIcons(_align, AssemblyName, "Resources/Icons/align", dark);
    }
}
