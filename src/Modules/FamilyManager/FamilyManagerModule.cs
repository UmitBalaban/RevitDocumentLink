using Autodesk.Revit.UI;
using DocumentLink.FamilyManager.Commands;
using DocumentLink.Infrastructure;

namespace DocumentLink.FamilyManager;

/// <summary>Module 5: rename families and types, worksets, family library, health (docs/suite/40).</summary>
public sealed class FamilyManagerModule : IModule
{
    private const string AssemblyName = "DocumentLink.FamilyManager";
    private PushButton? _button;

    public string Name => "Families";

    public void CreateRibbon(UIControlledApplication app, string tabName)
    {
        var panel = RibbonUtil.GetOrCreatePanel(app, tabName, "Families");
        var data = new PushButtonData("DL_Families", "Families", typeof(OpenFamilyWindowCommand).Assembly.Location, typeof(OpenFamilyWindowCommand).FullName)
        {
            ToolTip = "Families and types in one table: rename in bulk (find / replace, prefix / suffix, name builder, Excel), with worksets, library and health to follow.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _button = (PushButton)panel.AddItem(data);
    }

    public void ApplyTheme(bool dark) => RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/families", dark);
}
