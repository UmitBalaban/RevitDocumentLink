using Autodesk.Revit.UI;
using DocumentLink.Commands;
using DocumentLink.Infrastructure;

namespace DocumentLink;

/// <summary>Module 1: Revit ⇄ Excel data round-trip (the original DocumentLink tool).</summary>
public sealed class ExcelSyncModule : IModule
{
    private const string AssemblyName = "DocumentLink.ExcelSync";
    private PushButton? _button;

    public string Name => "Excel Sync";

    public void CreateRibbon(UIControlledApplication app, string tabName)
    {
        var panel = RibbonUtil.GetOrCreatePanel(app, tabName, "Excel");
        var data = new PushButtonData(
            "DL_ExcelSync",
            "Excel\nSync",
            typeof(OpenMainWindowCommand).Assembly.Location,
            typeof(OpenMainWindowCommand).FullName)
        {
            ToolTip = "Export model data to Excel, edit it, and update the model from the edited file.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _button = (PushButton)panel.AddItem(data);
    }

    public void ApplyTheme(bool dark) => RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/icon", dark);
}
