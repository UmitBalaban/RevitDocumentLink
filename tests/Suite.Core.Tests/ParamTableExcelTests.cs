using DocumentLink.Core.Excel;
using DocumentLink.Core.Models;
using Xunit;

namespace DocumentLink.Tests;

public class ParamTableExcelTests
{
    private static readonly ParamLookups Lookups = new()
    {
        DataTypes = { new("spec.string", "Text"), new("spec.length", "Length") },
        Groups = { new("group.data", "Data"), new("group.ifc", "IFC Parameters") },
        Categories = { new("OST_Walls", "Walls", "Architecture"), new("OST_DuctCurves", "Ducts", "Mechanical") },
    };

    [Fact]
    public void Round_trip_keeps_every_column()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_params_{Guid.NewGuid():N}.xlsx");
        try
        {
            var a = new ParamDef
            {
                Name = "DL_Zone", SharedGroup = "Zones", Guid = "b0b1c2d3-0000-0000-0000-000000000001", DataType = "spec.string",
                Group = "group.data", IsInstance = true, VariesAcrossGroups = true, Description = "zone code",
                UserModifiable = false, Visible = true, HideWhenNoValue = true, Categories = { "OST_Walls", "OST_DuctCurves" },
            };
            var b = new ParamDef { Name = "DL_Len", DataType = "spec.length", IsInstance = false, Categories = { "OST_Walls" } };
            ParamTableExcel.Write(path, new[] { a, b }, Lookups);

            var problems = new List<string>();
            var read = ParamTableExcel.Read(path, Lookups, problems);
            Assert.Empty(problems);
            Assert.Equal(2, read.Count);
            var r = read[0];
            Assert.Equal(("DL_Zone", "Zones", a.Guid, "spec.string", "group.data"), (r.Name, r.SharedGroup, r.Guid, r.DataType, r.Group));
            Assert.Equal((true, true, "zone code", false, true, true), (r.IsInstance, r.VariesAcrossGroups, r.Description, r.UserModifiable, r.Visible, r.HideWhenNoValue));
            Assert.Equal(new[] { "OST_Walls", "OST_DuctCurves" }, r.Categories);
            Assert.False(read[1].IsInstance);
            Assert.Equal("", read[1].Group);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Unknown_labels_are_reported()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_params_{Guid.NewGuid():N}.xlsx");
        try
        {
            ParamTableExcel.Write(path, new[] { new ParamDef { Name = "X", DataType = "Nope", Categories = { "OST_Nope" } } }, Lookups);
            var problems = new List<string>();
            ParamTableExcel.Read(path, Lookups, problems);
            Assert.Equal(2, problems.Count); // data type + category
        }
        finally { File.Delete(path); }
    }
}
