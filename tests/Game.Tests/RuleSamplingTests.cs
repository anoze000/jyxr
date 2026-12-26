using Game.Application;
using Game.Application.Mods;
using Game.Core;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.StoryDsl;

namespace Game.Tests;

public sealed class RuleSamplingTests
{
    private sealed class Sequence(params double[] values) : IRandomService
    {
        private int _index;
        public double NextDouble() => values[_index++];
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive + (int)(NextDouble() * (maxExclusive - minInclusive));
    }

    [Theory]
    [InlineData(1, true, 2, false)]
    [InlineData(2, true, 1, true)]
    [InlineData(1, false, 1, true)]
    public void PreviewAndCastRespectLevelBeforeRollAndAuthoredConditionOrder(
        int required, bool after, int draws, bool secondWins)
    {
        var actor = TestContentFactory.CreateCharacterInstance("a", TestContentFactory.CreateCharacterDefinition("actor"));
        var start = new ExternalSkillInstance(TestContentFactory.CreateExternalSkill("start"), actor, true);
        LegendSkillDefinition[] legends =
        [
            new("first", "first", "start", 0.5, [new RequiredSpecialSkillLegendConditionDefinition("missing")], [], RequiredLevel: required),
            new("second", "second", "start", 0.5, [], []),
        ];
        var ledger = new RuleSampling();
        var resolver = new LegendSkillResolver(new Dictionary<string, RollPolicy>
        {
            ["first"] = new(AfterRoll: after), ["second"] = new(AfterRoll: after),
        }, ledger);
        Assert.Equal(draws, resolver.Preview(legends, start).Count);
        Assert.Empty(ledger.Trace);
        var result = resolver.Resolve(legends, start, new Sequence(0.1, 0.7));
        if (secondWins) Assert.Equal("second", Assert.IsType<LegendSkillInstance>(result).Definition.Id);
        else Assert.Same(start, result);
        Assert.Equal(draws, ledger.Consumed);
        Assert.Equal(0.1, ledger.Trace[0].Draw);
        Assert.Equal("second", ledger.Trace[^1].Candidate);
        Assert.Equal(draws, ledger.Trace[^1].Number);
    }

    [Fact]
    public void EqualityAndFixedRollsAreExplicitAndEmptyPoolConsumesNothing()
    {
        var ledger = new RuleSampling();
        var random = new Sequence(0.5, 0.5, 0.25);
        Assert.False(ledger.Roll(random, "low", 0.5, new()));
        Assert.True(ledger.Roll(random, "high", 0.5, new(Inclusive: true, Steps: 10)));
        Assert.True(ledger.Roll(random, "sure", 1, new()));
        Assert.False(ledger.Roll(random, "never", 0, new(DrawFixed: true)));
        Assert.Equal("none", ledger.Pick(random, [], "none"));
        Assert.Equal(3, ledger.Consumed);
        Assert.Throws<ArgumentOutOfRangeException>(() => ledger.Pick(random, [new("invalid", -1)]));
        Assert.Throws<OverflowException>(() => ledger.Pick(random, [new("x", int.MaxValue), new("y", 1)]));
    }

    [Fact]
    public async Task StoryPoolRejectsFirstKeyThenUsesOnlyRemainingDistinctCandidate()
    {
        var manifest = new ModManifest("river", "River", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = [new("rules.sampling", "1.0")],
        };
        var mod = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), "river", manifest);
        var repository = TestContentFactory.CreateRepository(storyScripts: [StoryCompiler.Compile("""
            # draw
            sample_pool('winner', ['a', 'a', 'b'], [2, 1, 1], [false, true, true], 'none', true, 1)
            sample_pool('empty', [], [], [], 'none')
            """)]);
        var session = new GameSession(new GameState(), repository, randomService: new Sequence(0.4),
            capabilities: new ModLoadout(mod, []).Capabilities);
        await session.StoryService.ExecuteAsync("draw");
        Assert.Equal("b", session.State.Story.Variables["winner"].Text);
        Assert.Equal("none", session.State.Story.Variables["empty"].Text);
        Assert.False(Assert.Single(session.Sampling.Trace).Accepted);
    }
}
