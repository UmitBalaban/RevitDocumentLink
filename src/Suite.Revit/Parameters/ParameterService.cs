using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Naming;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>One staged parameter for <see cref="ParameterService.Apply"/>.</summary>
public sealed class ParamChange
{
    public required ParamDef Def { get; init; }
    /// <summary>ParameterElement id of an existing project parameter; -1 = new.</summary>
    public long ExistingId { get; init; } = -1;
    /// <summary>The existing parameter as read from the model (null for new ones).</summary>
    public ParamDef? Original { get; init; }
    public bool Delete { get; init; }
}

/// <summary>Project / shared parameters: lookups, existing bindings, validation and Apply (docs/suite/30 cl. 1–2). API context.</summary>
public static class ParameterService
{
    public const string OtherGroupLabel = "Other";

    // ---------- Lookups ----------

    public static ParamLookups Lookups(Document doc)
    {
        var specs = new List<LabeledId>();
        foreach (var id in SpecUtils.GetAllSpecs())
        {
            string label, discipline;
            try { label = LabelUtils.GetLabelForSpec(id); } catch { continue; }
            try { discipline = UnitUtils.IsMeasurableSpec(id) ? LabelUtils.GetLabelForDiscipline(UnitUtils.GetDiscipline(id)) : "Common"; }
            catch { discipline = "Common"; }
            specs.Add(new LabeledId(id.TypeId, label, discipline));
        }
        // Same label in several disciplines (e.g. "Velocity") → add the discipline so every label is unique.
        var dupes = specs.GroupBy(s => s.Label).Where(g => g.Count() > 1).Select(g => g.Key).ToHashSet();
        specs = specs.Select(s => dupes.Contains(s.Label) ? s with { Label = $"{s.Label} ({s.Extra})" } : s)
            .GroupBy(s => s.Label).Select(g => g.First())
            .OrderBy(s => s.Extra == "Common" ? 0 : 1).ThenBy(s => s.Extra).ThenBy(s => s.Label).ToList();

        var groups = new List<LabeledId> { new("", OtherGroupLabel) };
        foreach (var g in ParameterUtils.GetAllBuiltInGroups())
        {
            if (string.IsNullOrEmpty(g.TypeId)) continue;
            try { groups.Add(new LabeledId(g.TypeId, LabelUtils.GetLabelForGroup(g))); } catch { /* not labelled */ }
        }
        groups = groups.GroupBy(g => g.Label).Select(x => x.First())
            .OrderBy(g => g.Id.Length == 0 ? 1 : 0).ThenBy(g => g.Label).ToList();
        groups.Insert(0, groups.Last()); // keep "Other" first
        groups.RemoveAt(groups.Count - 1);

        var cats = new List<LabeledId>();
        foreach (Category c in doc.Settings.Categories)
        {
            if (!c.AllowsBoundParameters || c.BuiltInCategory == BuiltInCategory.INVALID) continue;
            var bic = c.BuiltInCategory.ToString();
            var disc = Disciplines.Of(bic)?.ToString() ?? c.CategoryType.ToString();
            cats.Add(new LabeledId(bic, c.Name, disc));
        }
        cats = cats.OrderBy(c => c.Extra).ThenBy(c => c.Label, StringComparer.CurrentCultureIgnoreCase).ToList();

        return new ParamLookups { DataTypes = specs, Groups = groups, Categories = cats };
    }

    // ---------- Existing project parameters ----------

