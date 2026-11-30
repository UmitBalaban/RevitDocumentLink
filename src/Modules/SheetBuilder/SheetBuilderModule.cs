using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.SheetBuilder.Commands;

namespace DocumentLink.SheetBuilder;

/// <summary>Module 4: sheets, views on sheets, revisions, placeholders (docs/suite/10).</summary>
public sealed class SheetBuilderModule : IModule
{
    private const string AssemblyName = "DocumentLink.SheetBuilder";
    private PushButton? _button;

    public string Name => "Sheets";

    public void CreateRibbon(UIControlledApplication app, string tabName)
    {
        var panel = RibbonUtil.GetOrCreatePanel(app, tabName, "Sheets");
        var data = new PushButtonData("DL_Sheets", "Sheets", typeof(OpenSheetWindowCommand).Assembly.Location, typeof(OpenSheetWindowCommand).FullName)
        {
            ToolTip = "All sheets in one table: create from a template sheet or empty, duplicate with views, renumber and rename in bulk, title blocks, parameters, sets and print sets.",
            LongDescription = $"{AddinInfo.ProductName} {AddinInfo.Version} (Revit {AddinInfo.RevitVersion})",
        };
        _button = (PushButton)panel.AddItem(data);
    }

    public void ApplyTheme(bool dark) => RibbonUtil.ApplyIcons(_button, AssemblyName, "Resources/Icons/sheets", dark);
}
