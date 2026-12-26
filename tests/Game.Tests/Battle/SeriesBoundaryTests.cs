using Game.Application;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string FirstWriteRoute = """
        {"count":2,"firstCountField":"yard:score","carry":{"roster":true,"pauseAfter":[1]},
         "stages":[{"entries":["six"]}]}
        """;

    private static void SeriesClosed(GameSession session)
    {
        Assert.True(session.Execution.CanSave);
        Assert.Null(session.Execution.Pending);
        Assert.False(session.BattleService.InChallenge);
        Assert.False(session.Payments.Pending);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("yard:score"));
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("yard:total"));
    }

    [Theory]
    [InlineData("read", 2)]
    [InlineData("rejected", 2)]
    [InlineData("forecast", 2)]
    [InlineData("equal", 5)]
    [InlineData("repeated", 5)]
    [InlineData("withdrawn", 2)]
    public async Task Boundary_T3682OnlyAnAppliedFirstWriteCanExtendAResumedRun(string operation, int total)
    {
        var host = new TrekHost(2, 0);
        var rng = new LadderRandom();
        var s = PrizeSession(host, route: FirstWriteRoute, stats: true, rng: rng, initialScore: 5);
        int commits = 0;
        s.Payments.BindPersistence((save, _) =>
        {
            Assert.Single(save.Rewards!);
            commits++;
        });
        IBattleEventWindows? first = null;
        host.OnBoard = board =>
        {
            var fields = Assert.IsAssignableFrom<IBattleEventWindows>(s.ModState.BattleWindows);
            Assert.True(fields.TryRead("yard:score", true, out var request));
            Assert.Equal(5, request.Number);
            Assert.True(fields.CanWrite("yard:score", request));
            Assert.Null(s.State.CurrentReward);
            Assert.Equal(0, commits);
            Assert.Equal(0, rng.Draws);
            if (host.Openings.Count == 1)
            {
                first = fields;
                if (operation == "forecast")
                {
                    var copy = Assert.IsAssignableFrom<IForecastWindows>(fields).ForkForForecast()!;
                    copy.Write("yard:score", ExpressionValue.FromNumber(7));
                    Assert.True(copy.TryRead("yard:score", true, out var preview));
                    Assert.Equal(7, preview.Number);
                }
                if (operation == "rejected")
                {
                    var invalid = ExpressionValue.FromNumber(5.5);
                    Assert.False(fields.CanWrite("yard:score", invalid));
                    Assert.Throws<ExpressionEvaluationException>(() => fields.Write("yard:score", invalid));
                }
                if (operation is "equal" or "repeated" or "withdrawn")
                    fields.Write("yard:score", request);
                if (operation == "repeated") fields.Write("yard:score", request);
                if (operation == "withdrawn") fields.Write("yard:score", ExpressionValue.FromNumber(0));
            }
            else
            {
                Assert.False(first!.IsCurrent);
                Assert.Throws<InvalidOperationException>(() => first.Write("yard:score", request));
                fields.Write("yard:score", ExpressionValue.FromNumber(9));
                Assert.Equal(total, board.RuleSettings.Instance!.SeriesPosition!.Count);
            }
        };
        var paused = await PauseTrek(s);
        Assert.Equal(total, paused.Challenge!.Total);
        Assert.Single(paused.Challenge.History);
        Assert.Equal("a", Assert.Single(paused.Challenge.LastRoster));
        Assert.Null(paused.Rewards);
        Assert.Equal(0, commits);
        Assert.Equal(0, rng.Draws);
        Assert.False(first!.IsCurrent);
        SeriesClosed(s);
        s.SaveGameService.LoadSave(paused);
        var result = await FinishLadder(s);
        Assert.Equal(paused.Challenge.ChallengeId, result.Settlement!.ChallengeId);
        Assert.Equal(total, result.Settlement.Stage);
        Assert.Equal(total, host.Openings.Count);
        Assert.Equal(total, s.State.LastBattleReport!.Stages.Length);
        Assert.Equal(1, commits);
        Assert.Equal(1, rng.Draws);
        Assert.Equal(108, s.State.Currency.Silver);
        Assert.Equal(1, s.BattleRewards.Preview("six").Wins);
        Assert.Throws<InvalidDataException>(() => s.SaveGameService.LoadSave(paused));
        Assert.Equal(1, commits);
        Assert.Equal(1, rng.Draws);
        SeriesClosed(s);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(129)]
    public async Task Boundary_T3682InvalidWriteCannotPublishOrLeakIntoNextChallenge(int bad)
    {
        var host = new TrekHost();
        var rng = new LadderRandom();
        var s = PrizeSession(host, route: Ladder, stats: true, rng: rng);
        s.State.Story.SetVariable("cleared", ExpressionValue.FromNumber(8));
        host.OnBoard = _ =>
        {
            s.ModState.SetRule("yard:total", ExpressionValue.FromNumber(77));
            s.ModState.SetRule("yard:score", ExpressionValue.FromNumber(bad));
        };
        var error = await Assert.ThrowsAsync<StoryRuntimeException>(() => s.StoryService.ExecuteAsync("climb"));
        Assert.Contains("覆盖", error.Message);
        Assert.Single(host.Openings);
        Assert.Equal(8, s.State.Story.Variables["cleared"].Number);
        Assert.False(s.State.Story.Variables.ContainsKey("verdict"));
        Assert.Null(s.State.PendingChallenge);
        Assert.Null(s.State.LastBattleReport);
        Assert.Null(s.State.CurrentReward);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(0, s.BattleRewards.Preview("six").Wins);
        SeriesClosed(s);
        host.OnBoard = _ =>
        {
            Assert.Equal(0, s.ModState.Read("yard:total").Number);
            Assert.Equal(0, s.ModState.Read("yard:score").Number);
        };
        var next = await FinishLadder(s);
        Assert.NotEqual(host.Openings[0].ChallengeId, next.Settlement!.ChallengeId);
        Assert.Equal(3, next.Settlement.Stage);
        Assert.Equal(1, rng.Draws);
    }

    [Fact]
    public async Task Boundary_T3682NoSuffixAndNoWriteKeepsOneStage()
    {
        var host = new TrekHost();
        var s = PrizeSession(host, route: FirstWriteRoute.Replace("\"count\":2,", ""), initialScore: 5); // One row, no explicit count.
        host.OnBoard = _ => Assert.Equal(5, s.ModState.Read("yard:score").Number);
        var end = await FinishLadder(s);
        Assert.Equal(1, end.Settlement!.Stage);
        Assert.Single(host.Openings);
        Assert.Empty(host.Menus);
        Assert.Null(s.State.PendingChallenge);
        Assert.Equal("a", s.State.Party.Members[0].Id);
        Assert.Equal("b", s.State.Party.Members[1].Id);
        SeriesClosed(s);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(129)]
    public async Task Boundary_T2375InvalidCountKeepsExistingProgressAndDoesNotDraw(int count)
    {
        var host = new TrekHost();
        var rng = new LadderRandom();
        var script = LadderStory.Replace("  result", "  count configured_count\n  result");
        var s = PrizeSession(host, route: Trek, script: script, rng: rng, stats: true);
        s.State.Story.SetVariable("configured_count", ExpressionValue.FromNumber(count));
        s.State.Story.SetVariable("cleared", ExpressionValue.FromNumber(8));
        s.State.Story.SetVariable("best", ExpressionValue.FromNumber(9));
        s.State.Story.SetVariable("used", ExpressionValue.FromString("a"));
        var error = await Assert.ThrowsAsync<StoryRuntimeException>(() => s.StoryService.ExecuteAsync("climb"));
        Assert.Contains("count", error.Message);
        Assert.Empty(host.Openings);
        Assert.Empty(host.Menus);
        Assert.Equal(0, rng.Draws);
        Assert.Equal(8, s.State.Story.Variables["cleared"].Number);
        Assert.Equal(9, s.State.Story.Variables["best"].Number);
        Assert.Equal("a", s.State.Story.Variables["used"].Text);
        Assert.Equal(2, s.State.Party.Members.Count);
        Assert.Null(s.State.PendingChallenge);
        Assert.Null(s.State.CurrentReward);
        Assert.Null(s.State.LastBattleReport);
        Assert.Equal(0, s.BattleRewards.Preview("six").Wins);
        SeriesClosed(s);
    }

    [Theory]
    [InlineData(0, "0.5", 8)]
    [InlineData(-1, "0.5", 8)]
    [InlineData(8, "missing", 0)]
    [InlineData(8, "missing", 8)]
    [InlineData(8, "null", 8)]
    [InlineData(8, "0", 8)]
    [InlineData(8, "0.5", 8)]
    public async Task Boundary_T2375RotationChecksRequiredInputsBeforeSelection(int size, string step, int cleared)
    {
        // Count per cycle and a per-cycle increment are content parameters, not the number of battles to play.
        var constants = $$"""
            [{"id":"cycle.size","type":"integer","value":{{size}}},
             {"id":"cycle.base","type":"number","value":1}
            """ + (step == "missing" ? "" :
                $$"""
                ,{"id":"cycle.step","type":"number","nullable":true,"value":{{step}}}
                """) + "]";
        const string script = """
            # climb
            if friend_count < 1
              return
            if not has_constant('cycle.size') or constant_is_null('cycle.size') or constant_int('cycle.size') <= 0
              守擂人：轮换场数无效。
              return
            if not has_constant('cycle.base') or constant_is_null('cycle.base') or not has_constant('cycle.step') or constant_is_null('cycle.step')
              守擂人：轮换倍率参数不完整。
              return
            battle_entry six
              select (cleared % constant_int('cycle.size') == 0) ? 'six' : 'five'
              result verdict
            - win
              cleared = cleared + 1
            - lose
              return
            - cancel
              return
            """;
        const string route = """{"stages":[{"entries":["six","five","five"]}]}""";
        var host = new TrekHost { Member = "b" };
        var rng = new LadderRandom();
        var s = PrizeSession(host, route: route, script: script, rng: rng, constants: constants);
        s.State.Story.SetVariable("used", ExpressionValue.FromString("a"));
        s.State.Story.SetVariable("cleared", ExpressionValue.FromNumber(cleared));
        s.State.Story.SetVariable("best", ExpressionValue.FromNumber(9));
        var events = new List<StoryEvent>();
        await foreach (var e in s.StoryService.RunAsync("climb")) events.Add(e);
        SeriesClosed(s);
        Assert.Equal(9, s.State.Story.Variables["best"].Number);
        Assert.Equal("a", s.State.Story.Variables["used"].Text);
        Assert.Equal(2, s.State.Party.Members.Count);
        Assert.Null(s.State.PendingChallenge);
        if (size <= 0 || step is "missing" or "null")
        {
            Assert.Contains(size <= 0 ? "场数无效" : "倍率参数不完整", Assert.Single(host.Notices));
            Assert.Empty(events.OfType<BattleStartedEvent>());
            Assert.Empty(events.OfType<BattleResolvedEvent>());
            Assert.Empty(host.Openings);
            Assert.Empty(host.Menus);
            Assert.False(s.State.Story.Variables.ContainsKey("verdict"));
            Assert.Equal(cleared, s.State.Story.Variables["cleared"].Number);
            Assert.Equal(0, rng.Draws);
            Assert.Equal(0, s.BattleRewards.Preview("six").Wins);
            Assert.Equal(0, s.State.Currency.Silver);
            Assert.Null(s.State.CurrentReward);
            return;
        }
        Assert.Equal("six", Assert.Single(host.Openings).SeriesPosition!.SourceEntryId);
        Assert.Equal(1, Assert.Single(events.OfType<BattleResolvedEvent>()).Settlement!.Stage);
        Assert.Equal(cleared + 1, s.State.Story.Variables["cleared"].Number);
        Assert.Equal(1, rng.Draws);
        Assert.Equal(1, s.BattleRewards.Preview("six").Wins);
        Assert.Equal(7, s.State.Currency.Silver);
    }
}
