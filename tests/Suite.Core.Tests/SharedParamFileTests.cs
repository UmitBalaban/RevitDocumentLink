using DocumentLink.Core.SharedParams;
using Xunit;

namespace DocumentLink.Tests;

public class SharedParamFileTests
{
    private const string Sample =
        "# This is a Revit shared parameter file.\r\n# Do not edit manually.\r\n" +
        "*META\tVERSION\tMINVERSION\r\nMETA\t2\t1\r\n" +
        "*GROUP\tID\tNAME\r\nGROUP\t1\tIdentity\r\nGROUP\t2\tMEP\r\n" +
        "*PARAM\tGUID\tNAME\tDATATYPE\tDATACATEGORY\tGROUP\tVISIBLE\tDESCRIPTION\tUSERMODIFIABLE\tHIDEWHENNOVALUE\r\n" +
        "PARAM\t11111111-1111-1111-1111-111111111111\tZone\tTEXT\t\t1\t1\tzone code\t1\t0\r\n" +
        "PARAM\t22222222-2222-2222-2222-222222222222\tFlow\tHVAC_AIR_FLOW\t\t2\t0\t\t0\t1\r\n";

    [Fact]
    public void Parse_and_write_round_trip_exactly()
    {
        var f = SharedParamFile.Parse(Sample);
        Assert.Equal(2, f.Groups.Count);
        Assert.Equal(2, f.Params.Count);
        var flow = f.Params[1];
        Assert.Equal(("Flow", "HVAC_AIR_FLOW", 2, false, false, true), (flow.Name, flow.DataType, flow.GroupId, flow.Visible, flow.UserModifiable, flow.HideWhenNoValue));
        Assert.Equal("zone code", f.Params[0].Description);
        Assert.Equal(Sample, f.Write());
    }

    [Fact]
    public void Old_files_without_newer_columns_keep_their_columns()
    {
        var old = Sample.Replace("\tUSERMODIFIABLE\tHIDEWHENNOVALUE", "").Replace("\tzone code\t1\t0", "\tzone code").Replace("\t\t0\t1\r\n", "\t\r\n");
        var f = SharedParamFile.Parse(old);
        Assert.Equal(7, f.ParamColumns.Count);
        Assert.Equal(old, f.Write());
    }

    [Fact]
    public void Unknown_columns_survive()
    {
        var odd = Sample.Replace("HIDEWHENNOVALUE\r\n", "HIDEWHENNOVALUE\tFUTURE\r\n").Replace("\t1\t0\r\nPARAM", "\t1\t0\tx\r\nPARAM").Replace("\t0\t1\r\n", "\t0\t1\ty\r\n");
        var f = SharedParamFile.Parse(odd);
        Assert.Equal("x", f.Params[0].Extra["FUTURE"]);
        Assert.Equal(odd, f.Write());
    }

    [Fact]
    public void Edits_and_checks()
    {
        var f = SharedParamFile.Parse(Sample);
        var g = f.GetOrAddGroup("New");
        Assert.Equal(3, g.Id);
        var copy = f.Params[0].Clone();
        copy.Description = "tab\tand\nnewline";
        f.Params.Add(copy);
        var problems = f.Check();
        Assert.Contains(problems, p => p.Contains("GUID"));
        Assert.Contains(problems, p => p.Contains("2 times"));
        Assert.Contains("tab and newline", f.Write());
        copy.Guid = Guid.NewGuid();
        copy.GroupId = 99;
        Assert.Contains(f.Check(), p => p.Contains("missing group"));
    }

    [Fact]
    public void Save_keeps_utf16_encoding_of_revit_files()
    {
        var path = Path.Combine(Path.GetTempPath(), $"dl_sp_{Guid.NewGuid():N}.txt");
        try
        {
            File.WriteAllText(path, Sample, new System.Text.UnicodeEncoding(false, true));
            var f = SharedParamFile.Load(path);
            f.Params[0].Name = "Zone Code";
            f.Save(path);
            var bytes = File.ReadAllBytes(path);
            Assert.Equal(new byte[] { 0xFF, 0xFE }, bytes.Take(2).ToArray());
            Assert.Equal("Zone Code", SharedParamFile.Load(path).Params[0].Name);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public void Five_hundred_definitions_round_trip()
    {
        var f = new SharedParamFile();
        for (var g = 1; g <= 5; g++) f.Groups.Add(new SpGroup { Id = g, Name = $"G{g}" });
        for (var i = 0; i < 500; i++)
            f.Params.Add(new SpParam { Guid = Guid.NewGuid(), Name = $"P{i:000}", GroupId = i % 5 + 1, Description = $"d{i}" });
        var back = SharedParamFile.Parse(f.Write());
        Assert.Equal(500, back.Params.Count);
        Assert.Empty(back.Check());
        Assert.Equal(f.Write(), back.Write());
    }
}
