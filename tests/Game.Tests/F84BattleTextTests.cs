using Game.Application;
using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Fact]
    public void Battle84_RangeDamageAndInspectionUseOnlyDisclosedValues()
    {
        const string rows = """
            {"slot":"range","text":"{cells}格","locales":{"zh-Hant":"共{cells}格"}},
            {"slot":"log","event":"damaged","text":"{name}受伤{amount}，请求{requested}",
             "locales":{"zh-Hant":"請求{requested}，{name}受傷{amount}"}}
            """;
        var a = Fighter55("a", 1, 0);
        var b = Fighter55("b", 2, 2);
        var board = new BattleState(new BattleGrid(5, 3), [a, b]);
        var center = new GridPosition(1, 0);
        HashSet<GridPosition> centers = [center, b.Position];
        HashSet<GridPosition> area = [a.Position, b.Position, center];
        a.ActionGauge = 100;
        Assert.True(new BattleEngine().BeginAction(board, a.Id).Success);
        var fact = new BattleFact(BattleFactKind.Damaged, "b", damage: new(8, true) { Receipt = new(50, 20, 8, 13) });
        var buff = new BattleBuffInstance(new() { Id = "guard", Name = "护体", IsDebuff = false }, 2, 5, "a", 0);
        a.TryApplyBuff(buff);
        var meter = new FeedbackBinding(FeedbackSlot.Meter,
            new(TextSlot.Feedback, "meter", "护体{value}层", new Dictionary<string, string> { ["zh-Hant"] = "護體{value}層" },
                feedback: new(FeedbackSlot.Meter, null)), "leaf", Source: MeterSource.BuffLevel, Key: "guard");
        var repo = MediaContent(FeedbackData("dual", rows)).Repository;
        var frame = new GameSession(new GameState(), repo).Conditions.Capture(ReadingContext.Game);
        foreach (var language in new[] { "zh-Hans", "zh-Hant", "zh-Hans" })
        {
            bool traditional = language == "zh-Hant";
            var text = new RuleTextFormatter(RuleTextCatalog.Empty, language);
            var read = new BattleFeedbackFormatter(repo, text);
            Assert.Equal(traditional ? "範圍預覽：共3格" : "范围预览：3格", read.Range(board, a, center, centers, area));
            Assert.Null(read.Range(board, a, a.Position, centers, area));
            Assert.Equal(traditional ? "請求50，{@1}受傷8" : "{@1}受伤8，请求50", read.Committed(fact, "{@1}")!.Log);
            var publicMeter = new BattleFeedbackFormatter(repo, text, new([meter]));
            var privateMeter = new BattleFeedbackFormatter(repo, text, new([meter with { Tooltip = false }]));
            Assert.Equal(traditional ? "護體2層" : "护体2层", frame.InspectMeter(publicMeter, board, a, buff)!.PlainText);
            Assert.Null(frame.InspectMeter(privateMeter, board, a, buff));
            Assert.Equal(traditional ? "內力不足。" : "内力不足。", BattleCommandFailurePresenter.Format(
                new(BattleCommandFailureReason.NotEnoughMp), repo.DataTexts.For(language)));
            Assert.Equal((100, 2, 5), (b.Hp, buff.Level, buff.RemainingTurns));
            Assert.Empty(a.AbilityUsageCounts);
        }
    }

    [Fact]
    public async Task Battle84_LiveOverallUsesCurrentMemberButJournalPreservesFirstAppearance()
    {
        var host = new TrekHost();
        var session = PrizeSession(host, stats: true);
        var display = new ChallengeFormatter(session);
        string first = session.State.Party.Members.Single(m => m.Id == "a").Name;
        host.OnBoard = state =>
        {
            if (host.Openings.Count != 2) return;
            var actor = state.Units.Single(u => u.Team == 1).Character;
            actor.Name = "改名{@1}";
            session.SetDisplayLanguage("zh-Hant");
            var live = display.Settlement(state, true).Single(r => r.Identity.Line == "overall");
            Assert.Contains("改名{@1}", live.Detail);
            Assert.DoesNotContain(first, live.Detail);
        };
        await FinishLadder(session);
        Assert.Equal(2, host.Openings.Count);
        var history = display.Journal().Single(r => r.Identity.Line == "overall");
        Assert.Contains(first, history.Detail);
        Assert.DoesNotContain("改名{@1}", history.Detail);
    }

    [Fact]
    public async Task Battle84_ChangingLanguageCannotRedrawOrClaimTwice()
    {
        var host = new TrekHost();
        var random = new LadderRandom();
        var session = PrizeSession(host, rng: random, stats: true);
        var display = new ChallengeFormatter(session);
        int commits = 0;
        session.Payments.BindPersistence((_, _) => commits++);
        host.OnBoard = board =>
        {
            session.SetDisplayLanguage("zh-Hans");
            var cn = display.Settlement(board, true);
            session.SetDisplayLanguage("zh-Hant");
            var tw = display.Settlement(board, true);
            Assert.Equal(cn.Select(r => r.Identity), tw.Select(r => r.Identity));
            Assert.Contains("随机掉落", cn[0].Detail);
            Assert.Contains("隨機掉落", tw[0].Detail);
            Assert.DoesNotContain("實得", tw[0].Detail);
            Assert.Equal((0, 0), (commits, random.Draws));
        };
        var key = (await FinishLadder(session)).Settlement!;
        host.OnBoard = null;
        var receipt = session.BattleRewards.Find(key)!;
        Assert.Contains("銀兩：預計 7，實得 7", Assert.Single(host.Notices));
        Assert.Equal("a", receipt.Lines.Single(r => r.Kind == "experience").Id);
        Assert.Equal(new RewardLine("drop", "healing_potion", 1, 1, "granted"),
            receipt.Lines.Single(r => r.Kind == "drop"));
        foreach (var language in new[] { "zh-Hans", "zh-Hant", "zh-Hans" })
        {
            session.SetDisplayLanguage(language);
            var row = display.Journal().Single(r => r.Identity.Line == "receipt");
            Assert.Equal(key.Key, row.Identity.Id);
            Assert.Contains(language == "zh-Hant" ? "銀兩：預計 7，實得 7" : "银两：预计 7，实得 7", row.Detail);
            Assert.Same(receipt, session.BattleRewards.Find(key));
            Assert.True(session.State.Inventory.ContainsStack(session.ContentRepository.GetItem("healing_potion"), 3));
            Assert.Equal((1, 1, 108), (commits, random.Draws, session.State.Currency.Silver));
        }
        session.SetDisplayLanguage("zh-Hant");
        await FinishLadder(session);
        await FinishLadder(session);
        Assert.True(session.State.CurrentReward!.Limited);
        Assert.Contains("已達領獎上限，本次實得 0", host.Notices.Last());
        foreach (var language in new[] { "zh-Hant", "zh-Hans" })
        {
            session.SetDisplayLanguage(language);
            var row = display.Journal().Single(r => r.Identity.Line == "receipt" &&
                r.Identity.Id == session.State.CurrentReward.Reference.Key);
            Assert.Contains(language == "zh-Hant" ? "已達領獎上限，本次實得 0" : "已达领奖上限，本次实得 0", row.Detail);
        }
        Assert.Equal((3, 2, 317), (commits, random.Draws, session.State.Currency.Silver));
    }

    [Theory]
    [InlineData("zh-Hans", "背包无法容纳挑战奖励")]
    [InlineData("zh-Hant", "背包無法容納挑戰獎勵")]
    public async Task Battle84_FullInventoryHasNoReceiptOrPartialGrant(string language, string reason)
    {
        var host = new TrekHost();
        var session = PrizeSession(host, """
            {"grants":[{"kind":"silver","amount":7},{"kind":"item","id":"healing_potion","amount":1}]}
            """);
        session.SetDisplayLanguage(language);
        var item = session.ContentRepository.GetItem("healing_potion");
        session.State.Inventory.AddItem(item, int.MaxValue);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => session.StoryService.ExecuteAsync("climb"));
        Assert.Equal(reason + "。", error.Message);
        Assert.True(session.State.Inventory.ContainsStack(item, int.MaxValue));
        Assert.Equal(0, session.State.Currency.Silver);
        Assert.Empty(host.Notices);
        Assert.False(session.Payments.Pending);
        Assert.Null(session.State.Rewards.Keys());
        Assert.Null(session.Profile.Rewards.Snapshot());
        Assert.DoesNotContain(new ChallengeFormatter(session).Journal(), r => r.Identity.Line == "receipt");
    }
}
