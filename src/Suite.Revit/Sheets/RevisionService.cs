using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Revisions tab (docs/suite/10 cl. 3): project revisions (editor) and revisions on sheets. API context.</summary>
public static class RevisionService
{
    /// <summary>True when the project numbers revisions per sheet: Revit then has no project-wide revision number (reading it throws).</summary>
    public static bool PerSheet(Document doc) => RevisionSettings.GetRevisionSettings(doc).RevisionNumbering == RevisionNumbering.PerSheet;

    public static List<RevisionInfo> ReadRevisions(Document doc)
    {
        var perSheet = PerSheet(doc);
        return
        Revision.GetAllRevisionIds(doc).Select(id => (Revision)doc.GetElement(id)).Select(r => new RevisionInfo
        {
            Id = r.Id.Id(), Sequence = r.SequenceNumber, Number = perSheet ? "per sheet" : r.RevisionNumber ?? "", Numbering = r.RevisionNumberingSequenceId.Id().ToString(),
            Date = r.RevisionDate ?? "", Description = r.Description ?? "", IssuedTo = r.IssuedTo ?? "", IssuedBy = r.IssuedBy ?? "",
            Issued = r.Issued, Visibility = r.Visibility.ToString(),
        }).ToList();
    }

    /// <summary>Revision numbering sequences (Id = element id, Label = name); item 0 = &lt;None&gt;.</summary>
    public static List<LabeledId> Numberings(Document doc)
    {
        var list = RevisionNumberingSequence.GetAllRevisionNumberingSequences(doc).Select(id => doc.GetElement(id))
            .Select(e => new LabeledId(e.Id.Id().ToString(), e.Name)).ToList();
        list.Insert(0, new LabeledId("-1", "<None>"));
        return list;
    }

    /// <summary>Real sheets (no placeholders) with their set and clouded revisions.</summary>
    public static List<SheetRevisions> ReadSheets(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(ViewSheet)).Cast<ViewSheet>().Where(s => !s.IsPlaceholder).Select(s =>
        {
            var additional = s.GetAdditionalRevisionIds().Select(i => i.Id()).ToList();
            return new SheetRevisions
            {
                SheetId = s.Id.Id(), Number = s.SheetNumber, Name = s.Name, Original = additional, Additional = additional.ToList(),
                Clouded = s.GetAllRevisionIds().Select(i => i.Id()).Where(i => !additional.Contains(i)).ToList(),
                Current = s.GetCurrentRevision().Id(),
                // The number as the title block shows it (works for both project-wide and per-sheet numbering).
                CurrentNumber = s.GetCurrentRevision() is { } cur && cur != ElementId.InvalidElementId ? s.GetRevisionNumberOnSheet(cur) ?? "" : "",
            };
        }).OrderBy(s => s.Number, NaturalComparer.Instance).ToList();

    /// <summary>
    /// Editor result in one transaction: deletes, new revisions, field changes (an issued revision is un-issued before its
    /// fields change and issued again last), then the sequence order of the list. Item = "Seq n · description".
    /// </summary>
    public static List<ReportRow> ApplyRevisions(Document doc, RevisionEdit edit)
    {
        var report = new List<ReportRow>();
        using var t = new Transaction(doc, "DocumentLink: revisions");
        t.Start();
        foreach (var id in edit.Deleted)
        {
            var label = doc.GetElement(id.ToElementId()) is Revision r ? $"Seq {r.SequenceNumber} · {r.Description}" : $"revision {id}";
            try { doc.Delete(id.ToElementId()); report.Add(new ReportRow(label, "deleted", ReportResult.Ok, "", id)); }
            catch (Exception ex) { report.Add(new ReportRow(label, "delete failed", ReportResult.Error, ex.Message, id)); }
        }
        var order = new List<ElementId>();
        foreach (var info in edit.Revisions)
        {
            Revision? rev = null;
            try
            {
                rev = info.Id > 0 ? doc.GetElement(info.Id.ToElementId()) as Revision ?? throw new InvalidOperationException("revision not found") : Revision.Create(doc);
                order.Add(rev.Id);
                var changed = Write(rev, info);
                if (info.Id <= 0) report.Add(new ReportRow(info.Description, "created", ReportResult.Ok, "", rev.Id.Id()));
                else if (changed.Count > 0) report.Add(new ReportRow(info.Description, "changed", ReportResult.Ok, string.Join(", ", changed), rev.Id.Id()));
            }
            catch (Exception ex) { report.Add(new ReportRow(info.Description, info.Id <= 0 ? "create failed" : "change failed", ReportResult.Error, ex.Message, rev?.Id.Id() ?? -1)); }
        }
        var current = Revision.GetAllRevisionIds(doc).ToList();
        if (order.Count == current.Count && !order.SequenceEqual(current))
        {
            try { Revision.ReorderRevisionSequence(doc, order); report.Add(new ReportRow("Revisions", "reordered", ReportResult.Ok)); }
            catch (Exception ex) { report.Add(new ReportRow("Revisions", "reorder failed", ReportResult.Error, ex.Message)); }
        }
        if (t.Commit() != TransactionStatus.Committed) report.Add(new ReportRow("Revisions", "rolled back", ReportResult.Error, "Revit rolled this step back."));
        return report;
    }

