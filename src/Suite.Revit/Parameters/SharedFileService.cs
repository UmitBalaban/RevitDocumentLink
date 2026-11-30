using System.Text.Json;
using Autodesk.Revit.ApplicationServices;
using Autodesk.Revit.DB;
using DocumentLink.Core.SharedParams;
using DocumentLink.Infrastructure;

namespace DocumentLink.Core.Revit;

/// <summary>Revit-side helpers of the Shared File Editor (docs/suite/30 cl. 4). API context.</summary>
public static class SharedFileService
{
    private static Dictionary<string, string>? _tokens;

    /// <summary>
    /// Spec ForgeTypeId → DATATYPE token as Revit writes it in shared parameter files (e.g. string → TEXT).
    /// Learned once per Revit version by letting Revit write one definition per spec into a temporary file,
    /// then cached in %AppData%\DocumentLink\spec-tokens-R&lt;ver&gt;.json.
    /// </summary>
    public static Dictionary<string, string> SpecTokens(Application app)
    {
        if (_tokens is not null) return _tokens;
        var cache = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "DocumentLink",
            $"spec-tokens-R{AddinInfo.RevitVersion}.json");
        try
        {
            if (File.Exists(cache))
                return _tokens = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(cache)) ?? new();
        }
        catch (Exception ex) { Log.Error("Spec token cache unreadable – rebuilding", ex); }

        var temp = Path.Combine(Path.GetTempPath(), $"dl_spec_tokens_{Guid.NewGuid():N}.txt");
        var previous = app.SharedParametersFilename;
        var map = new Dictionary<string, string>();
        try
        {
            File.WriteAllText(temp, "");
            app.SharedParametersFilename = temp;
            var file = app.OpenSharedParameterFile();
            var group = file.Groups.Create("tokens");
            var byName = new Dictionary<string, string>();
            var i = 0;
            foreach (var spec in SpecUtils.GetAllSpecs())
            {
                var name = $"t{i++}";
                try
                {
                    group.Definitions.Create(new ExternalDefinitionCreationOptions(name, spec));
                    byName[name] = spec.TypeId;
                }
                catch { /* spec can't be a shared parameter */ }
            }
            foreach (var p in SharedParamFile.Load(temp).Params)
                if (byName.TryGetValue(p.Name, out var id)) map[id] = p.DataType;
        }
        finally
        {
            try { app.SharedParametersFilename = previous ?? ""; } catch { /* keep going */ }
            try { File.Delete(temp); } catch { /* temp */ }
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(cache)!);
            File.WriteAllText(cache, JsonSerializer.Serialize(map));
        }
        catch (Exception ex) { Log.Error("Spec token cache not written", ex); }
        return _tokens = map;
    }

    /// <summary>Opens <paramref name="path"/> with Revit's own reader and returns the number of definitions (null = Revit refused it).</summary>
    public static int? RevitCanRead(Application app, string path)
    {
        var previous = app.SharedParametersFilename;
        try
        {
            app.SharedParametersFilename = path;
            var file = app.OpenSharedParameterFile();
            return file?.Groups.Cast<DefinitionGroup>().Sum(g => g.Definitions.Size);
        }
        catch { return null; }
        finally { try { app.SharedParametersFilename = previous ?? ""; } catch { /* keep going */ } }
    }
}
