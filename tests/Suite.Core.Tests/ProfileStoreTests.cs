using DocumentLink.Core.Models;
using DocumentLink.Infrastructure;
using Xunit;

namespace DocumentLink.Tests;

// ProfileStore.Folder is static, so these tests must not run in parallel with each other.
[Collection(nameof(ProfileStoreTests))]
public sealed class ProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "DocumentLink.Tests", "profiles-" + Guid.NewGuid().ToString("N"));
    private readonly string _previous = ProfileStore.Folder;

    public ProfileStoreTests() => ProfileStore.Folder = _dir;

    public void Dispose()
    {
        ProfileStore.Folder = _previous;
        try { Directory.Delete(_dir, true); } catch { /* temp */ }
    }

    private static Profile Sample(string name = "Ducts – MEP") => new()
    {
        Name = name,
        Tab = SourceTab.Model,
        Scope = ElementScope.ActiveView,
        Sources = { "OST_DuctCurves", "OST_DuctTerminal" },
        Parameters =
        {
            new() { Key = "I|BIP:ALL_MODEL_MARK", Name = "Mark" },
            new() { Key = "T|SHR:6f1c0000-0000-0000-0000-000000000001", Name = "Insulation Thickness" },
        },
        SingleSheet = true,
        ProtectReadOnly = true,
    };

    [Theory]
    [InlineData("", "empty")]
    [InlineData("  ", "empty")]
    [InlineData(" Ducts", "space")]
    [InlineData("Ducts/MEP", "can't contain")]
    [InlineData("A:B", "can't contain")]
    [InlineData("Ducts [v2]", "can't contain")]
    [InlineData("Ducts.", "dot")]
    public void Invalid_names_are_rejected(string name, string expected)
    {
        Assert.Contains(expected, ProfileStore.Validate(name, mustBeNew: true));
    }

    [Fact]
    public void Valid_name_and_duplicates()
    {
        Assert.Null(ProfileStore.Validate("Ducts – MEP (Level 1)", mustBeNew: true));
        ProfileStore.Save(Sample("Ducts"));
        Assert.Contains("already exists", ProfileStore.Validate("ducts", mustBeNew: true));
        Assert.Null(ProfileStore.Validate("ducts", mustBeNew: true, except: "Ducts")); // renaming to a case change
    }

    [Fact]
    public void Save_and_load_keep_everything()
    {
        ProfileStore.Save(Sample());

        var p = Assert.Single(ProfileStore.LoadAll());

        Assert.Equal("Ducts – MEP", p.Name);
        Assert.Equal(ElementScope.ActiveView, p.Scope);
        Assert.Equal(new[] { "OST_DuctCurves", "OST_DuctTerminal" }, p.Sources);
        Assert.Equal(new[] { "Mark", "Insulation Thickness" }, p.Parameters.Select(x => x.Name));
        Assert.True(p.SingleSheet);
        Assert.True(p.ProtectReadOnly);
        Assert.Equal(Profile.CurrentFormat, p.Format);
        Assert.DoesNotContain("ParameterKeys", File.ReadAllText(Path.Combine(_dir, "Ducts – MEP.json")));
        Assert.Contains("\"ActiveView\"", File.ReadAllText(Path.Combine(_dir, "Ducts – MEP.json"))); // enums as text
    }

    [Fact]
    public void Rename_moves_the_file()
    {
        var p = Sample("Old");
        ProfileStore.Save(p);

        ProfileStore.Rename(p, "New");

        Assert.Equal("New", Assert.Single(ProfileStore.LoadAll()).Name);
        Assert.False(File.Exists(Path.Combine(_dir, "Old.json")));
    }

    [Fact]
    public void Rename_to_an_existing_name_fails()
    {
        ProfileStore.Save(Sample("A"));
        var b = Sample("B");
        ProfileStore.Save(b);

        Assert.Throws<ArgumentException>(() => ProfileStore.Rename(b, "A"));
        Assert.Equal(new[] { "A", "B" }, ProfileStore.LoadAll().Select(p => p.Name));
    }

    [Fact]
    public void Unique_name_adds_a_number()
    {
        ProfileStore.Save(Sample("Ducts"));
        ProfileStore.Save(Sample("Ducts (2)"));
        Assert.Equal("Ducts (3)", ProfileStore.UniqueName("Ducts"));
        Assert.Equal("Pipes", ProfileStore.UniqueName("Pipes"));
    }

    [Fact]
    public void Old_format_with_parameter_keys_is_read_and_upgraded_on_save()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "Legacy.json"),
            "{ \"Name\": \"Legacy\", \"Tab\": 0, \"Scope\": 0, \"Sources\": [\"OST_Doors\"], \"ParameterKeys\": [\"I|BIP:ALL_MODEL_MARK\"], \"SortByType\": false, \"SingleSheet\": false }");

        var p = Assert.Single(ProfileStore.LoadAll());
        Assert.Equal("ALL_MODEL_MARK", Assert.Single(p.AllParameters()).Name);

        ProfileStore.Save(p);
        var saved = File.ReadAllText(Path.Combine(_dir, "Legacy.json"));
        Assert.DoesNotContain("ParameterKeys", saved);
        Assert.Contains("I|BIP:ALL_MODEL_MARK", saved);
    }

    [Fact]
    public void Import_and_export_round_trip()
    {
        var file = Path.Combine(Path.GetTempPath(), "DocumentLink.Tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            ProfileStore.Export(Sample(), file);
            var p = ProfileStore.Import(file);
            Assert.Equal("Ducts – MEP", p.Name);
            Assert.Equal(2, p.Parameters.Count);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Import_rejects_files_that_are_not_profiles()
    {
        var file = Path.Combine(Path.GetTempPath(), "DocumentLink.Tests", Guid.NewGuid().ToString("N") + ".json");
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        try
        {
            File.WriteAllText(file, "{ \"hello\": 1 }");
            Assert.Throws<InvalidDataException>(() => ProfileStore.Import(file));
            File.WriteAllText(file, "not json");
            Assert.Throws<InvalidDataException>(() => ProfileStore.Import(file));
        }
        finally { File.Delete(file); }
    }
}