    /// <summary>Writes the fields that differ; returns their names.</summary>
    private static List<string> Write(Revision r, RevisionInfo i)
    {
        var changed = new List<string>();
        var wasIssued = r.Issued;
        var fieldsDiffer = r.Description != i.Description || (r.RevisionDate ?? "") != i.Date || (r.IssuedTo ?? "") != i.IssuedTo || (r.IssuedBy ?? "") != i.IssuedBy
            || r.Visibility.ToString() != i.Visibility || r.RevisionNumberingSequenceId.Id().ToString() != i.Numbering;
        if (wasIssued && fieldsDiffer) r.Issued = false; // Revit locks the fields of issued revisions
        if ((r.Description ?? "") != i.Description) { r.Description = i.Description; changed.Add("description"); }
        if ((r.RevisionDate ?? "") != i.Date) { r.RevisionDate = i.Date; changed.Add("date"); }
        if ((r.IssuedTo ?? "") != i.IssuedTo) { r.IssuedTo = i.IssuedTo; changed.Add("issued to"); }
        if ((r.IssuedBy ?? "") != i.IssuedBy) { r.IssuedBy = i.IssuedBy; changed.Add("issued by"); }
        if (r.Visibility.ToString() != i.Visibility) { r.Visibility = (RevisionVisibility)Enum.Parse(typeof(RevisionVisibility), i.Visibility); changed.Add("show"); }
        if (r.RevisionNumberingSequenceId.Id().ToString() != i.Numbering) { r.RevisionNumberingSequenceId = long.Parse(i.Numbering).ToElementId(); changed.Add("numbering"); }
        if (r.Issued != i.Issued) { r.Issued = i.Issued; if (wasIssued != i.Issued) changed.Add(i.Issued ? "issued" : "un-issued"); }
        return changed;
    }

    /// <summary>Sets the revisions on sheets (one transaction, one Undo). Item = sheet number.</summary>
    public static List<ReportRow> ApplySheets(Document doc, IReadOnlyList<SheetRevisions> sheets)
    {
        var report = new List<ReportRow>();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        using var t = new Transaction(doc, "DocumentLink: revisions on sheets");
        t.Start();
        foreach (var s in sheets)
        {
            try
            {
                if (doc.GetElement(s.SheetId.ToElementId()) is not ViewSheet sheet) throw new InvalidOperationException("sheet not found");
                sheet.SetAdditionalRevisionIds(s.Additional.Select(i => i.ToElementId()).ToList());
                int add = s.Additional.Except(s.Original).Count(), remove = s.Original.Except(s.Additional).Count();
                report.Add(new ReportRow(s.Number, "revisions set", ReportResult.Ok, $"+{add} −{remove}", s.SheetId));
            }
            catch (Exception ex) { report.Add(new ReportRow(s.Number, "revisions not set", ReportResult.Error, ex.Message, s.SheetId)); }
        }
        if (t.Commit() != TransactionStatus.Committed) report.Add(new ReportRow("Revisions on sheets", "rolled back", ReportResult.Error, "Revit rolled this step back."));
        report.Add(new ReportRow("Timing", "apply", ReportResult.Ok, $"{sheets.Count} sheets {watch.Elapsed.TotalSeconds:0.0} s"));
        return report;
    }
}
