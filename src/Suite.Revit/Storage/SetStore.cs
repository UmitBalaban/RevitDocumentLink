using System.Text.Json;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using DocumentLink.Core.Models;

namespace DocumentLink.Core.Revit;

/// <summary>
/// Named view/sheet sets stored in the document (docs/suite/50 cl. 4) in one DataStorage element with our own
/// Extensible Storage schema (field "Json" = the sets as JSON). Other users of the model see the same sets.
/// </summary>
public static class SetStore
{
    private static readonly Guid SchemaGuid = new("8d3f6a2e-4c71-4b9a-9e25-1f0c7a5d2b61");
    private const string Field = "Json";

    private static Schema GetSchema()
    {
        var s = Schema.Lookup(SchemaGuid);
        if (s is not null) return s;
        var b = new SchemaBuilder(SchemaGuid);
        b.SetSchemaName("DocumentLinkSets");
        b.SetVendorId("PRBR");
        b.SetReadAccessLevel(AccessLevel.Public);
        b.SetWriteAccessLevel(AccessLevel.Public);
        b.AddSimpleField(Field, typeof(string));
        return b.Finish();
    }

    private static DataStorage? Find(Document doc)
    {
        var schema = Schema.Lookup(SchemaGuid);
        if (schema is null) return null;
        return new FilteredElementCollector(doc).OfClass(typeof(DataStorage)).Cast<DataStorage>()
            .FirstOrDefault(d => d.GetEntity(schema).IsValid());
    }

    public static List<NamedSet> Read(Document doc)
    {
        var ds = Find(doc);
        if (ds is null) return new List<NamedSet>();
        var json = ds.GetEntity(Schema.Lookup(SchemaGuid)).Get<string>(Field);
        try { return JsonSerializer.Deserialize<List<NamedSet>>(json) ?? new List<NamedSet>(); }
        catch { return new List<NamedSet>(); }
    }

    /// <summary>Writes all sets (own transaction).</summary>
    public static void Write(Document doc, IEnumerable<NamedSet> sets)
    {
        using var t = new Transaction(doc, "DocumentLink: view sets");
        t.Start();
        var schema = GetSchema();
        var ds = Find(doc) ?? DataStorage.Create(doc);
        var e = new Entity(schema);
        e.Set(Field, JsonSerializer.Serialize(sets.Where(s => s.Name.Trim().Length > 0).ToList()));
        ds.SetEntity(e);
        t.Commit();
    }
}
