using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput TableInput(string json)
    {
        var dir = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(dir, "data", "rule-tables.json"), json);
        return new ModContentInput("courtyard", dir, false) { EnableTables = true };
    }

    private static ModContentInput TableBase => new("test-base", PrimaryModDirectoryPath, true);

    private static ModLoadout TableLoadout()
    {
        var main = CreateContext(CreateTempProjectDataRoot(), "courtyard", ModType.Game);
        main = main with { Manifest = main.Manifest with { Capabilities = [new("data.tables", "1.0")] } };
        return new ModLoadout(main, []);
    }

    [Fact]
    public async Task TierZeroAndFallbackFollowColumnChoiceAndFinalPatch()
    {
        var input = TableInput("""
            [{"id":"range","tags":["sword"],
              "columns":{"legacy":{"type":"integer","default":3,"inheritZero":true},
                         "direct":{"type":"integer","default":1},"note":{"type":"text","nullable":true,"default":null}},
              "base":{"legacy":4,"direct":4},
              "rows":[{"id":"novice","to":10,"includeTo":false,"values":{"direct":2}},
                      {"id":"ten","from":10,"to":10,"values":{"direct":0,"legacy":0}},
                      {"id":"first","from":1,"to":1,"priority":1,"values":{"direct":8}}],
              "links":[{"id":"actor","kind":"character","target":"ally_warrior","from":10}]}]
            """);
        WriteStory(input.ModDirectoryPath, "tier.story", """
            # tier_check
            change_silver(table_value('range', 'legacy', 10))
            size = table_value('range', 'direct', 10)
            if table_null('range', 'note', 10) and table_tagged('range', 'sword')
              person = table_target('range', 10, 0)
            """);
        var loader = new JsonContentLoader();
        var loaded = loader.LoadModContent([TableBase, input]);
        var session = new GameSession(new GameState(), loaded.Repository, capabilities: TableLoadout().Capabilities);
        await session.StoryService.ExecuteAsync("tier_check");
        Assert.Equal(4, session.State.Currency.Silver);
        Assert.Equal(0, session.State.Story.Variables["size"].Number);
        Assert.Equal("ally_warrior", session.State.Story.Variables["person"].Text);
        var catalog = loaded.Repository.Tables;
        Assert.Equal("range", Assert.Single(catalog.Tagged("sword")));
        Assert.Equal("actor", Assert.Single(catalog.References("character", "ally_warrior")).Link.Id);
        var table = catalog.Get("range");
        Assert.Empty(table.At(9));
        Assert.Equal(8, table.Read("direct", 1)!.Value.Number);
        Assert.Equal(2, table.Read("direct", 9)!.Value.Number);
        Assert.Equal(4, table.Read("direct", 11)!.Value.Number);
        var patch = CreateSparseAddonDirectory();
        WritePatch(patch, """
            {"format":2,"operations":[{"op":"remove","target":{"kind":"ruleTable","id":"range"},"path":["base"]}]}
            """);
        var alternate = loader.LoadModContent([TableBase, input, new ModContentInput("alt", patch, false) { EnableTables = true }]);
        Assert.Equal(3, alternate.Repository.Tables.Get("range").Read("legacy", 10)!.Value.Number);
        Assert.Equal(1, alternate.Repository.Tables.Get("range").Read("direct", 11)!.Value.Number);
        Assert.Equal(4, table.Read("legacy", 10)!.Value.Number);
        Assert.Equal("alt", alternate.Report.History("ruleTable", "range").Last().ModId);
    }

    [Theory]
    [InlineData("""[{"id":"x","rows":[{"id":"a","to":3},{"id":"b","from":3}]}]""", "重叠")]
    [InlineData("""[{"id":"x","links":[{"id":"a","kind":"ruleTable","target":"x"}]}]""", "循环")]
    [InlineData("""[{"id":"x","columns":{"v":{"type":"integer","default":3,"max":2}}}]""", "区间")]
    [InlineData("""[{"id":"x","base":{"other":false}}]""", "未声明")]
    [InlineData("""[{"id":"x","rows":[{"id":"a","to":0,"includeTo":false}]}]""", "空区间")]
    public void MalformedTierFailsBeforePlay(string json, string reason)
    {
        var ex = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadModContent([TableBase, TableInput(json)]));
        Assert.Contains(reason, ex.Message);
        Assert.Contains("courtyard", ex.Message);
    }

    [Fact]
    public void RemovedTargetReportsBothPackagesAndMissingCapabilityBlocksAccess()
    {
        var input = TableInput("""
            [{"id":"source","links":[{"id":"to","kind":"ruleTable","target":"dest"}]},{"id":"dest"}]
            """);
        var patch = CreateSparseAddonDirectory();
        WritePatch(patch, """
            {"format":2,"operations":[{"op":"remove","target":{"kind":"ruleTable","id":"dest"},"path":[]}]}
            """);
        var loader = new JsonContentLoader();
        var other = new ModContentInput("cleanup", patch, false);
        Assert.Contains("data.tables", Assert.Throws<ContentLoadException>(() => loader.LoadModContent([TableBase,input,other])).Message);
        var error = Assert.Throws<ContentLoadException>(() => loader.LoadModContent([TableBase,input,other with { EnableTables = true }]));
        Assert.Contains("courtyard", error.Message);
        Assert.Contains("cleanup", error.Message);
        Assert.Contains("dest", error.Message);
        Assert.Contains("operation 0", error.Message);
    }
}