    /// <summary>All bound project parameters (shared and non-shared) with their bindings. Id = ParameterElement id.</summary>
    public static List<(long Id, ParamDef Def)> ReadExisting(Document doc)
    {
        var result = new List<(long, ParamDef)>();
        var it = doc.ParameterBindings.ForwardIterator();
        while (it.MoveNext())
        {
            if (it.Key is not InternalDefinition def || it.Current is not ElementBinding binding) continue;
            var pe = doc.GetElement(def.Id) as ParameterElement;
            var shared = pe as SharedParameterElement;
            var d = new ParamDef
            {
                Name = def.Name,
                IsShared = shared is not null,
                SharedGroup = "",
                Guid = shared?.GuidValue.ToString() ?? "",
                DataType = def.GetDataType().TypeId,
                Group = def.GetGroupTypeId().TypeId,
                IsInstance = binding is InstanceBinding,
                VariesAcrossGroups = def.VariesAcrossGroups,
                Visible = def.Visible,
            };
            foreach (Category c in binding.Categories)
                if (c.BuiltInCategory != BuiltInCategory.INVALID) d.Categories.Add(c.BuiltInCategory.ToString());
            result.Add((def.Id.Id(), d));
        }
        return result.OrderBy(r => r.Item2.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // ---------- Validation (also shown in the grid before Apply) ----------

    /// <summary>Error per change ("" = ok). Checks names, duplicates, data type, categories, GUID and clashes with the project.</summary>
    public static List<string> Validate(Document doc, IReadOnlyList<ParamChange> changes)
    {
        var existing = ReadExisting(doc);
        var active = changes.Where(c => !c.Delete).ToList();
        var dupes = NameRules.Duplicates(active.Select(c => c.Def.Name));
        var errors = new List<string>();
        foreach (var c in changes)
        {
            if (c.Delete) { errors.Add(""); continue; }
            var d = c.Def;
            var e = NameRules.Check(d.Name);
            if (e.Length == 0 && dupes.Contains(d.Name)) e = "name used twice in the table";
            if (e.Length == 0 && d.DataType.Length == 0) e = "no data type";
            if (e.Length == 0 && d.Categories.Count == 0) e = "no categories";
            if (e.Length == 0 && d.Guid.Length > 0 && !System.Guid.TryParse(d.Guid, out _)) e = $"'{d.Guid}' is not a GUID";
            if (e.Length == 0 && c.ExistingId < 0)
            {
                var same = existing.FirstOrDefault(x => string.Equals(x.Def.Name, d.Name, StringComparison.OrdinalIgnoreCase));
                if (same.Def is not null)
                    e = same.Def.DataType != d.DataType ? "name exists in the project with a different data type"
                        : "name exists in the project – edit the existing row instead";
                else if (d.Guid.Length > 0 && existing.Any(x => string.Equals(x.Def.Guid, d.Guid, StringComparison.OrdinalIgnoreCase)))
                    e = "GUID is already used by another project parameter";
            }
            if (e.Length == 0 && c.Original is { } o)
            {
                if (!string.Equals(o.Name, d.Name, StringComparison.Ordinal)) e = "existing parameters can't be renamed here";
                else if (o.DataType != d.DataType) e = "the data type of an existing parameter can't be changed";
            }
            errors.Add(e);
        }
        return errors;
    }

    // ---------- Apply ----------

    /// <summary>
    /// Creates / rebinds / deletes in one transaction (one Undo). New shared definitions go to <paramref name="sharedFile"/>
    /// (backed up first); Revit's shared parameter file setting is restored afterwards.
    /// </summary>
    public static List<ReportRow> Apply(Application app, Document doc, IReadOnlyList<ParamChange> changes, string sharedFile)
    {
        var report = new List<ReportRow>();
        var errors = Validate(doc, changes);
        var todo = new List<ParamChange>();
        for (var i = 0; i < changes.Count; i++)
        {
            if (errors[i].Length > 0) report.Add(new ReportRow(changes[i].Def.Name, "skip", ReportResult.Error, errors[i]));
            else todo.Add(changes[i]);
        }
        if (todo.Count == 0) return report;

        var needsFile = todo.Any(c => c.ExistingId < 0 && !c.Delete);
        var previousFile = app.SharedParametersFilename;
        DefinitionFile? file = null;
        try
        {
            if (needsFile)
            {
                if (string.IsNullOrWhiteSpace(sharedFile)) throw new InvalidOperationException("No shared parameter file is set.");
                var backup = BackupSharedFile(sharedFile);
                if (backup is not null) report.Add(new ReportRow(Path.GetFileName(sharedFile), "backup", ReportResult.Ok, backup));
                app.SharedParametersFilename = sharedFile;
                file = app.OpenSharedParameterFile() ?? throw new InvalidOperationException($"Revit can't open '{sharedFile}' as a shared parameter file.");
            }

            using var t = new Transaction(doc, "DocumentLink: parameters");
            var opts = t.GetFailureHandlingOptions();
            opts.SetFailuresPreprocessor(new WarningSwallower());
            t.SetFailureHandlingOptions(opts);
            t.Start();
            foreach (var c in todo)
            {
                try { report.Add(ApplyOne(app, doc, file, c)); }
                catch (Exception ex) { report.Add(new ReportRow(c.Def.Name, "failed", ReportResult.Error, ex.Message)); }
            }
            if (t.Commit() != TransactionStatus.Committed)
                report.Add(new ReportRow("Transaction", "rolled back", ReportResult.Error, "Revit rolled back the changes."));
        }
        finally
        {
            if (needsFile && previousFile != app.SharedParametersFilename)
                try { app.SharedParametersFilename = previousFile ?? ""; } catch { /* keep going */ }
        }
        return report;
    }

    private static ReportRow ApplyOne(Application app, Document doc, DefinitionFile? file, ParamChange c)
    {
        var d = c.Def;
        if (c.Delete)
        {
            doc.Delete(c.ExistingId.ToElementId());
            return new ReportRow(d.Name, "deleted", ReportResult.Ok, "parameter and its values removed from the project");
        }

        var binding = MakeBinding(app, doc, d, out var missing);
        var group = new ForgeTypeId(d.Group);
        string action;
        Definition def;
        if (c.ExistingId >= 0)
        {
            def = (doc.GetElement(c.ExistingId.ToElementId()) as ParameterElement)?.GetDefinition()
                  ?? throw new InvalidOperationException("parameter not found in the project");
            if (!doc.ParameterBindings.ReInsert(def, binding, group)) throw new InvalidOperationException("Revit refused the new binding");
            action = "rebound";
        }
        else
        {
            var ext = GetOrCreateExternal(file!, d, out var reused);
            def = ext;
            if (!doc.ParameterBindings.Insert(ext, binding, group) && !doc.ParameterBindings.ReInsert(ext, binding, group))
                throw new InvalidOperationException("Revit refused the binding");
            action = reused ? "bound (definition already in the file)" : "created";
        }

        if (d.IsInstance)
        {
            var internalDef = c.ExistingId >= 0 ? def as InternalDefinition
                : SharedParameterElement.Lookup(doc, ((ExternalDefinition)def).GUID)?.GetDefinition();
            if (internalDef is not null && internalDef.VariesAcrossGroups != d.VariesAcrossGroups)
                internalDef.SetAllowVaryBetweenGroups(doc, d.VariesAcrossGroups);
        }

        return missing.Count == 0
            ? new ReportRow(d.Name, action, ReportResult.Ok, $"{d.Categories.Count} categories, {(d.IsInstance ? "instance" : "type")}")
            : new ReportRow(d.Name, action, ReportResult.Warning, $"categories not in this project: {string.Join(", ", missing)}");
    }

    private static ElementBinding MakeBinding(Application app, Document doc, ParamDef d, out List<string> missing)
    {
        var set = app.Create.NewCategorySet();
        missing = new List<string>();
        foreach (var name in d.Categories)
        {
            var cat = Enum.TryParse<BuiltInCategory>(name, out var bic) ? Category.GetCategory(doc, bic) : null;
            if (cat is null || !cat.AllowsBoundParameters) missing.Add(name);
            else set.Insert(cat);
        }
        if (set.IsEmpty) throw new InvalidOperationException("none of the categories can take parameters");
        return d.IsInstance ? app.Create.NewInstanceBinding(set) : app.Create.NewTypeBinding(set);
    }

    /// <summary>Finds the definition in the file by GUID (or by name in its group) or creates it there.</summary>
    private static ExternalDefinition GetOrCreateExternal(DefinitionFile file, ParamDef d, out bool reused)
    {
        reused = true;
        var guid = d.Guid.Length > 0 ? System.Guid.Parse(d.Guid) : (Guid?)null;
        var spec = new ForgeTypeId(d.DataType);
        foreach (DefinitionGroup g in file.Groups)
            foreach (Definition x in g.Definitions)
            {
                if (x is not ExternalDefinition e) continue;
                var match = guid is not null ? e.GUID == guid : g.Name == d.SharedGroup && e.Name == d.Name;
                if (!match) continue;
                if (e.GetDataType() != spec) throw new InvalidOperationException($"the shared parameter file has '{e.Name}' with another data type");
                if (e.Name != d.Name) throw new InvalidOperationException($"the GUID belongs to '{e.Name}' in the shared parameter file");
                return e;
            }

        reused = false;
        var group = file.Groups.get_Item(d.SharedGroup) ?? file.Groups.Create(d.SharedGroup);
        var options = new ExternalDefinitionCreationOptions(d.Name, spec)
        {
            Description = d.Description,
            UserModifiable = d.UserModifiable,
            Visible = d.Visible,
            HideWhenNoValue = d.HideWhenNoValue,
        };
        if (guid is not null) options.GUID = guid.Value;
        return group.Definitions.Create(options) as ExternalDefinition
               ?? throw new InvalidOperationException("could not create the shared parameter definition");
    }

    /// <summary>Copies the file to "&lt;name&gt;.&lt;yyyyMMdd_HHmmss&gt;.bak.txt" next to it; creates an empty file when missing. Returns the backup path.</summary>
    public static string? BackupSharedFile(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
            File.WriteAllText(path, "");
            return null;
        }
        var backup = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!,
            $"{Path.GetFileNameWithoutExtension(path)}.{DateTime.Now:yyyyMMdd_HHmmss}.bak{Path.GetExtension(path)}");
        File.Copy(path, backup, overwrite: true);
        return backup;
    }

    /// <summary>Revit warnings become nothing (they are not errors); errors still roll back.</summary>
    private sealed class WarningSwallower : IFailuresPreprocessor
    {
        public FailureProcessingResult PreprocessFailures(FailuresAccessor a)
        {
            foreach (var f in a.GetFailureMessages())
                if (f.GetSeverity() == FailureSeverity.Warning) a.DeleteWarning(f);
            return FailureProcessingResult.Continue;
        }
    }
}
