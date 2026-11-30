using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>A staged edit of one family parameter (family document tabs, docs/suite/30 cl. 5).</summary>
public sealed class FamilyParamChange
{
    /// <summary>Wanted state (Name = new name, TargetName unused).</summary>
    public required FamilyParamDef Def { get; init; }
    /// <summary>Current name in the family; null = new parameter.</summary>
    public string? OriginalName { get; init; }
    public bool Delete { get; init; }
    /// <summary>Family → shared (definition from <c>sharedFile</c>, created there when missing) or shared → family.</summary>
    public bool ConvertToShared { get; init; }
    public bool ConvertToFamily { get; init; }
}

/// <summary>A nested family instance (or its type) in the family document.</summary>
public sealed record NestedItem(long Id, string Family, string Type, string Category, int Count);

/// <summary>A parameter of a nested element and the host parameter it is associated with.</summary>
public sealed record NestedParam(string Name, bool IsTypeParameter, string DataType, string AssociatedWith, bool CanAssociate);

/// <summary>Family Parameters and Nested tabs of a family document. API context, active family document.</summary>
public static class FamilyParams
{
    public static List<(FamilyParamDef Def, string Value)> Read(Document famDoc)
    {
        var fm = famDoc.FamilyManager;
        var type = fm.CurrentType;
        var result = new List<(FamilyParamDef, string)>();
        foreach (FamilyParameter p in fm.GetParameters())
        {
            if (p.Definition is InternalDefinition { BuiltInParameter: not BuiltInParameter.INVALID }) continue;
            var value = "";
            try
            {
                value = type is null ? "" : p.StorageType switch
                {
                    StorageType.String => type.AsString(p) ?? "",
                    StorageType.ElementId => famDoc.GetElement(type.AsElementId(p))?.Name ?? "",
                    _ => type.AsValueString(p) ?? "",
                };
            }
            catch { /* no value for this type */ }
            result.Add((new FamilyParamDef
            {
                Name = p.Definition.Name, TargetName = p.Definition.Name, IsShared = p.IsShared, Guid = p.IsShared ? p.GUID.ToString() : "",
                DataType = p.Definition.GetDataType().TypeId, Group = p.Definition.GetGroupTypeId().TypeId,
                IsInstance = p.IsInstance, Formula = p.Formula ?? "", IsReporting = p.IsReporting,
            }, value));
        }
        return result.OrderBy(r => r.Item1.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>All changes in one transaction (one Undo). Order: delete, convert, rename, add, kind/group, formulas.</summary>
    public static List<ReportRow> Apply(Application app, Document famDoc, IReadOnlyList<FamilyParamChange> changes, string sharedFile)
    {
        var report = new List<ReportRow>();
        var fm = famDoc.FamilyManager;
        FamilyParameter? Find(string name) => fm.get_Parameter(name);

        SharedFileScope? shared = null;
        using var t = new Transaction(famDoc, "DocumentLink: family parameters");
        t.Start();
        try
        {
            if (fm.Types.Size == 0) fm.NewType(famDoc.Title);
            foreach (var c in changes.Where(c => c.Delete))
                Try(c.OriginalName!, "deleted", () => fm.RemoveParameter(Find(c.OriginalName!) ?? throw new InvalidOperationException("not found")));

            foreach (var c in changes.Where(c => !c.Delete && c.OriginalName is not null && (c.ConvertToShared || c.ConvertToFamily)))
            {
                var d = c.Def;
                Try(c.OriginalName!, c.ConvertToShared ? "converted to shared" : "converted to family", () =>
                {
                    var fp = Find(c.OriginalName!) ?? throw new InvalidOperationException("not found");
                    if (c.ConvertToShared)
                    {
                        shared ??= new SharedFileScope(app, sharedFile, report);
                        var def = shared.GetOrCreate(d);
                        // Revit refuses a replacement while a parameter with the definition's name exists (the one replaced);
                        // rename it first – formulas follow the rename.
                        if (fp.Definition.Name == def.Name) fm.RenameParameter(fp, fp.Definition.Name + "_dl_tmp");
                        fm.ReplaceParameter(fp, def, new ForgeTypeId(d.Group), d.IsInstance);
                    }
                    else
                    {
                        // Revit wants a different name for the replacement; go via a temporary name.
                        var temp = fm.ReplaceParameter(fp, d.Name + "_dl_tmp", new ForgeTypeId(d.Group), d.IsInstance);
                        fm.RenameParameter(temp, d.Name);
                    }
                });
            }

            foreach (var c in changes.Where(c => !c.Delete && c.OriginalName is not null && c.OriginalName != c.Def.Name))
                Try(c.OriginalName!, $"renamed to {c.Def.Name}", () => fm.RenameParameter(Find(c.OriginalName!) ?? throw new InvalidOperationException("not found"), c.Def.Name));

            foreach (var c in changes.Where(c => !c.Delete && c.OriginalName is null))
            {
                var d = c.Def;
                Try(d.Name, "added", () =>
                {
                    if (d.IsShared)
                    {
                        shared ??= new SharedFileScope(app, sharedFile, report);
                        fm.AddParameter(shared.GetOrCreate(d), new ForgeTypeId(d.Group), d.IsInstance);
                    }
                    else fm.AddParameter(d.Name, new ForgeTypeId(d.Group), new ForgeTypeId(d.DataType), d.IsInstance);
                });
            }

            foreach (var c in changes.Where(c => !c.Delete))
            {
                var d = c.Def;
                var fp = Find(d.Name);
                if (fp is null) continue;
                if (fp.IsInstance != d.IsInstance)
                    Try(d.Name, d.IsInstance ? "made instance" : "made type", () => { if (d.IsInstance) fm.MakeInstance(fp); else fm.MakeType(fp); });
                if (fp.Definition.GetGroupTypeId().TypeId != d.Group && fp.Definition is InternalDefinition idef)
                    Try(d.Name, "group changed", () => idef.SetGroupTypeId(new ForgeTypeId(d.Group)));
            }

            // Formulas last: they may refer to parameters added or renamed above.
            foreach (var c in changes.Where(c => !c.Delete))
            {
                var fp = Find(c.Def.Name);
                if (fp is null || (fp.Formula ?? "") == c.Def.Formula) continue;
                Try(c.Def.Name, c.Def.Formula.Length == 0 ? "formula removed" : "formula set", () => fm.SetFormula(fp, c.Def.Formula.Length == 0 ? null : c.Def.Formula));
            }

            if (t.Commit() != TransactionStatus.Committed)
                report.Add(new ReportRow(famDoc.Title, "rolled back", ReportResult.Error, "Revit rolled back the changes."));
        }
        finally
        {
            shared?.Dispose();
            if (t.HasStarted() && !t.HasEnded()) t.RollBack();
        }
        return report;

        void Try(string item, string action, Action work)
        {
            try { work(); report.Add(new ReportRow(item, action, ReportResult.Ok)); }
            catch (Exception ex) { report.Add(new ReportRow(item, action, ReportResult.Error, ex.Message)); }
        }
    }

    // ---------- Nested ----------

    /// <summary>Nested family instances, one row per family type (Id = one instance of it), with the instance count.</summary>
    public static List<NestedItem> ListNested(Document famDoc) =>
        new FilteredElementCollector(famDoc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .GroupBy(i => i.Symbol.Id.Id())
            .Select(g =>
            {
                var i = g.First();
                return new NestedItem(i.Id.Id(), i.Symbol.Family.Name, i.Symbol.Name, i.Category?.Name ?? "", g.Count());
            })
            .OrderBy(n => n.Family).ThenBy(n => n.Type).ToList();

    /// <summary>Parameters of a nested instance and of its type, with their current association.</summary>
    public static List<NestedParam> ReadNested(Document famDoc, long instanceId)
    {
        var fm = famDoc.FamilyManager;
        var inst = famDoc.GetElement(instanceId.ToElementId()) as FamilyInstance ?? throw new InvalidOperationException("nested element not found");
        var result = new List<NestedParam>();
        void Add(Element host, bool isType)
        {
            foreach (Parameter p in host.Parameters)
            {
                if (p.IsReadOnly && fm.GetAssociatedFamilyParameter(p) is null) continue;
                var can = fm.CanElementParameterBeAssociated(p);
                if (!can) continue;
                result.Add(new NestedParam(p.Definition.Name, isType, p.Definition.GetDataType().TypeId,
                    fm.GetAssociatedFamilyParameter(p)?.Definition.Name ?? "", can));
            }
        }
        Add(inst, false);
        Add(inst.Symbol, true);
        return result.OrderBy(r => r.IsTypeParameter).ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>
    /// Associates nested parameters with host parameters (all instances of that nested type).
    /// <c>Host</c> empty = remove the association; <c>Create</c> = add the host parameter first (same data type).
    /// </summary>
    public static List<ReportRow> Associate(Document famDoc, long instanceId,
        IReadOnlyList<(string Name, bool IsTypeParameter, string Host, bool Create, bool HostIsInstance)> items)
    {
        var report = new List<ReportRow>();
        var fm = famDoc.FamilyManager;
        var first = famDoc.GetElement(instanceId.ToElementId()) as FamilyInstance ?? throw new InvalidOperationException("nested element not found");
        var instances = new FilteredElementCollector(famDoc).OfClass(typeof(FamilyInstance)).Cast<FamilyInstance>()
            .Where(i => i.Symbol.Id == first.Symbol.Id).ToList();

        using var t = new Transaction(famDoc, "DocumentLink: associate nested parameters");
        t.Start();
        if (fm.Types.Size == 0) fm.NewType(famDoc.Title);
        foreach (var it in items)
        {
            try
            {
                FamilyParameter? host = null;
                if (it.Host.Length > 0)
                {
                    host = fm.get_Parameter(it.Host);
                    if (host is null && it.Create)
                    {
                        var sample = it.IsTypeParameter ? first.Symbol.LookupParameter(it.Name) : first.LookupParameter(it.Name);
                        if (sample is null) throw new InvalidOperationException("nested parameter not found");
                        host = fm.AddParameter(it.Host, sample.Definition.GetGroupTypeId(), sample.Definition.GetDataType(), it.HostIsInstance);
                    }
                    if (host is null) throw new InvalidOperationException($"host parameter '{it.Host}' not found");
                }
                var targets = it.IsTypeParameter ? new Element[] { first.Symbol } : instances.Cast<Element>().ToArray();
                foreach (var e in targets)
                {
                    var p = e.LookupParameter(it.Name) ?? throw new InvalidOperationException("nested parameter not found");
                    fm.AssociateElementParameterToFamilyParameter(p, host);
                }
                report.Add(new ReportRow(it.Name, host is null ? "association removed" : $"associated with {host.Definition.Name}", ReportResult.Ok,
                    it.IsTypeParameter ? "type parameter" : $"{targets.Length} instances"));
            }
            catch (Exception ex) { report.Add(new ReportRow(it.Name, "failed", ReportResult.Error, ex.Message)); }
        }
        t.Commit();
        return report;
    }

    /// <summary>Uses the given shared parameter file (backed up once) while open; restores Revit's setting on Dispose.</summary>
    private sealed class SharedFileScope : IDisposable
    {
        private readonly Application _app;
        private readonly string? _previous;
        private readonly DefinitionFile _file;

        public SharedFileScope(Application app, string path, List<ReportRow> report)
        {
            if (string.IsNullOrWhiteSpace(path)) throw new InvalidOperationException("No shared parameter file is set.");
            _app = app;
            _previous = app.SharedParametersFilename;
            var backup = ParameterService.BackupSharedFile(path);
            if (backup is not null) report.Add(new ReportRow(Path.GetFileName(path), "backup", ReportResult.Ok, backup));
            app.SharedParametersFilename = path;
            _file = app.OpenSharedParameterFile() ?? throw new InvalidOperationException($"Revit can't open '{path}'.");
        }

        /// <summary>Definition with the parameter's GUID (or name in group "DocumentLink"); created when missing.</summary>
        public ExternalDefinition GetOrCreate(FamilyParamDef d)
        {
            var guid = System.Guid.TryParse(d.Guid, out var g) ? g : (Guid?)null;
            foreach (DefinitionGroup grp in _file.Groups)
                foreach (Definition x in grp.Definitions)
                    if (x is ExternalDefinition e && (guid is not null ? e.GUID == guid : e.Name == d.Name))
                    {
                        if (e.GetDataType().TypeId != d.DataType) throw new InvalidOperationException($"'{e.Name}' exists in the shared file with another data type");
                        return e;
                    }
            var group = _file.Groups.get_Item("DocumentLink") ?? _file.Groups.Create("DocumentLink");
            var opt = new ExternalDefinitionCreationOptions(d.Name, new ForgeTypeId(d.DataType));
            if (guid is not null) opt.GUID = guid.Value;
            return (ExternalDefinition)group.Definitions.Create(opt);
        }

        public void Dispose()
        {
            try { _app.SharedParametersFilename = _previous ?? ""; } catch { /* keep going */ }
        }
    }
}
