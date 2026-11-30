using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using DocumentLink.Core.Models;
using DocumentLink.Core.Staging;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>
/// Family documents of loaded families (docs/suite/50 cl. 8): list, read parameters, add parameters and load back.
/// One family per call so the caller can show progress and cancel between families. API context, no open transaction.
/// </summary>
public static class FamilyDocs
{
    /// <summary>Editable loadable families (no in-place, no system families), sorted by category then name.</summary>
    public static List<FamilyItem> ListFamilies(Document doc) =>
        new FilteredElementCollector(doc).OfClass(typeof(Family)).Cast<Family>()
            .Where(f => f.IsEditable && !f.IsInPlace)
            .Select(f => new FamilyItem(f.Id.Id(), f.Name, f.FamilyCategory?.Name ?? ""))
            .OrderBy(f => f.Category, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

    /// <summary>Opens the family, reads its parameters (built-in ones left out) and closes it without saving.</summary>
    public static List<FamilyParamDef> ReadParameters(Document doc, long familyId)
    {
        var family = doc.GetElement(familyId.ToElementId()) as Family ?? throw new InvalidOperationException("family not found");
        var famDoc = doc.EditFamily(family);
        try
        {
            var result = new List<FamilyParamDef>();
            foreach (FamilyParameter p in famDoc.FamilyManager.GetParameters())
            {
                if (p.Definition is InternalDefinition { BuiltInParameter: not BuiltInParameter.INVALID }) continue;
                result.Add(new FamilyParamDef
                {
                    Name = p.Definition.Name,
                    TargetName = p.Definition.Name,
                    IsShared = p.IsShared,
                    Guid = p.IsShared ? p.GUID.ToString() : "",
                    DataType = p.Definition.GetDataType().TypeId,
                    Group = p.Definition.GetGroupTypeId().TypeId,
                    IsInstance = p.IsInstance,
                    Formula = p.Formula ?? "",
                    IsReporting = p.IsReporting,
                });
            }
            return result.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
        finally
        {
            famDoc.Close(false);
        }
    }

    /// <summary>
    /// Adds <paramref name="parameters"/> to one family and loads it back into <paramref name="doc"/>.
    /// Existing names are skipped; formulas are copied when every parameter they use exists in the destination.
    /// </summary>
    public static List<ReportRow> Transfer(Application app, Document doc, long familyId, IReadOnlyList<FamilyParamDef> parameters, bool copyFormulas)
    {
        var report = new List<ReportRow>();
        var family = doc.GetElement(familyId.ToElementId()) as Family;
        if (family is null) { report.Add(new ReportRow($"family {familyId}", "skip", ReportResult.Error, "family not found")); return report; }

        var familyName = family.Name; // the Family element is replaced when the edited family is loaded back
        var famDoc = doc.EditFamily(family);
        try
        {
            var fm = famDoc.FamilyManager;
            using var defs = parameters.Any(p => p.IsShared) ? new SharedDefinitions(app) : null;
            var added = new List<(FamilyParameter Param, FamilyParamDef Def)>();
            using (var t = new Transaction(famDoc, "DocumentLink: add parameters"))
            {
                t.Start();
                if (fm.Types.Size == 0) fm.NewType(familyName);
                foreach (var p in parameters)
                {
                    var name = p.IsShared ? p.Name : p.TargetName;
                    var label = $"{familyName} · {name}";
                    if (fm.get_Parameter(name) is not null) { report.Add(new ReportRow(label, "skip", ReportResult.Warning, "name exists in the family")); continue; }
                    if (p.IsShared && fm.GetParameters().Any(x => x.IsShared && x.GUID.ToString() == p.Guid))
                    { report.Add(new ReportRow(label, "skip", ReportResult.Warning, "shared parameter (GUID) exists in the family")); continue; }
                    try
                    {
                        var group = new ForgeTypeId(p.Group);
                        var fp = p.IsShared
                            ? fm.AddParameter(defs!.Get(p), group, p.IsInstance)
                            : fm.AddParameter(name, group, new ForgeTypeId(p.DataType), p.IsInstance);
                        added.Add((fp, p));
                        report.Add(new ReportRow(label, "added", ReportResult.Ok, $"{(p.IsShared ? "shared" : "family")}, {(p.IsInstance ? "instance" : "type")}"));
                    }
                    catch (Exception ex) { report.Add(new ReportRow(label, "failed", ReportResult.Error, ex.Message)); }
                }

                if (copyFormulas)
                    foreach (var (fp, p) in added.Where(a => a.Def.Formula.Length > 0))
                    {
                        try { fm.SetFormula(fp, Rename(p.Formula, parameters)); }
                        catch (Exception ex)
                        {
                            report.Add(new ReportRow($"{familyName} · {fp.Definition.Name}", "formula not copied", ReportResult.Warning, ex.Message));
                        }
                    }
                t.Commit();
            }

            if (added.Count > 0)
            {
                famDoc.LoadFamily(doc, new OverwriteOptions());
                report.Add(new ReportRow(familyName, "loaded", ReportResult.Ok, $"{added.Count} parameters added"));
            }
            return report;
        }
        finally
        {
            famDoc.Close(false);
        }
    }

    /// <summary>Formulas refer to source names; renamed copies must be referenced by their new names.</summary>
    private static string Rename(string formula, IReadOnlyList<FamilyParamDef> parameters)
    {
        foreach (var p in parameters.Where(p => !p.IsShared && p.TargetName != p.Name))
            formula = System.Text.RegularExpressions.Regex.Replace(formula,
                $@"(?<![\w]){System.Text.RegularExpressions.Regex.Escape(p.Name)}(?![\w])", p.TargetName);
        return formula;
    }

    /// <summary>Loads the edited family over the project's copy; values in the project are kept.</summary>
    private sealed class OverwriteOptions : IFamilyLoadOptions
    {
        public bool OnFamilyFound(bool familyInUse, out bool overwriteParameterValues)
        {
            overwriteParameterValues = false;
            return true;
        }

        public bool OnSharedFamilyFound(Family sharedFamily, bool familyInUse, out FamilySource source, out bool overwriteParameterValues)
        {
            source = FamilySource.Family;
            overwriteParameterValues = false;
            return true;
        }
    }
}

/// <summary>
/// ExternalDefinitions with a given GUID, name and data type, made in a temporary shared parameter file
/// (adding a shared parameter to a family needs one). While the scope is open Revit uses the temporary file
/// (definitions are only valid while their file is the current one); Dispose restores Revit's setting.
/// </summary>
public sealed class SharedDefinitions : IDisposable
{
    private static readonly string TempPath = Path.Combine(Path.GetTempPath(), $"dl_transfer_{Guid.NewGuid():N}.txt");
    private readonly Application _app;
    private readonly string? _previous;
    private readonly DefinitionGroup _group;

    public SharedDefinitions(Application app)
    {
        _app = app;
        _previous = app.SharedParametersFilename;
        if (!File.Exists(TempPath)) File.WriteAllText(TempPath, "");
        app.SharedParametersFilename = TempPath;
        var file = app.OpenSharedParameterFile() ?? throw new InvalidOperationException("temporary shared parameter file could not be opened");
        _group = file.Groups.get_Item("Transfer") ?? file.Groups.Create("Transfer");
    }

    public ExternalDefinition Get(FamilyParamDef p)
    {
        var guid = System.Guid.Parse(p.Guid);
        return _group.Definitions.Cast<Definition>().OfType<ExternalDefinition>().FirstOrDefault(d => d.GUID == guid)
               ?? (ExternalDefinition)_group.Definitions.Create(
                   new ExternalDefinitionCreationOptions(p.Name, new ForgeTypeId(p.DataType)) { GUID = guid });
    }

    public void Dispose()
    {
        try { _app.SharedParametersFilename = _previous ?? ""; } catch { /* keep going */ }
    }
}
