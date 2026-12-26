using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("absent", "quest → roads → absent")]
    [InlineData("quest", "quest → roads → quest")]
    [InlineData("other", "quest → roads → other")]
    public void Composition_DependencyDiagnosticsKeepTheSelectedRoot(string dependency, string expected)
    {
        var root = CreateTempProjectDataRoot();
        var resolver = new ModLoadoutResolver([
            CreateContext(root, "game", ModType.Game), CreateContext(root, "other", ModType.Game),
            CreateContext(root, "quest", ModType.Addon, ["roads"]),
            CreateContext(root, "roads", ModType.Addon, [dependency])]);
        var error = Assert.Throws<InvalidOperationException>(() => resolver.Resolve("game", ["quest"]));
        Assert.Contains(expected, error.Message);
        Assert.Contains("game", error.Message);
    }

    [Fact]
    public void Composition_SharedDependencyIsResolvedOnceAndOptionalFailureDoesNotClaimAGroup()
    {
        var root = CreateTempProjectDataRoot();
        var common = CreateContext(root, "shared", ModType.Addon, ["game"]);
        common = common with { Manifest = common.Manifest with {
            Capabilities = [new("missing.action", "1.0", Optional: true, ExclusiveGroup: "price")]
        } };
        var east = CreateContext(root, "east", ModType.Addon, ["shared"]);
        east = east with { Manifest = east.Manifest with {
            Capabilities = [new("data.constants", "1.0", ExclusiveGroup: "price")],
            DependencyVersions = new Dictionary<string, string> { ["shared"] = "1" }
        } };
        var resolver = new ModLoadoutResolver([CreateContext(root, "game", ModType.Game), east,
            CreateContext(root, "west", ModType.Addon, ["shared"]), common]);
        var selection = resolver.Resolve("game", ["west", "east", "west"]);
        Assert.Equal(["game", "shared", "west", "east"], selection.ModsInLoadOrder.Select(mod => mod.ModId));
        Assert.Equal("data.constants", Assert.Single(selection.Capabilities.Enabled));
        var warning = Assert.Single(selection.Capabilities.Warnings);
        Assert.Contains("east → shared", warning);
        Assert.Contains("west → shared", warning);
    }

    [Theory]
    [InlineData("missing.action", "1.0", "未提供")]
    [InlineData("rules.foundation", "1.11", "1.10")]
    [InlineData("data.constants", "2.0", "1.0")]
    public async Task Composition_T3688RejectedDependencyPreservesPreviousSession(string id, string version, string actual)
    {
        var root = CreateTempProjectDataRoot();
        var main = CreateContext(root, "test-base", ModType.Game);
        var common = CreateContext(root, "shared", ModType.Addon, ["test-base"]);
        var roads = CreateContext(root, "roads", ModType.Addon, ["shared"]);
        var quest = CreateContext(root, "quest", ModType.Addon, ["roads"]);
        ModLoadout Resolve(ModContext candidate) =>
            new ModLoadoutResolver([main, candidate, roads, quest]).Resolve("test-base", ["quest"]);
        var active = Resolve(common);
        var content = new JsonContentLoader { StoryCommandValidator = active.ValidateStoryCommand }
            .LoadModContent([new("test-base", PrimaryModDirectoryPath, true)]);
        var session = new Game.Application.GameSession(new GameState(), content.Repository, capabilities: active.Capabilities);
        await session.StoryService.ExecuteAsync("test_story");
        Assert.Equal(1, session.State.Currency.Silver);
        var candidate = common with { Manifest = common.Manifest with {
            Capabilities = [new("data.tables", "1.0"), new(id, version)]
        } };
        var error = Assert.Throws<InvalidOperationException>(() => Resolve(candidate));
        foreach (var detail in new[] { "test-base", "quest → roads → shared", "capabilities[1]", id, version, actual })
            Assert.Contains(detail, error.Message);
        await session.StoryService.ExecuteAsync("test_story");
        Assert.Equal(2, session.State.Currency.Silver);
        Assert.Empty(active.Capabilities.Enabled);
    }

    [Fact]
    public void Composition_PackagePinsAndClientVersionsAreIndependent()
    {
        var root = CreateTempProjectDataRoot();
        var game = CreateContext(root, "game", ModType.Game);
        var patch = CreateContext(root, "patch", ModType.Addon, ["game"]);
        var top = CreateContext(root, "top", ModType.Addon, ["patch"]);
        ModContext WithPin(string version) => patch with { Manifest = patch.Manifest with {
            MinClientVersion = "1.1.0", DependencyVersions = new Dictionary<string, string> { ["game"] = version }
        } };
        var error = Assert.Throws<InvalidOperationException>(() => new ModLoadout(game, [WithPin("1.0"), top]));
        Assert.Contains("dependencyVersions.game", error.Message);
        Assert.Contains("top → patch", error.Message);
        Assert.Contains("实际「1」", error.Message);
        var valid = new ModLoadout(game, [WithPin("1"), top]);
        valid.ValidateClientVersion("1.1");
        var client = Assert.Throws<InvalidOperationException>(() => valid.ValidateClientVersion("1.0.9"));
        Assert.Contains("minClientVersion", client.Message);
        Assert.Contains("top → patch", client.Message);
    }

    [Fact]
    public void Composition_DirectCallCannotSkipDependencyOrApplyItTwice()
    {
        var root = CreateTempProjectDataRoot();
        var game = CreateContext(root, "game", ModType.Game);
        var a = CreateContext(root, "a", ModType.Addon, ["game"]);
        var b = CreateContext(root, "b", ModType.Addon, ["a"]);
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(game, [b]));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(game, [b, a]));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(game, [a, a]));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(
            CreateContext(root, "other", ModType.Game, ["a"]), [a]));
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadModContent([
            new("test-base", PrimaryModDirectoryPath, true), new("test-base", CreateSparseAddonDirectory(), false)]));
    }

    [Theory]
    [InlineData("\"dependencies\":[]")]
    [InlineData("\"dependencyVersions\":{\"game\":\"1\",\"game\":\"2\"}")]
    [InlineData("\"dependencyVersions\":{\"unknown\":\"1\"}")]
    [InlineData("\"dependencyVersions\":{\"game\":\"\"}")]
    [InlineData("\"dependencyVersions\":{\"game\":1}")]
    public void Composition_RejectsAmbiguousManifest(string extra)
    {
        var directory = CreateSparseAddonDirectory();
        File.WriteAllText(Path.Combine(directory, "mod.json"), $$"""
            {"id":"offer","name":"Offer","type":"addon","saveImpact":"gameplay","version":"1",
             "dependencies":["game"],{{extra}} }
            """);
        Assert.Throws<InvalidOperationException>(() => ModRegistry.LoadMod(CreateTempProjectDataRoot(), directory));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Composition_ReintroducingRemovedDefinitionHonorsExclusive(bool exclusive)
    {
        var source = ConstantAddon("origin", """[{"id":"bridge.toll","type":"integer","value":9}]""");
        var next = ConstantAddon("next", """[{"id":"bridge.toll","type":"integer","value":2}]""");
        var folder = CreateSparseAddonDirectory();
        WritePatch(folder, $$"""
            {"format":2,"operations":[
              {"op":"remove","exclusive":{{(exclusive ? "true" : "false")}},"target":{"kind":"constant","id":"bridge.toll"} }
            ]}
            """);
        LoadedModContent Load() => new JsonContentLoader().LoadModContent([
            new("test-base", PrimaryModDirectoryPath, true), source,
            new("remove", folder, false) { EnableConstants = true }, next]);
        if (exclusive)
        {
            var error = Assert.Throws<ContentLoadException>(Load);
            Assert.Contains("独占", error.Message);
            Assert.Contains("next", error.Message);
        }
        else
        {
            var warning = Assert.Single(Load().Report.Warnings);
            Assert.Equal("remove", warning.PreviousModId);
            Assert.Equal("next", warning.CurrentModId);
        }
    }

    [Fact]
    public void Composition_ExclusiveCannotBeClaimedByOverwritingFirst()
    {
        var second = StatPatch(55) + "," + StatPatch(55, exclusive: true);
        var error = Assert.Throws<ContentLoadException>(() => ComposePatches(StatPatch(49), second));
        Assert.Contains("pack1", error.Message);
        Assert.Contains("operation 1", error.Message);
    }

    [Fact]
    public void Composition_MutuallyExclusiveFeaturesExplainBothOwners()
    {
        var root = CreateTempProjectDataRoot();
        ModContext Branch(string id, string feature)
        {
            var mod = CreateContext(root, id, ModType.Addon, ["game"]);
            return mod with { Manifest = mod.Manifest with {
                Capabilities = [new(feature, "1.0", ExclusiveGroup: "prices")]
            } };
        }
        var resolver = new ModLoadoutResolver([CreateContext(root, "game", ModType.Game),
            Branch("priceA", "data.constants"), Branch("priceB", "data.tables"),
            CreateContext(root, "east", ModType.Addon, ["priceA"]),
            CreateContext(root, "west", ModType.Addon, ["priceB"])]);
        var error = Assert.Throws<InvalidOperationException>(() => resolver.Resolve("game", ["west", "east"]));
        Assert.Contains("west → priceB", error.Message);
        Assert.Contains("east → priceA", error.Message);
        Assert.Contains("prices", error.Message);
    }

    [Fact]
    public async Task Composition_LoadDuringReviewExpiresTicketAndCannotChargeRestoredSlot()
    {
        var pending = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var host = new ModGameplayTests.Host(0, 0, 0) { Pending = pending.Task, DelayUntil = 4 };
        var session = Workshop(host, 1, 2, 2);
        session.State.Adventure.SetRound(6);
        var save = RoundTripTask(session);
        var operation = session.StoryService.ExecuteAsync("carve");
        var ticket = Assert.IsType<Game.Application.StoryRequestTicket>(session.Execution.Pending);
        session.SaveGameService.LoadSave(save);
        Assert.Equal("expired", ticket.Result);
        Assert.Null(session.Execution.Pending);
        Assert.False(session.Execution.CancelRequest(ticket));
        pending.SetResult(0);
        try { await operation; } catch (OperationCanceledException) { }
        Assert.True(session.Execution.CanSave);
        Assert.Null(session.Profile.PaymentSnapshot());
        Assert.Equal(1, session.Profile.Yuanbao);
        Assert.Equal(2, session.State.Inventory.GetStack(session.ContentRepository.GetItem("healing_potion")).Quantity);
        Assert.Equal(Bonus(StatType.MaxHp, 1), Refined(session).ExtraAffixes[0]);
    }

    private static LoadedModContent ComposePatches(params string[] groups)
    {
        var inputs = new List<ModContentInput> { new("test-base", PrimaryModDirectoryPath, true) };
        foreach (var group in groups)
        {
            var folder = CreateSparseAddonDirectory();
            WritePatch(folder, $$"""{"format":2,"operations":[{{group}}]}""");
            inputs.Add(new("pack" + inputs.Count, folder, false));
        }
        return new JsonContentLoader().LoadModContent(inputs);
    }

    private const string Warrior = """{"kind":"character","id":"ally_warrior"}""";
    private const string SampleMap = """{"kind":"map","id":"sample_map"}""";

    private static string StatPatch(int amount, bool whole = false, bool exclusive = false) => whole
        ? $$"""
            {"op":"set","target":{{Warrior}},"path":["stats"],"exclusive":{{(exclusive ? "true" : "false")}},
             "value":{"max_hp":{{amount}},"speed":35,"movement":3,"max_mp":10} }
            """
        : $$"""
            {"op":"merge","target":{{Warrior}},"exclusive":{{(exclusive ? "true" : "false")}},
             "value":{"stats":{"max_hp":{{amount}} } } }
            """;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Composition_ReportsActualOwnerAcrossWholeAndPartialReplacement(bool whole)
    {
        var loaded = ComposePatches(StatPatch(52, whole), StatPatch(58, !whole), StatPatch(62, whole));
        Assert.Equal(["pack1", "pack2"], loaded.Report.Warnings.Select(w => w.PreviousModId));
        Assert.Equal(["pack2", "pack3"], loaded.Report.Warnings.Select(w => w.CurrentModId));
        Assert.All(loaded.Report.Warnings, w => Assert.EndsWith("/stats/max_hp", w.Target));
        Assert.Equal(4, loaded.Report.History("character", "ally_warrior").Count());
    }

    [Fact]
    public void Composition_EqualWritesAndSiblingUpdatesAreNotConflicts()
    {
        var sibling = $$"""{"op":"set","target":{{Warrior}},"path":["stats","speed"],"value":39}""";
        var loaded = ComposePatches(StatPatch(48, exclusive: true), sibling);
        Assert.Empty(loaded.Report.Warnings);
        var overwritten = ComposePatches(StatPatch(48), StatPatch(48, whole: true), StatPatch(51));
        Assert.Equal("pack2", Assert.Single(overwritten.Report.Warnings).PreviousModId);
        var masked = ComposePatches(StatPatch(48, true), StatPatch(51), StatPatch(55, true));
        Assert.Equal(["pack1", "pack2"], masked.Report.Warnings.Select(w => w.PreviousModId));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(false, false)]
    public void Composition_ExclusiveIsSymmetricAndSurvivesOwnerUpdates(bool firstWhole, bool secondWhole)
    {
        var locked = StatPatch(48, firstWhole, true);
        var write = StatPatch(48, secondWhole);
        foreach (var combination in new[] { new[] { locked + "," + StatPatch(48), write }, new[] { write, locked } })
        {
            var error = Assert.Throws<ContentLoadException>(() => ComposePatches(combination));
            Assert.Contains("独占", error.Message);
            Assert.Contains("pack1", error.Message);
            Assert.Contains("pack2", error.Message);
            Assert.Contains("/stats", error.Message);
        }
    }

    [Fact]
    public void Composition_RemoveAndRestoreHaveSeparateOwners()
    {
        var remove = $$"""{"op":"remove","target":{{Warrior}},"path":["stats","max_hp"]}""";
        var loaded = ComposePatches(StatPatch(56), remove, StatPatch(56));
        Assert.Equal(["pack1", "pack2"], loaded.Report.Warnings.Select(w => w.PreviousModId));
        var locked = remove.Replace("\"remove\"", "\"remove\",\"exclusive\":true", StringComparison.Ordinal);
        Assert.Contains("独占", Assert.Throws<ContentLoadException>(() => ComposePatches(locked, StatPatch(44))).Message);
    }

    [Fact]
    public void Composition_AppendAndReorderKeepItemOwnership()
    {
        static string Add(string id) => $$"""
            {"op":"append","target":{{SampleMap}},"path":["locations"],
             "values":[{"id":"{{id}}","position":{"x":1,"y":2},"description":"旧","picture":null,"events":[]}]}
            """;
        var move = $$"""
            {"op":"moveBefore","target":{{SampleMap}},"path":["locations"],
             "item":{"id":"north"},"anchor":{"id":"sample_location"} }
            """;
        var edit = $$"""
            {"op":"set","target":{{SampleMap}},"path":["locations",{"id":"north"},"description"],"value":"新"}
            """;
        var loaded = ComposePatches(Add("north"), Add("south"), move, edit);
        var warning = Assert.Single(loaded.Report.Warnings);
        Assert.Equal("pack1", warning.PreviousModId);
        Assert.Equal("pack4", warning.CurrentModId);
        Assert.EndsWith("/locations/@north/description", warning.Target);
        Assert.Equal("north", loaded.Repository.GetMap("sample_map").Locations[0].Id);
        Assert.Throws<ContentLoadException>(() => ComposePatches(Add("north"), Add("north")));
    }
}
