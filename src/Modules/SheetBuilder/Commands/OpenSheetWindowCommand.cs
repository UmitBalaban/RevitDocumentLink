using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.SheetBuilder.UI;

namespace DocumentLink.SheetBuilder.Commands;

[Transaction(TransactionMode.Manual)]
public class OpenSheetWindowCommand : IExternalCommand
{
    private static SheetWindow? _window;

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            var doc = commandData.Application.ActiveUIDocument?.Document;
            if (doc is null || doc.IsFamilyDocument)
            {
                TaskDialog.Show("DocumentLink", "Open a project first.");
                return Result.Cancelled;
            }
            if (_window is { IsLoaded: true })
            {
                if (_window.WindowState == System.Windows.WindowState.Minimized) _window.WindowState = System.Windows.WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }
            _window = new SheetWindow();
            DocumentLink.UI.RevitOwner.Attach(_window, commandData.Application.MainWindowHandle);
            _window.Closed += (_, _) => _window = null;
            _window.Show();
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Log.Error("Open Sheets window failed", ex);
            message = ex.Message;
            return Result.Failed;
        }
    }
}
