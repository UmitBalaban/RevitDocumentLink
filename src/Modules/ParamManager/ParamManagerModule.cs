using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.ParamManager.Commands;

namespace DocumentLink.ParamManager;

/// <summary>Module 4: project / shared parameters (docs/suite/30).</summary>
public sealed class ParamManagerModule : IModule
{
    private const string AssemblyName = "DocumentLink.ParamManager";
    private PushButton? _button;

    public string Name => "Parameters";

    public void CreateRibbon(UIControlledApplication app, string tabName)
    {
        var panel = RibbonUtil.GetOrCreatePanel(app, tabName, "Parameters");
        var data = new PushButtonData(
            "DL_Parameters",
            "Parameters",
            typeof(OpenParamWindowCommand).Assembly.Location,
            typeof(OpenParamWindowCommand).FullName)
        {
            ToolTip = "Projects: create and bind shared parameters in bulk, edit the shared parameter file, copy parameters into families. Families: edit family parameters, associate nested parameters.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _button = (PushButton)panel.AddItem(data);
    }

    public void ApplyTheme(bool dark) => RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/params", dark);
}
