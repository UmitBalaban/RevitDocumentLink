using DocumentLink.Core.Naming;
using DocumentLink.Infrastructure;
using Xunit;

namespace DocumentLink.Tests;

[Collection("ProfileFolder")]
public class ModuleProfileStoreTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), $"dl_mp_{Guid.NewGuid():N}");
    private readonly string _old = ModuleProfileStore.Folder;

    public ModuleProfileStoreTests() => ModuleProfileStore.Folder = _dir;

    public void Dispose()
    {
        ModuleProfileStore.Folder = _old;
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    private static ModuleProfile Sample(string module = "Sheets", string name = "Team") => new()
    {
        Module = module, Name = name,
        Lists = { ["Columns"] = new() { "Drawn By", "Checked By" } },
        Values = { ["NameLocked"] = "True" },
        Recipes = { ["Number"] = new NameRecipe { Tokens = { new NameToken { Kind = TokenKind.Text, Value = "A-" }, new NameToken { Kind = TokenKind.Counter, Start = 101, Digits = 3 } } } },
    };

    [Fact]
    public void Save_load_keeps_lists_values_and_recipes_per_module()
    {
        ModuleProfileStore.Save(Sample());
        ModuleProfileStore.Save(Sample("Views", "Other"));
        var p = Assert.Single(ModuleProfileStore.LoadAll("Sheets"));
        Assert.Equal(new[] { "Drawn By", "Checked By" }, p.List("Columns"));
        Assert.True(p.GetBool("NameLocked", false));
        Assert.Equal("A-101", p.Recipe("Number")!.Build(_ => null, 0));
        Assert.Empty(p.List("Missing"));
        Assert.Single(ModuleProfileStore.LoadAll("Views"));
    }

    [Fact]
    public void Names_are_checked_and_made_unique()
    {
        Assert.NotNull(ModuleProfileStore.Validate("Sheets", "a:b", false));
        ModuleProfileStore.Save(Sample());
        Assert.NotNull(ModuleProfileStore.Validate("Sheets", "Team", mustBeNew: true));
        Assert.Null(ModuleProfileStore.Validate("Views", "Team", mustBeNew: true));
        Assert.Equal("Team (2)", ModuleProfileStore.UniqueName("Sheets", "Team"));
    }

    [Fact]
    public void Import_accepts_only_its_own_module_and_export_round_trips()
    {
        var file = Path.Combine(Path.GetTempPath(), $"dl_mp_{Guid.NewGuid():N}.json");
        try
        {
            ModuleProfileStore.Export(Sample(), file);
            var p = ModuleProfileStore.Import("Sheets", file);
            Assert.Equal("Team", p.Name);
            Assert.Equal(2, p.List("Columns").Count);
            Assert.Throws<InvalidDataException>(() => ModuleProfileStore.Import("Views", file));
            File.WriteAllText(file, "not json");
            Assert.Throws<InvalidDataException>(() => ModuleProfileStore.Import("Sheets", file));
        }
        finally { File.Delete(file); }
    }
}
