using Game.Application;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Fact]
    public async Task History71_OptInOnly()
    {
        var host = new TeaHost();
        var session = TeaSession(host);
        session.History.RecordDialogue(session.Generation, "旧客", "早");
        var run = session.StoryService.ExecuteAsync("tea_visit");
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.False(session.History.Enabled);
        Assert.Empty(session.History.Snapshot());
        Assert.Equal(7, session.State.Currency.Silver);
    }

    [Fact]
    public void History71_CapRenameAndZero()
    {
        var hero = TestContentFactory.CreateCharacterDefinition("hero", new Dictionary<StatType, int>
        {
            [StatType.MaxHp] = 98, [StatType.MaxMp] = 10
        });
        var state = new GameState();
        var actor = TestContentFactory.CreateCharacterInstance("hero", hero, state.EquipmentInstanceFactory);
        state.Party.AddMember(actor);
        var s = new GameSession(state, TestContentFactory.CreateRepository(characters: [hero]),
            config: new GameConfig { MaxHpMp = 100 }, capabilities: TeaSession(new(), history: true).Capabilities);
        s.CharacterService.RenameCharacter("hero", "旧名");
        s.History.RecordDialogue(s.Generation, actor.Name, "旧日");
        s.CharacterService.AddBaseStat("hero", "maxhp", 5);
        s.CharacterService.AddBaseStat("hero", "maxhp", 5);
        s.CharacterService.RenameCharacter("hero", "新名");
        s.CharacterService.AddBaseStat("hero", "maxhp", -3);
        var rows = s.History.Snapshot();
        Assert.Equal(4, rows.Count);
        Assert.Equal("旧名", rows[0].Heading);
        Assert.Contains("旧名", rows[1].Text);
        Assert.Contains("98 → 100（预计 +5，实际 +2）", rows[1].Text);
        Assert.Contains("100 → 100（预计 +5，实际 0）", rows[2].Text);
        Assert.Contains("100 → 97（实际 -3）", rows[3].Text);
        Assert.Contains("新名", rows[3].Text);
    }

    [Fact]
    public void History71_SnapshotCapacityAndStaleGenerations()
    {
        var s = TeaSession(new(), history:true);
        var old = s.Generation;
        s.History.RecordDialogue(old, "甲", "前文");
        var copy = s.History.Snapshot();
        for (int i = 0; i <= ReadingHistory.Capacity; i++)
            s.History.RecordDialogue(old, "甲", i.ToString());
        var rows = s.History.Snapshot();
        Assert.Equal(ReadingHistory.Capacity, rows.Count);
        Assert.Equal("1", rows[0].Text);
        Assert.Equal("前文", Assert.Single(copy).Text);
        s.History.RecordDialogue(old, "甲", new string('雨', 4094) + "😃尾");
        Assert.Equal(new string('雨', 4094) + "…", s.History.Snapshot()[^1].Text);
        s.ReplaceState(new GameState());
        s.History.RecordDialogue(old, "甲", "迟到");
        Assert.Empty(s.History.Snapshot());
        s.History.RecordDialogue(s.Generation, "乙", "新周目");
        Assert.Single(s.History.Snapshot());
        s.Retire();
        s.History.RecordDialogue(s.Generation, "乙", "旧包");
        Assert.Empty(s.History.Snapshot());
    }

    [Fact]
    public void History71_UnicodeAndImageCoordinates()
    {
        var line = new ReadingLine(ReadingLayout.Body, [new("“渡😃”"), new("灯", Icon:"art/lamp"), new("未读")], "");
        var pos = new ReadingPositions(line);
        Assert.Equal("“渡😃”", ReadingPositions.ReadPrefix(line, pos.Boundary(6)));
        Assert.Equal("“渡😃”灯", ReadingPositions.ReadPrefix(line, pos.Boundary(7)));
    }

    [Theory]
    [InlineData("band", CheckDisclosure.Exact, "辨药 · 把握一般")]
    [InlineData("exact", CheckDisclosure.Name, "辨药")]
    [InlineData("exact", CheckDisclosure.Hidden, null)]
    [InlineData("hidden", CheckDisclosure.Exact, null)]
    [InlineData("exact", CheckDisclosure.Exact, "辨药 · 成功率 65%")]
    public async Task History71_QuoteAtSelectionOnly(string cap, CheckDisclosure detail, string? expected)
    {
        var host = new TeaHost();
        var random = new TeaDraw(30);
        var s = TeaSession(host, TeaCheck, $$"""{"check":"{{cap}}"}""", draws:random, history:true);
        s.Settings.CheckDetail = detail;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Empty(s.History.Snapshot());
        host.Menu.Choice.SetResult(0);
        await run;
        s.Settings.CheckDetail = CheckDisclosure.Exact;
        for (int i = 0; i < 3; i++)
        {
            var row = Assert.Single(s.History.Snapshot());
            Assert.Equal(expected, row.Quote);
            Assert.Null(row.Receipt);
            Assert.DoesNotContain("离开", row.Text);
        }
        Assert.Equal(1, random.Count);
        Assert.Equal(16, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData(64, 8)]
    [InlineData(65, 1)]
    public async Task History71_ActualOutcomeNotBoth(int draw, int gain)
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaCheck, story:TeaDynamic, draws:new TeaDraw(draw), history:true);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        host.Menu.Choice.SetResult(0);
        await run;
        var row = Assert.Single(s.History.Snapshot());
        Assert.Contains("若成功：获得 8 两", row.Quote);
        Assert.Contains("若失败：获得 1 两", row.Quote);
        Assert.Equal($"付银 2 两，获得 {gain} 两，耗时 1 时辰", row.Receipt);
        Assert.Equal(8 + gain, s.State.Currency.Silver);
    }

    [Fact]
    public async Task History71_StalePriceNotRecorded()
    {
        var host = new TeaHost();
        var s = TeaSession(host, history:true);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var first = host.Menu.Choice;
        host.Menu.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        first.SetResult(0);
        await host.Menu.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Empty(s.History.Snapshot());
        host.Menu.Choice.SetResult(0);
        await run;
        var row = Assert.Single(s.History.Snapshot());
        Assert.Contains("5 两", row.Quote);
        Assert.Contains("5 两", row.Receipt);
        Assert.Contains("获得", row.Receipt);
        Assert.Equal(5, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task History71_OnlyNoteOrHidden(bool show)
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaOrder, show ? """{"note":"仅此一句"}""" : null, history:true);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        host.Menu.Choice.SetResult(0);
        await run;
        var row = Assert.Single(s.History.Snapshot());
        Assert.Equal(show ? "仅此一句" : null, row.Quote);
        Assert.Null(row.Receipt);
        Assert.Equal(7, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("cancel")]
    [InlineData("timeout")]
    [InlineData("load")]
    public async Task History71_NoLateSelection(string mode)
    {
        var host = new TeaHost();
        bool timed = mode == "timeout";
        var s = TeaSession(host, story:timed ? TeaDynamic.Replace("['茶'])", "['茶'],160)") : TeaDynamic, history:true);
        s.History.RecordDialogue(s.Generation, "甲", "不可跨档");
        var before = RoundTripTask(s);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal(timed, s.Execution.Pending!.IsTimedChoice);
        if (mode == "load") s.SaveGameService.LoadSave(before);
        if (mode == "cancel") host.Menu.Choice.SetResult(1);
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        host.Menu.Choice.TrySetResult(0);
        if (mode == "load") Assert.Empty(s.History.Snapshot());
        else Assert.Equal("不可跨档", Assert.Single(s.History.Snapshot()).Text);
        Assert.Equal(10, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("shown")]
    [InlineData("hidden")]
    [InlineData("rollback")]
    public async Task History71_ChallengeVisibilityAndPairedWrite(string mode)
    {
        var policy = mode == "hidden" ? PrizeList.Replace("\"limit\":2", "\"show\":false") : PrizeList;
        var s = PrizeSession(new(), policy, history:true);
        ReadingEntry[] Receipts() => s.History.Snapshot().Where(r => r.Heading == "挑战结算").ToArray();
        s.Payments.BindPersistence((_, _) =>
        {
            Assert.Empty(Receipts());
            if (mode == "rollback") throw new IOException("disk");
        });
        if (mode == "rollback") await Assert.ThrowsAsync<IOException>(() => FinishLadder(s));
        else await FinishLadder(s);
        if (mode != "shown") Assert.Empty(Receipts());
        else
        {
            var balance = s.State.Currency.Silver;
            Assert.Contains("实得 7", Assert.Single(Receipts()).Text);
            Assert.Contains("实得 7", Assert.Single(Receipts()).Text);
            Assert.Equal(balance, s.State.Currency.Silver);
        }
    }

    [Fact]
    public async Task History71_CappedRewardIsStillOneReceipt()
    {
        var s = PrizeSession(new(), PrizeCap, history:true);
        s.Profile.AddSkillMaxLevelBonus("fireball", 10);
        await FinishLadder(s);
        Assert.Contains("预计 2，实得 0（封顶）", Assert.Single(s.History.Snapshot(), r => r.Heading == "挑战结算").Text);
    }
}
