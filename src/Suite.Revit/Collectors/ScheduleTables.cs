using Autodesk.Revit.DB;
using DocumentLink.Core.Excel;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Reads a schedule the way Revit draws it (header + body sections) for the "keep formatting" export. API context.</summary>
public static class ScheduleTables
{
    public static FormattedTable Read(Document doc, long scheduleId)
    {
        var view = doc.GetElement(scheduleId.ToElementId()) as ViewSchedule ?? throw new InvalidOperationException($"schedule {scheduleId} not found");
        var data = view.GetTableData();
        return Read(view, view.Name, view.GetCellText, data.GetSectionData(SectionType.Header), data.GetSectionData(SectionType.Body), null, null);
    }

    /// <summary>A panel schedule (header, circuit body, load summary, footer), named after the panel.</summary>
    public static FormattedTable Read(Autodesk.Revit.DB.Electrical.PanelScheduleView view, string name)
    {
        var data = view.GetTableData();
        return Read(view, name, view.GetCellText, data.GetSectionData(SectionType.Header), data.GetSectionData(SectionType.Body),
            data.GetSectionData(SectionType.Summary), data.GetSectionData(SectionType.Footer));
    }

    private static FormattedTable Read(TableView view, string name, Func<SectionType, int, int, string> text,
        TableSectionData? header, TableSectionData? body, TableSectionData? summary, TableSectionData? footer)
    {
        // Panel schedules number rows / columns from 1, schedules from 0: count the used range, not NumberOfColumns.
        var columns = new[] { header, body, summary, footer }.Max(s => s is null ? 0 : s.LastColumnNumber - s.FirstColumnNumber + 1);
        var table = new FormattedTable { Name = name, Columns = columns };

        void AddSection(TableSectionData? s, SectionType type)
        {
            if (s is null || s.HideSection) return;
            var offset = table.Rows.Count;
            for (var r = s.FirstRowNumber; r <= s.LastRowNumber; r++)
            {
                var row = new FormattedCell[columns];
                for (var c = 0; c < columns; c++)
                {
                    if (c + s.FirstColumnNumber > s.LastColumnNumber) { row[c] = new FormattedCell(""); continue; }
                    var col = c + s.FirstColumnNumber;
                    row[c] = Cell(text, s, type, r, col);
                    var m = s.GetMergedCell(r, col);
                    if (m.Top == r && m.Left == col && (m.Bottom > m.Top || m.Right > m.Left))
                        table.Merges.Add((offset + r - s.FirstRowNumber, c, offset + m.Bottom - s.FirstRowNumber, m.Right - s.FirstColumnNumber));
                }
                table.Rows.Add(row);
            }
        }

        AddSection(header, SectionType.Header);
        table.HeaderRows = table.Rows.Count;
        // Revit draws the title across the whole table but does not report it as merged: merge header rows that hold one text only.
        for (var r = 0; r < table.HeaderRows; r++)
            if (columns > 1 && table.Merges.All(m => r < m.Row || r > m.LastRow) && table.Rows[r].Skip(1).All(c => c.Text.Length == 0))
                table.Merges.Add((r, 0, r, columns - 1));
        AddSection(body, SectionType.Body);
        // Column headings may sit at the top of the body section; they stay with the header for freezing / printing.
        if (body is not null && view is ViewSchedule vs && vs.Definition.ShowHeaders) table.HeaderRows += HeadingRowsInBody(vs, body, table.Rows.Skip(table.HeaderRows).ToList());
        AddSection(summary, SectionType.Summary);
        AddSection(footer, SectionType.Footer);

        var widthSource = body ?? header;
        if (widthSource is not null)
            for (var c = 0; c < columns; c++)
                table.WidthsMm.Add(c + widthSource.FirstColumnNumber <= widthSource.LastColumnNumber
                    ? UnitUtils.ConvertFromInternalUnits(widthSource.GetColumnWidth(c + widthSource.FirstColumnNumber), UnitTypeId.Millimeters) * 1.0
                    : 0);
        return table;
    }

    /// <summary>Heading rows at the top of the body: grouped-heading rows (merged) plus the row that holds the field headings.</summary>
    private static int HeadingRowsInBody(ViewSchedule view, TableSectionData body, List<FormattedCell[]> rows)
    {
        var def = view.Definition;
        var headings = new HashSet<string>(Enumerable.Range(0, def.GetFieldCount()).Select(def.GetField).Where(f => !f.IsHidden).Select(f => f.ColumnHeading));
        var groups = CountHeaderGroups(view, body);
        if (rows.Count <= groups) return 0;
        var first = rows[groups].Where(c => c.Text.Length > 0).Select(c => c.Text).ToList();
        return first.Count > 0 && first.All(headings.Contains) ? groups + 1 : 0;
    }

    private static int CountHeaderGroups(ViewSchedule view, TableSectionData body)
    {
        // A heading row is followed by data; group rows above it are merged across several columns.
        var groups = 0;
        for (var r = body.FirstRowNumber; r < body.LastRowNumber; r++)
        {
            var merged = false;
            for (var c = body.FirstColumnNumber; c <= body.LastColumnNumber; c++)
            {
                var m = body.GetMergedCell(r, c);
                if (m.Right > m.Left && m.Top == r) { merged = true; break; }
            }
            if (!merged) break;
            groups++;
        }
        return groups;
    }

    private static FormattedCell Cell(Func<SectionType, int, int, string> read, TableSectionData s, SectionType type, int r, int c)
    {
        var text = read(type, r, c) ?? "";
        try
        {
            var st = s.GetTableCellStyle(r, c);
            return new FormattedCell(text, st.IsFontBold, st.IsFontItalic, st.IsFontUnderline,
                st.FontHorizontalAlignment switch { HorizontalAlignmentStyle.Center => "Center", HorizontalAlignmentStyle.Right => "Right", _ => "Left" },
                Hex(st.BackgroundColor), Hex(st.TextColor));
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException) { return new FormattedCell(text); }
    }

    private static string Hex(Color? c) => c is null || !c.IsValid ? "" : $"{c.Red:X2}{c.Green:X2}{c.Blue:X2}";
}
