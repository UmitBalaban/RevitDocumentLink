using System.Globalization;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Revit;

public sealed record ApplyResult(int Applied, int Failed, int Skipped, List<string> Messages);

/// <summary>Writes selected changes as one undo step (TransactionGroup.Assimilate). API context.</summary>
public static class ChangeApplier
{
    /// <summary>
    /// Order matters: type values first (written to the type the row had at export), then instance values,
    /// and type swaps (Type column) last — otherwise a type value could land on the element's new type.
    /// </summary>
    private static readonly (string Name, Func<CellChange, bool> Match)[] Steps =
    {
        ("new rooms and spaces", SpatialCreate.IsCreate),
        ("type parameters", c => c.Key.Scope == ParamScope.Type),
        ("instance parameters", c => c.Key.Scope == ParamScope.Instance && c.Key.Origin != ParamOrigin.Pseudo),
        ("type changes", c => c.Key.Origin == ParamOrigin.Pseudo && !SpatialCreate.IsCreate(c)),
    };

    public static ApplyResult Apply(Document doc, IReadOnlyCollection<CellChange> changes, CultureInfo culture)
    {
        var selected = changes.Where(c => c.IsSelected && c.Status != ChangeStatus.Error).ToList();
        int ok = 0, fail = 0;
        var messages = new List<string>();
        var created = new Dictionary<string, string>(); // temporary id of a new row → UniqueId of the created element

        using var group = new TransactionGroup(doc, "DocumentLink: import from Excel");
        group.Start();

        foreach (var (name, match) in Steps)
        {
            var batch = selected.Where(match).ToList();
            if (batch.Count == 0) continue;

            using var t = new Transaction(doc, $"DocumentLink: {name}");
            var failures = new FailureCollector();
            var opts = t.GetFailureHandlingOptions();
            opts.SetFailuresPreprocessor(failures);
            opts.SetClearAfterRollback(true);
            t.SetFailureHandlingOptions(opts);
            t.Start();

            var written = new List<CellChange>();
            foreach (var c in batch)
            {
                try
                {
                    if (SpatialCreate.IsCreate(c))
                    {
                        // Later steps find the new element through its temporary id.
                        created[c.UniqueId] = SpatialCreate.Create(doc, (SpatialNew)c.RawNewValue!).UniqueId;
                        written.Add(c);
                        continue;
                    }
                    if (c.UniqueId.StartsWith(SpatialCreate.TempPrefix, StringComparison.Ordinal) && !created.ContainsKey(c.UniqueId))
                        throw new InvalidOperationException("the new room / space was not created");
                    var uid = created.TryGetValue(c.UniqueId, out var real) ? real : c.UniqueId;
                    var e = doc.GetElement(uid) ?? throw new InvalidOperationException("element not found");
                    ValueWriter.Write(e, c.Key, c.RawNewValue, culture);
                    written.Add(c);
                }
                catch (Exception ex)
                {
                    fail++;
                    Fail(c, ex.Message, messages);
                }
            }

            if (t.Commit() == TransactionStatus.Committed)
                ok += written.Count;
            else
            {
                // Revit refused the whole step (e.g. a value makes geometry invalid): nothing of it was kept.
                fail += written.Count;
                var why = failures.Errors.FirstOrDefault() ?? "Revit rolled back the change";
                foreach (var c in written) Fail(c, why, messages);
            }
            messages.AddRange(failures.Warnings.Distinct().Select(w => $"Revit warning ({name}): {w}"));
        }

        group.Assimilate();
        var skipped = changes.Count - selected.Count;
        return new ApplyResult(ok, fail, skipped, messages);
    }

    private static void Fail(CellChange c, string reason, List<string> messages)
    {
        c.Status = ChangeStatus.Error;
        c.Reason = reason.TrimEnd('.');
        messages.Add($"[{c.Sheet}] {c.ElementId} · {c.ParameterName}: {c.Reason}");
    }

    /// <summary>Collects warnings instead of showing dialogs; errors roll the step back.</summary>
    private sealed class FailureCollector : IFailuresPreprocessor
    {
        public List<string> Warnings { get; } = new();
        public List<string> Errors { get; } = new();

        public FailureProcessingResult PreprocessFailures(FailuresAccessor accessor)
        {
            var hasError = false;
            foreach (var f in accessor.GetFailureMessages())
            {
                if (f.GetSeverity() == FailureSeverity.Warning)
                {
                    Warnings.Add(f.GetDescriptionText());
                    accessor.DeleteWarning(f);
                }
                else
                {
                    Errors.Add(f.GetDescriptionText());
                    hasError = true;
                }
            }
            return hasError ? FailureProcessingResult.ProceedWithRollBack : FailureProcessingResult.Continue;
        }
    }
}
