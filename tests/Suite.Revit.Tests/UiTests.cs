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

public class ViewUiTests
{
    [Test]
    public void Views_Window_And_NameBuilder_BuildFromXaml()
    {
        var w = new DocumentLink.ViewManager.UI.ViewWindow();
        Assert.That(w.Title, Does.Contain("Views"));
        w.Close();
        var ctor = typeof(DocumentLink.UI.NameBuilderDialog).GetConstructors(System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)[0];
        Func<int, Func<string, string?>> row = _ => f => f;
        var d = (System.Windows.Window)ctor.Invoke(new object?[] { "Build", new[] { "Name", "Level" }, 3, row, null });
        d.Close();
    }
}

public class AlignUiTests
{
    [Test]
    public void Align_Window_BuildsFromXaml()
    {
        var w = new DocumentLink.ViewManager.UI.AlignWindow();
        Assert.That(w.Title, Does.Contain("Align"));
        w.Close();
    }
}

public class SheetUiTests
{
    [Test]
    public void Sheets_Window_CopyDialog_And_CheckList_BuildFromXaml()
    {
        var w = new DocumentLink.SheetBuilder.UI.SheetWindow();
        Assert.That(w.Title, Does.Contain("Sheets"));
        w.Close();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var tbs = new List<DocumentLink.Core.Models.LabeledId> { new("-1", "<None>"), new("5", "A1 : A1") };
        var sheets = new List<DocumentLink.Core.Models.SheetInfo> { new() { Id = 1, Number = "A-101", Name = "Plan" } };
        foreach (var mode in Enum.GetValues(typeof(DocumentLink.SheetBuilder.UI.SheetCopyDialog.Mode)))
        {
            var d = (System.Windows.Window)typeof(DocumentLink.SheetBuilder.UI.SheetCopyDialog).GetConstructors(flags)[0].Invoke(new object?[] { mode, sheets, tbs, sheets[0] });
            d.Close();
        }
        var c = (System.Windows.Window)typeof(DocumentLink.UI.CheckListDialog).GetConstructors(flags)[0].Invoke(new object[] { new[] { "Drawn By", "Checked By" }, new List<string> { "Drawn By" } });
        c.Close();
    }
}
