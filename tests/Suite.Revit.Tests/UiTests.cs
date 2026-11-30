using NUnit.Framework;

namespace DocumentLink.Tests.Revit;

/// <summary>Builds module windows inside Revit (XAML parse + static resources) without showing them.</summary>
public class UiTests
{
    [Test]
    public void Params_Window_BuildsFromXaml()
    {
        var w = new DocumentLink.ParamManager.UI.ParamWindow();
        Assert.That(w.Title, Does.Contain("Parameters"));
        w.Close();
    }

    [Test]
    public void Shared_ReportAndRenameDialogs_BuildFromXaml()
    {
        Assert.That(typeof(DocumentLink.UI.ReportWindow).GetMethod("Open"), Is.Not.Null);
        var rename = typeof(DocumentLink.UI.RenameDialog);
        var ctor = rename.GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0];
        var d = (System.Windows.Window)ctor.Invoke(new object[] { "Rename", new[] { "A", "B" } });
        d.Close();
        var report = typeof(DocumentLink.UI.ReportWindow).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0];
        var r = (System.Windows.Window)report.Invoke(new object[] { "Report", new[] { new DocumentLink.Core.Staging.ReportRow("x", "y", DocumentLink.Core.Staging.ReportResult.Ok) } });
        r.Close();
    }
}
