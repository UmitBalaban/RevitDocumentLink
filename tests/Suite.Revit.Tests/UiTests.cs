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
        // Sized to the screen when shown (WindowFit): 85 % of the work area, or its minimum size, never larger than the screen.
        w.ShowActivated = false;
        w.Show();
        var work = System.Windows.SystemParameters.WorkArea;
        Assert.That(w.Width, Is.EqualTo(Math.Max(w.MinWidth, Math.Round(work.Width * DocumentLink.UI.WindowFit.Share))).Within(1), "width fits the screen");
        Assert.That(w.Height, Is.LessThanOrEqualTo(work.Height + 1), "height fits the screen");
        Assert.That(w.Left, Is.GreaterThanOrEqualTo(work.Left - 1), "on screen");
        Assert.That(((System.Windows.Controls.Panel)w.FindName("Profiles")).Children, Has.Count.EqualTo(6), "profile bar: picker + save, save as, import, export, delete");
        // Placeholders tab: the shared sheet table moves there, title block / views / revisions columns hide.
        ((System.Windows.Controls.TabControl)w.FindName("Tabs")).SelectedIndex = 3;
        var content = (System.Windows.FrameworkElement)w.FindName("SheetsContent");
        Assert.That(content.Parent, Is.SameAs(w.FindName("PlaceholdersTab")), "table shown in the Placeholders tab");
        Assert.That(((System.Windows.Controls.DataGridColumn)w.FindName("TitleBlockColumn")).Visibility, Is.EqualTo(System.Windows.Visibility.Collapsed));
        Assert.That(((DocumentLink.SheetBuilder.UI.SheetsViewModel)content.DataContext).IsPlaceholders, Is.True);
        ((System.Windows.Controls.TabControl)w.FindName("Tabs")).SelectedIndex = 0;
        Assert.That(((DocumentLink.SheetBuilder.UI.SheetsViewModel)content.DataContext).IsPlaceholders, Is.False, "back to sheets");
        w.Close();
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var tbs = new List<DocumentLink.Core.Models.LabeledId> { new("-1", "<None>"), new("5", "A1 : A1") };
        var sheets = new List<DocumentLink.Core.Models.SheetInfo> { new() { Id = 1, Number = "A-101", Name = "Plan" } };
        foreach (var mode in Enum.GetValues(typeof(DocumentLink.SheetBuilder.UI.SheetCopyDialog.Mode)))
        {
            var d = (System.Windows.Window)typeof(DocumentLink.SheetBuilder.UI.SheetCopyDialog).GetConstructors(flags)[0].Invoke(new object?[] { mode, sheets, tbs, sheets[0] });
            if (mode.ToString() == "FromTemplate")
                Assert.That(((System.Windows.Controls.TextBlock)d.FindName("TemplateChosen")).Text, Does.Contain("A-101 - Plan"), "the picked template is shown");
            d.Close();
        }
        var views = new List<DocumentLink.Core.Models.PlaceableView> { new(1, "Level 1", "Floor Plan", "View"), new(2, "Key", "Legend", "Legend") };
        var placed = new Dictionary<long, List<string>> { [1] = new() { "A-101" }, [2] = new() { "A-101" } };
        var p = (System.Windows.Window)typeof(DocumentLink.SheetBuilder.UI.ViewPickerDialog).GetConstructors(flags)[0].Invoke(new object[] { views, placed });
        var shown = ((System.Windows.Controls.DataGrid)p.FindName("List")).Items.Count;
        Assert.That(shown, Is.EqualTo(1), "placed view hidden, legend shown");
        p.Close();
        var c = (System.Windows.Window)typeof(DocumentLink.UI.CheckListDialog).GetConstructors(flags)[0].Invoke(new object[] { new[] { "Drawn By", "Checked By" }, new List<string> { "Drawn By" } });
        c.Close();
    }
}

public class RevisionUiTests
{
    [Test]
    public void Revisions_Editor_And_SheetChecks()
    {
        var revs = new List<DocumentLink.Core.Models.RevisionInfo> { new() { Id = 7, Sequence = 1, Description = "A" }, new() { Id = 8, Sequence = 2, Description = "B" } };
        var nums = new List<DocumentLink.Core.Models.LabeledId> { new("-1", "<None>"), new("3", "Numeric") };
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var d = (System.Windows.Window)typeof(DocumentLink.SheetBuilder.UI.RevisionEditorDialog).GetConstructors(flags)[0].Invoke(new object[] { revs, nums });
        Assert.That(((DocumentLink.SheetBuilder.UI.RevisionEditorDialog)d).Rows, Has.Count.EqualTo(2));
        d.Close();

        var sheet = new DocumentLink.Core.Models.SheetRevisions { SheetId = 1, Number = "A-101", Original = new() { 7 }, Additional = new() { 7 }, Clouded = new() { 8 } };
        var row = new DocumentLink.SheetBuilder.UI.SheetRevRow(sheet, id => revs.FirstOrDefault(r => r.Id == id));
        Assert.That(row["8"], Is.True, "cloud revision shows checked");
        row["8"] = false;
        Assert.That(row["8"], Is.True, "cloud revision can't be unchecked");
        row["7"] = false;
        Assert.That(row.IsChanged, Is.True);
        row["7"] = true;
        Assert.That(row.IsChanged, Is.False);
    }
}
