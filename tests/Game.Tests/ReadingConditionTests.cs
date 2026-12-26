using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private sealed class NoReadingDraw : IRandomService
    {
        public double NextDouble() => throw new InvalidOperationException("Unexpected reading draw.");
        public int NextInt(int minInclusive, int maxExclusive) => throw new InvalidOperationException("Unexpected reading draw.");
    }

    private static ModManifest ReadingManifest() =>
        new("leaf", "Leaf", "1", ModType.Addon, SaveImpact.Gameplay, Dependencies: [])
        {
            Capabilities = [new("ui.conditions", "1.0"), new("state.scoped", "1.0")],
            States = [
                new("n", "profile", "int", JsonSerializer.SerializeToElement(0), "story"),
                new("active", "preference", "bool", JsonSerializer.SerializeToElement(true), "rule"),
                new("slot", "save", "int", JsonSerializer.SerializeToElement(0), "story"),
                new("hits", "battle", "int", JsonSerializer.SerializeToElement(0), "rule")
            ]
        };

    private static ModContentInput ReadPack(string rows, ModManifest? manifest = null)
    {
        manifest ??= ReadingManifest();
        var pack = MediaPack(manifest.Id);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "conditions.json"), "[" + rows + "]");
        return pack with { ConditionSource = ModStateDeclaration.ReadingSource(manifest) };
    }

    private static GameSession ReadSession(ModContentInput pack, string game = "first")
    {
        var loaded = MediaContent(pack);
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, game, new ModManifest(game, game, "1", ModType.Game,
            SaveImpact.Structural, Dependencies: []));
        var loadout = new ModLoadout(main, [new ModContext(root, pack.ModDirectoryPath, ReadingManifest())]);
        return new GameSession(new GameState(), loaded.Repository, randomService: new NoReadingDraw(),
            capabilities: loadout.Capabilities);
    }

    [Fact]
    public async Task Reading62_TitleAndStoryUseOneRuleWithoutASlotOrRandom()
    {
        var pack = ReadPack("""
            {"id":"shared","contexts":["title","game"],"when":"state_get('leaf:active') and floor((state_get('leaf:n') + 1) * 2 / 3) >= 2"},
            {"id":"open","contexts":["title","game"],"when":{
              "if":"not condition('leaf:shared')","then":false,
              "elif":[{"if":"is_title","then":"true or 1 / 0 == 5"},{"if":"is_title","then":false}],
              "else":{"if":"has_input('who')","then":"input_text('who') == '甲'","else":false}}}
            """);
        WriteStory(pack.ModDirectoryPath, "leaf.story", """
            # reading_start
            state_number('leaf:n', 2)
            if condition('leaf:open')
              change_silver(7)
            """);
        var session = ReadSession(pack);
        var first = session.Conditions.Capture(ReadingContext.Title);
        Assert.False(first.Evaluate("leaf:open"));
        Assert.Null(session.Profile.ModValues);
        await session.StoryService.ExecuteAsync("reading_start",
            new StoryExecutionContext(new Dictionary<string, ExpressionValue> { ["who"] = ExpressionValue.FromString("甲") }));
        Assert.Equal(7, session.State.Currency.Silver);
        Assert.False(first.Evaluate("leaf:shared"));
        var current = session.Conditions.Capture(ReadingContext.Title);
        Assert.True(current.Evaluate("leaf:open"));
        Assert.True(current.Evaluate("leaf:open"));
        Assert.False(ReadSession(pack, "second").Conditions.Capture(ReadingContext.Title).Evaluate("leaf:open"));
        var restored = ReadSession(pack);
        restored.ProfileService.LoadProfile(session.ProfileService.CreateProfileRecord());
        Assert.True(restored.Conditions.Capture(ReadingContext.Title).Evaluate("leaf:open"));
        restored.ModState.BindPreferences(null, _ => { });
        restored.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.False(restored.Conditions.Capture(ReadingContext.Title).Evaluate("leaf:open"));
        session.Retire();
        Assert.False(current.TryEvaluate("leaf:open", out _, out var error));
        Assert.Contains("失效", error);
    }

    [Fact]
    public void Reading62_WindowClosureAndSlotReplacementInvalidateFrames()
    {
        var session = ReadSession(ReadPack("""
            {"id":"safe","contexts":["game"],"when":"not has_state('leaf:hits') or state_get('leaf:hits') > 0"},
            {"id":"strict","contexts":["game"],"when":"state_get('leaf:hits') == 0"},
            {"id":"flag","contexts":["game"],"when":"silver == 0 and has_var('flag') and story_bool('flag')"}
            """));
        var missing = session.Conditions.Capture(ReadingContext.Game);
        Assert.True(missing.Evaluate("leaf:safe"));
        Assert.False(missing.TryEvaluate("leaf:strict", out _, out var reason));
        Assert.Contains("leaf:hits", reason);
        session.State.Story.SetVariable("flag", ExpressionValue.FromBoolean(true));
        var battle = session.ModState.Enter("battle")!;
        var open = session.Conditions.Capture(ReadingContext.Game);
        Assert.True(open.Evaluate("leaf:strict"));
        Assert.False(open.Evaluate("leaf:safe"));
        Assert.True(open.Evaluate("leaf:flag"));
        battle.Dispose();
        using var second = session.ModState.Enter("battle");
        Assert.False(open.IsCurrent);
        var title = session.Conditions.Capture(ReadingContext.Title);
        Assert.False(title.TryEvaluate("leaf:flag", out _, out _));
        session.ReplaceState(new GameState());
        Assert.False(title.IsCurrent);
    }

    [Fact]
    public void Reading62_HistoryUsesOnlyCapturedInputsAndReportsMissingOrWrongType()
    {
        var session = ReadSession(ReadPack("""
            {"id":"past","contexts":["history"],"when":"is_history and has_input('value') and input_number('value') == 0"},
            {"id":"read","contexts":["history"],"when":"input_number('value') >= 0"}
            """));
        var absent = session.Conditions.Capture(ReadingContext.History);
        Assert.False(absent.Evaluate("leaf:past"));
        Assert.False(absent.TryEvaluate("leaf:read", out _, out var message));
        Assert.Contains("value", message);
        var values = new Dictionary<string, ExpressionValue> { ["value"] = ExpressionValue.FromNumber(0) };
        var history = session.Conditions.Capture(ReadingContext.History, values);
        values["value"] = ExpressionValue.FromString("0");
        Assert.True(history.Evaluate("leaf:past"));
        Assert.False(session.Conditions.Capture(ReadingContext.History, values)
            .TryEvaluate("leaf:past", out _, out var diagnostic));
        Assert.Contains("Number", diagnostic);
    }

    [Theory]
    [InlineData("false and chance(0.5)")]
    [InlineData("true or state_number('leaf:n', 1)")]
    [InlineData("state_get('leaf:slot') == 0")]
    [InlineData("state_get('leaf:missing') == 0")]
    [InlineData("state_get('leaf:n') == false")]
    [InlineData("condition('leaf:missing')")]
    [InlineData("condition('leaf:bad')")]
    [InlineData("silver > 1")]
    [InlineData("not bad")]
    [InlineData("input_text('x') == 'a' or input_bool('x')")]
    public void Reading62_RejectsInvalidReadsEvenInSkippedBranches(string expression)
    {
        var pack = ReadPack($$$"""
            {"id":"bad","contexts":["title"],"when":{"if":"true","then":true,"else":"{{{expression}}}"}}
            """);
        var ex = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("leaf:bad", ex.Message);
    }

    [Fact]
    public void Reading62_ConstantsDistinguishNullAndZeroAndDoNotReplaceLivePackageOnFailure()
    {
        var pack = ReadPack("""
            {"id":"ok","contexts":["title"],"when":"has_constant('memo') and constant_is_null('memo') and constant('cost') == 0"},
            {"id":"value","contexts":["title"],"when":"constant('memo') == ''"}
            """) with { EnableConstants = true };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "constants.json"), """
            [{"id":"memo","type":"text","nullable":true,"value":null},{"id":"cost","type":"integer","value":0}]
            """);
        var session = ReadSession(pack);
        var active = session.Conditions.Capture(ReadingContext.Title);
        Assert.True(active.Evaluate("leaf:ok"));
        Assert.False(active.TryEvaluate("leaf:value", out _, out var error));
        Assert.Contains("memo", error);
        Assert.Throws<ContentLoadException>(() => MediaContent(pack with { EnableConstants = false }));
        Assert.True(active.Evaluate("leaf:ok"));
        Assert.True(session.Conditions.Capture(ReadingContext.Title).Evaluate("leaf:ok"));
    }

    [Fact]
    public void Reading62_RejectsCyclesMissingElseAndIncompatibleContexts()
    {
        Assert.Contains("循环", Assert.Throws<ContentLoadException>(() => MediaContent(ReadPack("""
            {"id":"a","contexts":["game"],"when":"condition('leaf:b')"},
            {"id":"b","contexts":["game"],"when":"condition('leaf:a')"}
            """))).Message);
        Assert.Throws<ContentLoadException>(() => MediaContent(ReadPack("""
            {"id":"a","contexts":["game"],"when":{"if":"true","then":true}}
            """)));
        Assert.Throws<ContentLoadException>(() => MediaContent(ReadPack("""
            {"id":"a","contexts":["title"],"when":"condition('leaf:b')"},
            {"id":"b","contexts":["game"],"when":true}
            """)));
        Assert.Throws<ContentLoadException>(() => MediaContent(ReadPack("""
            {"id":"a","contexts":["history"],"when":"state_get('leaf:n') == 0"}
            """)));
    }

    [Fact]
    public void Reading62_RequiresCallerCapabilityDependencyAndValidStoryReference()
    {
        var own = ReadPack("""{"id":"a","contexts":["game"],"when":true}""");
        var remote = ReadingManifest() with { Id = "reader" };
        var other = ReadPack("""{"id":"b","contexts":["game"],"when":"condition('leaf:a')"}""", remote);
        Assert.Throws<ContentLoadException>(() => MediaContent(own, other));
        var valid = other with { ConditionSource = ModStateDeclaration.ReadingSource(remote with { Dependencies = ["leaf"] }) };
        Assert.Equal(2, MediaContent(own, valid).Repository.ReadingConditions.Entries.Count);
        var optional = ReadingManifest() with { Capabilities = [new("ui.conditions", "1.0", true)] };
        Assert.Throws<ContentLoadException>(() => MediaContent(own with { ConditionSource = ModStateDeclaration.ReadingSource(optional) }));
        WriteStory(own.ModDirectoryPath, "bad.story", "# bad_call\nif condition('leaf:unknown')\n  change_silver(1)");
        Assert.Throws<ContentLoadException>(() => MediaContent(own));
    }
}
