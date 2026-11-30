using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using DocumentLink.Core.Models;
using DocumentLink.UI;

namespace DocumentLink.SheetBuilder.UI;

/// <summary>Small editor for the project's revisions (docs/suite/10 cl. 3, decision 30). Returns the edit, or null when cancelled.</summary>
public partial class RevisionEditorDialog : Window
{
    public sealed partial class Row : ObservableObject
    {
        public long Id { get; init; }
        [ObservableProperty] private int _sequence;
        public string Number { get; init; } = "";
        [ObservableProperty] private string _numbering = "-1";
        [ObservableProperty] private string _date = "";
        [ObservableProperty] private string _description = "";
        [ObservableProperty] private string _issuedTo = "";
        [ObservableProperty] private string _issuedBy = "";
        [ObservableProperty] private bool _issued;
        [ObservableProperty] private string _visibility = "CloudAndTagVisible";

        public RevisionInfo ToInfo() => new()
        {
            Id = Id, Sequence = Sequence, Number = Number, Numbering = Numbering, Date = Date, Description = Description,
            IssuedTo = IssuedTo, IssuedBy = IssuedBy, Issued = Issued, Visibility = Visibility,
        };
    }

    public ObservableCollection<Row> Rows { get; } = new();
    public IReadOnlyList<LabeledId> Numberings { get; }
    public IReadOnlyList<LabeledId> Shows { get; } = new[]
    {
        new LabeledId("CloudAndTagVisible", "Cloud and tag"), new LabeledId("TagVisible", "Tag"), new LabeledId("Hidden", "None"),
    };

    private readonly List<long> _deleted = new();
    private RevisionEdit? _result;

    private RevisionEditorDialog(IReadOnlyList<RevisionInfo> revisions, IReadOnlyList<LabeledId> numberings)
    {
        InitializeComponent();
        ThemeManager.Register(this);
        Numberings = numberings;
        foreach (var r in revisions)
            Rows.Add(new Row
            {
                Id = r.Id, Sequence = r.Sequence, Number = r.Number, Numbering = r.Numbering, Date = r.Date, Description = r.Description,
                IssuedTo = r.IssuedTo, IssuedBy = r.IssuedBy, Issued = r.Issued, Visibility = r.Visibility,
            });
        DataContext = this;
        Grid.ItemsSource = Rows;
    }

    public static RevisionEdit? Ask(Window? owner, IReadOnlyList<RevisionInfo> revisions, IReadOnlyList<LabeledId> numberings)
    {
        var dlg = new RevisionEditorDialog(revisions, numberings) { Owner = owner };
        if (owner is null) dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.ShowDialog();
        return dlg._result;
    }

    private void Renumber() { for (var i = 0; i < Rows.Count; i++) Rows[i].Sequence = i + 1; }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        var last = Rows.LastOrDefault();
        var row = new Row
        {
            Id = -1, Numbering = last?.Numbering ?? Numberings.Skip(1).FirstOrDefault()?.Id ?? "-1",
            Date = DateTime.Today.ToString("yyyy-MM-dd"), Description = "New revision", IssuedBy = last?.IssuedBy ?? "", IssuedTo = last?.IssuedTo ?? "",
        };
        Rows.Add(row);
        Renumber();
        Grid.SelectedItem = row;
        Grid.ScrollIntoView(row);
    }

    private void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not Row r) return;
        if (r.Id > 0) _deleted.Add(r.Id);
        Rows.Remove(r);
        Renumber();
    }

    private void Move(int delta)
    {
        if (Grid.SelectedItem is not Row r) return;
        var i = Rows.IndexOf(r);
        var j = i + delta;
        if (j < 0 || j >= Rows.Count) return;
        Rows.Move(i, j);
        Renumber();
        Grid.SelectedItem = r;
    }

    private void Up_Click(object sender, RoutedEventArgs e) => Move(-1);
    private void Down_Click(object sender, RoutedEventArgs e) => Move(1);

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        Grid.CommitEdit(System.Windows.Controls.DataGridEditingUnit.Row, true);
        _result = new RevisionEdit { Revisions = Rows.Select(r => r.ToInfo()).ToList(), Deleted = _deleted.ToList() };
        Close();
    }
}
