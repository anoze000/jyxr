using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Story;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string DisplayRoute = """
        {"count":2,"carry":{"pauseAfter":[1]},"stages":[{"entries":["five"]}]}
        """;

    [Fact]
    public async Task Display59_PreviewAndReviewCannotDrawOrPay()
    {
        var host = new TrekHost();
        var random = new LadderRandom();
        var session = PrizeSession(host, rng:random, stats:true);
        var display = new ChallengeFormatter(session);
        int writes = 0;
        session.Payments.BindPersistence((_,_) => writes++);
        BattleState? prior = null;
        host.OnBoard = board =>
        {
            if (prior != null) Assert.Empty(display.Settlement(prior, true));
            prior = board;
            var rows = display.Settlement(board, true);
            Assert.Equal(rows, display.Settlement(board,true));
            Assert.Contains("原选项：sixth", rows[0].Detail);
            Assert.Contains("实际入口：five", rows[0].Detail);
            Assert.Contains("随机掉落", rows[0].Detail);
            Assert.Contains("空奖", rows[0].Detail);
            Assert.DoesNotContain("实得", rows[0].Detail);
            Assert.Contains("我方最佳", rows[1].Detail);
            Assert.Equal((0,0), (writes,random.Draws));
            Assert.Null(session.State.Rewards.Keys());
        };
        var result = await FinishLadder(session);
        Assert.Empty(display.Settlement(prior!,true));
        var rows = display.Journal();
        Assert.Equal(2,rows.Count(r => r.Identity.Line == "stage"));
        var receipt = rows.Single(r => r.Identity.Line == "receipt");
        Assert.Equal(result.Settlement!.Key, receipt.Identity.Id);
        Assert.Contains("银两：预计 7，实得 7",receipt.Detail);
        Assert.DoesNotContain("空奖",receipt.Detail);
        for (int i = 0; i < 3; i++) Assert.Equal(rows,display.Journal());
        var save = session.SaveGameService.CreateSave();
        for (int i = 0; i < 2; i++)
        {
            session.SaveGameService.LoadSave(save);
            var restored = Assert.Single(display.Journal());
            Assert.Equal(receipt.Detail,restored.Detail);
            Assert.Equal(receipt.Identity,restored.Identity);
            Assert.Contains("历史收据",restored.Text);
        }
        Assert.Equal((1,1,108),(writes,random.Draws,session.State.Currency.Silver));
    }

    [Theory]
    [InlineData(BattleOutcome.Lose,"战败")]
    [InlineData(BattleOutcome.Timeout,"超时")]
    [InlineData(BattleOutcome.Draw,"平局")]
    [InlineData(BattleOutcome.Surrender,"认输")]
    public async Task Display59_FailureNeverBorrowsEarlierVictory(BattleOutcome stop,string title)
    {
        var host = new TrekHost();
        var random = new LadderRandom();
        var session = PrizeSession(host,rng:random,stats:true);
        var display = new ChallengeFormatter(session);
        await FinishLadder(session);
        host.Answers.Enqueue(BattleOutcome.Win);
        host.Answers.Enqueue(stop);
        await FinishLadder(session);
        var rows = display.Journal();
        Assert.Contains(title, rows[0].Text);
        Assert.Contains("本次未发挑战奖励",rows[0].Detail);
        Assert.Contains("历史收据", rows.Single(r => r.Identity.Line == "receipt").Text);
        Assert.Contains(title,rows.Last(r => r.Identity.Line == "stage").Text);
        Assert.Equal(1, random.Draws);
        Assert.Equal(1, session.BattleRewards.Preview("six").Wins);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task Display59_PauseAndRestorePreserveTheOriginalOption(int choice)
    {
        var host = new TrekHost(2,choice);
        var random = new LadderRandom();
        var session = PrizeSession(host,route:DisplayRoute,stats:true,rng:random);
        var display = new ChallengeFormatter(session);
        var save = await PauseTrek(session);
        var rows = display.Journal();
        Assert.Contains("已暂停", rows[0].Text);
        Assert.Contains("第 2/2 关",rows[0].Detail);
        Assert.Contains("尚未发放",rows[0].Detail);
        Assert.DoesNotContain(rows,r => r.Identity.Line == "receipt");
        session.SaveGameService.LoadSave(save);
        Assert.Equal(rows, display.Journal());
        Assert.Equal(0, random.Draws);
        if (choice == 2)
        {
            await PauseTrek(session);
            Assert.Equal(rows,display.Journal());
        }
        else
        {
            await FinishLadder(session);
            rows = display.Journal();
            Assert.DoesNotContain(rows,r => r.Identity.Line == "paused");
            Assert.Contains(choice == 0 ? "胜利" : "退出",rows[0].Text);
            Assert.Contains("sixth",rows[0].Detail);
            Assert.Equal(choice == 0 ? 2 : 1,rows.Count(r => r.Identity.Line == "stage"));
            Assert.Equal(choice == 0 ? 1 : 0,rows.Count(r => r.Identity.Line == "receipt"));
        }
        Assert.Equal(choice == 0 ? 1 : 0,random.Draws);
    }

    [Fact]
    public async Task Display59_SlotAndAttemptAreNotOpeningNumbers()
    {
        var host = new TrekHost(2,0,0);
        host.Answers.Enqueue(BattleOutcome.Lose);
        var session = TrekSession(host,statistics:true);
        var display = new ChallengeFormatter(session);
        var save = await PauseTrek(session);
        session.SaveGameService.LoadSave(save);
        Assert.Contains("第 1/3 关 · 第 2 次",display.Journal()[0].Detail);
        await FinishLadder(session);
        var stages = display.Journal().Where(x=>x.Identity.Line == "stage").ToArray();
        Assert.Equal(4,stages.Length);
        Assert.Contains("第 1 关 · 第 2 次",stages[1].Text);
        Assert.Contains("第 2 场",stages[1].Detail);
        Assert.Contains("第 3 关", stages[3].Text);
        Assert.Equal(4,stages.Select(r=>r.Identity).Distinct().Count());
    }

    [Fact]
    public async Task Display59_LeavingAfterAWinIsNotAClear()
    {
        var host = new TrekHost(1);
        var session = PrizeSession(host,route:DisplayRoute,stats:true);
        await FinishLadder(session);
        var rows = new ChallengeFormatter(session).Journal();
        Assert.Contains("退出",rows[0].Text);
        Assert.Contains("胜利",rows.Single(r=>r.Identity.Line=="stage").Text);
        Assert.DoesNotContain(rows,r=>r.Identity.Line=="receipt");
    }

    [Theory]
    [InlineData("win",2)]
    [InlineData("gain",1)]
    public async Task Display59_T3694CapIsNotASkillLevel(string count,int claims)
    {
        var host = new TrekHost();
        var session = PrizeSession(host,PrizeCap.Replace("\"grants\"", "\"count\":\""+count+"\",\"grants\""));
        await FinishLadder(session);
        host.OnBoard = board =>
        {
            if (board.RuleSettings.Instance!.Stage == 2) session.Profile.AddSkillMaxLevelBonus("fireball",8);
        };
        await FinishLadder(session);
        var line = host.Notices.Last();
        Assert.Contains($"原选项：sixth，累计胜利 2 次，已计领奖 {claims} 次",line);
        var rows = new ChallengeFormatter(session).Journal();
        var current = rows.Single(r => r.Text.StartsWith("本次收据"));
        Assert.Contains("修炼上限：预计 2，实得 0（封顶）",current.Detail);
        Assert.DoesNotContain("等级提升",current.Detail);
        Assert.Equal(0,session.BattleRewards.Preview("five").Wins);
        Assert.Contains("实得 2", rows.Single(r=>r.Text.StartsWith("历史收据")).Detail);
    }

    [Fact]
    public async Task Display59_SlotDoesNotListOtherProfileReceipts()
    {
        var session = PrizeSession(new());
        var blank = session.SaveGameService.CreateSave();
        var display = new ChallengeFormatter(session);
        await FinishLadder(session);
        var first = session.SaveGameService.CreateSave();
        await FinishLadder(session);
        await FinishLadder(session);
        Assert.Contains("已达领奖上限",display.Journal().Single(x=>x.Text.StartsWith("本次收据")).Detail);
        session.SaveGameService.LoadSave(first);
        Assert.Contains("首胜",Assert.Single(display.Journal()).Detail);
        session.SaveGameService.LoadSave(blank);
        Assert.Empty(display.Journal());
        Assert.Equal(3,session.BattleRewards.Preview("six").Wins);
    }

    [Fact]
    public async Task Display59_HiddenRewardsStillSettle()
    {
        var host = new TrekHost();
        var session = PrizeSession(host,PrizeList.Replace("\"limit\":2","\"show\":false"));
        var display = new ChallengeFormatter(session);
        host.OnBoard = state => Assert.DoesNotContain("奖励",Assert.Single(display.Settlement(state,true)).Detail);
        await FinishLadder(session);
        Assert.Empty(host.Notices);
        Assert.Single(session.State.Rewards.Keys()!);
        Assert.DoesNotContain(display.Journal(),r=>r.Identity.Line is "overall" or "receipt");
    }

    [Fact]
    public async Task Display59_FailedWriteIsNotAReceipt()
    {
        var session = PrizeSession(new(),stats:true);
        var display = new ChallengeFormatter(session);
        session.Payments.BindPersistence((_,_) =>
        {
            Assert.Empty(display.Journal());
            throw new IOException("disk");
        });
        await Assert.ThrowsAsync<IOException>(()=>session.StoryService.ExecuteAsync("climb"));
        Assert.Empty(display.Journal());
        Assert.Equal(0,session.State.Currency.Silver);
    }

    [Fact]
    public async Task Display59_EmptyAndDuplicateGrantsAreExplained()
    {
        var session = PrizeSession(new(),"""
            {"count":"gain","grants":[{"kind":"drop","pool":[{"weight":3}]},{"kind":"unlock","id":"yard.star"}]}
            """);
        session.Profile.UnlockAchievement("yard.star");
        await FinishLadder(session);
        var receipt = new ChallengeFormatter(session).Journal().Single(r => r.Identity.Line == "receipt");
        Assert.Contains("本次未掉落物品", receipt.Detail);
        Assert.Contains("已解锁",receipt.Detail);
        Assert.Contains("未计领奖次数",receipt.Detail);
    }

    [Fact]
    public async Task Display59_RefusesDuplicateOrUnrelatedStages()
    {
        var session = PrizeSession(new(),stats:true);
        await FinishLadder(session);
        var series = session.State.LastBattleReport!;
        var last = series.Stages[^1].Statistics;
        var partial = new BattleReport([series.Stages[0]]);
        Assert.Equal(series.Rank().Rows.ToArray(),partial.RankIncluding(last).Rows.ToArray());
        Assert.Throws<InvalidOperationException>(()=>series.RankIncluding(last));
        Assert.Throws<InvalidOperationException>(()=>partial.RankIncluding(last with
            { Reference=last.Reference with { ChallengeId=Guid.NewGuid() } }));
        session.Retire();
        Assert.Empty(new ChallengeFormatter(session).Journal());
    }
}
