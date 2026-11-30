using System.Windows.Interop;
using Autodesk.Revit.Attributes;
using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using DocumentLink.Infrastructure;
using DocumentLink.ParamManager.UI;

namespace DocumentLink.ParamManager.Commands;

[Transaction(TransactionMode.Manual)]
public class OpenParamWindowCommand : IExternalCommand
{
    private static ParamWindow? _window;

    public Result Execute(ExternalCommandData commandData, ref string message, ElementSet elements)
    {
        try
        {
            var doc = commandData.Application.ActiveUIDocument?.Document;
            if (doc is null)
            {
                TaskDialog.Show("DocumentLink", "Open a project first.");
                return Result.Cancelled;
            }
            if (doc.IsFamilyDocument)
            {
                TaskDialog.Show("DocumentLink", "Family documents are supported in a later version of the Parameters module. Open a project.");
                return Result.Cancelled;
            }

            if (_window is { IsLoaded: true })
            {
                if (_window.WindowState == System.Windows.WindowState.Minimized)
                    _window.WindowState = System.Windows.WindowState.Normal;
                _window.Activate();
                return Result.Succeeded;
            }

            _window = new ParamWindow();
            new WindowInteropHelper(_window) { Owner = commandData.Application.MainWindowHandle };
            _window.Closed += (_, _) => _window = null;
            _window.Show();
            return Result.Succeeded;
        }
        catch (Exception ex)
        {
            Log.Error("Open Parameters window failed", ex);
            message = ex.Message;
            return Result.Failed;
        }
    }
}
