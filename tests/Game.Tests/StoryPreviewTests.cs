using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string TeaOrder = """
        {"result":"order","exchange":{"table":"reedtea.cake","level":{"if":"leaf:open","then":1,"else":2},"once":"leaf.once"},"slots":2}
        """;
    private const string TeaCheck = """
        {"result":"answer","check":{"name":"辨药","chance":65},"fee":2,"slots":1,"successSilver":8,"failureSilver":1}
        """;
    private const string AllFacts = """
        {"cost":true,"requirement":true,"time":true,"check":"exact","risk":true,"outcome":true,"placement":"both"}
        """;
    private const string TeaChoice = """
        # tea_visit
        客：来一杯？
        - @option(leaf:east)
          branch = 'tea'
        - 离开
          branch = 'leave'
        """;
    private const string TeaDynamic = """
        # tea_visit
        flow_choose('menu','来一杯？',['cup'],['茶'])
        """;

    private sealed class TeaDraw(int value) : IRandomService
    {
        public int Count { get; private set; }
        public double NextDouble() => throw new InvalidOperationException("unexpected draw");
        public int NextInt(int minInclusive, int maxExclusive)
        {
            Assert.Equal((0, 100), (minInclusive, maxExclusive));
            Count++;
            return value;
        }
    }

    private sealed class TeaHost : IRuntimeHost, IStoryOptionFeedback
    {
        public FlowHost Menu { get; } = new();
        public List<string> Receipts { get; } = [];
        public void ShowReceipt(string message) => Receipts.Add(message);
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) =>
            Menu.ChooseOptionAsync(choice, token);
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext b, CancellationToken token) =>
            throw new NotSupportedException();
        public ValueTask DialogueAsync(DialogueContext d, CancellationToken token) => throw new NotSupportedException();
        public IStoryOptionPage Page => Menu.Current!.Page!;
        public StoryOptionRow Row => Page.Refresh()[0];
        public string Hint => Row.Help?.Render(ReadingLayout.Hint).PlainText ?? "";
    }

    private static ModManifest TeaManifest() => FerryManifest() with
    {
        Capabilities = [.. FerryManifest().Capabilities!, new("story.previews", "1.0"), new("data.tables", "1.0")]
    };

    private static ModContentInput TeaPack(string? action, string? show, string story)
    {
        var pack = FerryPack(story, """{"menu":{"cup":"leaf:east"}}""", manifest: TeaManifest()) with { EnableTables = true };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "rule-tables.json"), """
            [{"id":"reedtea.cake","columns":{"silver":{"type":"integer","default":3,"min":0},"yield":{"type":"integer","default":1,"min":1}},"recipe":{"mode":"batch","product":"healing_potion"},"rows":[{"id":"regular","from":2,"to":2,"values":{"silver":5}}]}]
            """);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-texts.json"), """
            [{"id":"cross","contexts":["game"],"fallback":"过河","parts":["过河"]},
             {"id":"why","contexts":["game"],"fallback":"夜航","parts":["夜航"]},
             {"id":"account","contexts":["game"],"fallback":"账簿","parts":["余银 ",{"value":"silver","style":"positive"}]}]
            """);
        var json = "[{\"button\":\"leaf:east\"" + (action == null ? "" : ",\"action\":" + action)
            + (show == null ? "" : ",\"show\":" + show) + "}]";
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "story-previews.json"), json);
        return pack;
    }

    private static GameSession TeaSession(TeaHost host, string? action = TeaOrder, string? show = AllFacts,
        string story = TeaChoice, int silver = 10, IRandomService? draws = null, bool history = false)
    {
        var pack = TeaPack(action, show, story);
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, "main", new ModManifest("main", "main", "1", ModType.Game,
            SaveImpact.Structural, Dependencies: []));
        var manifest = TeaManifest();
        if (history) manifest = manifest with { Capabilities = [.. manifest.Capabilities!, new("ui.reading-history", "1.0")] };
        var set = new ModLoadout(main, [new ModContext(root, pack.ModDirectoryPath, manifest)]);
        var session = new GameSession(new GameState(), MediaContent(pack).Repository, host,
            randomService: draws ?? new NoReadingDraw(), capabilities: set.Capabilities);
        session.State.Currency.AddSilver(silver);
        return session;
    }

    [Theory]
    [InlineData(TeaChoice, 0)]
    [InlineData(TeaDynamic, 0)]
    [InlineData(TeaDynamic, 1)]
    public async Task Preview68_RepriceRequiresSecondAnswerAndOnlyNewAmountCanCommit(string story, int pick)
    {
        var host = new TeaHost();
        var s = TeaSession(host, story: story);
        var start = s.State.Clock.TimeSlot;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var before = host.Page;
        Assert.Contains("3 两", host.Hint);
        Assert.Contains("预计", host.Hint);
        Assert.Contains("2 时辰", host.Hint);
        var first = host.Menu.Choice;
        host.Menu.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        first.SetResult(0);
        await host.Menu.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(before.IsCurrent);
        Assert.Contains("5 两", host.Hint);
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Equal(start, s.State.Clock.TimeSlot);
        Assert.Empty(host.Receipts);
        host.Menu.Choice.SetResult(pick);
        Assert.Equal(StoryOutcome.Completed, await run);
        if (pick == 1)
        {
            Assert.Equal(10, s.State.Currency.Silver);
            Assert.Empty(host.Receipts);
            Assert.Null(s.State.Story.Exchange("leaf.once"));
            Assert.False(s.State.Story.Variables.ContainsKey("order"));
            return;
        }
        Assert.Equal(5, s.State.Currency.Silver);
        Assert.Equal((int)start+2, (int)s.State.Clock.TimeSlot);
        Assert.Equal(5, s.State.Story.Variables["order_silver"].Number);
        Assert.Equal(1, s.State.Story.Exchange("leaf.once")!.Yield);
        Assert.Contains("实际：付银 5 两", Assert.Single(host.Receipts));
        if (story == TeaDynamic) Assert.Equal("cup", s.State.Story.Variables["menu_key"].Text);
        else Assert.Equal("tea", s.State.Story.Variables["branch"].Text);
    }

    [Fact]
    public async Task Preview68_FundsBlockHasNoDebitOrElapsedTime()
    {
        var host = new TeaHost();
        var s = TeaSession(host, silver: 2);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.False(host.Row.Enabled);
        Assert.Contains("银两不足", host.Hint);
        Assert.DoesNotContain("预计", host.Hint);
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Equal(2, s.State.Currency.Silver);
        Assert.Null(s.State.Story.Exchange("leaf.once"));
    }

    [Theory]
    [InlineData("hidden", CheckDisclosure.Exact, "")]
    [InlineData("name", CheckDisclosure.Exact, "辨药")]
    [InlineData("exact", CheckDisclosure.Hidden, "")]
    [InlineData("band", CheckDisclosure.Exact, "辨药 · 把握一般")]
    [InlineData("exact", CheckDisclosure.Name, "辨药")]
    [InlineData("exact", CheckDisclosure.Exact, "辨药 · 成功率 65%")]
    public async Task Preview68_PublicCeilingAlsoAppliesToInlineAndNeverDraws(string cap, CheckDisclosure pref, string expected)
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaCheck, $$"""{"check":"{{cap}}","placement":"both"}""");
        s.Settings.CheckDetail = pref;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal(expected, host.Hint);
        Assert.Equal(expected, host.Row.Summary?.Render(ReadingLayout.Hint).PlainText ?? "");
        Assert.Equal(expected, host.Hint);
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Empty(host.Receipts);
    }

    [Theory]
    [InlineData(0, 0, "failed", 0, 9)]
    [InlineData(65, 64, "applied", 1, 16)]
    [InlineData(65, 65, "failed", 1, 9)]
    [InlineData(100, 99, "applied", 0, 16)]
    public async Task Preview68_OneRealRollOnlyAfterConfirmation(int chance, int draw, string status, int count, int final)
    {
        var host = new TeaHost();
        var draws = new TeaDraw(draw);
        var s = TeaSession(host, TeaCheck.Replace("65", chance.ToString()), story: TeaDynamic, draws: draws);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal(chance < 100, host.Hint.Contains("若失败"));
        Assert.Equal(chance > 0, host.Hint.Contains("若成功"));
        Assert.Equal(0, draws.Count);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal(status, s.State.Story.Variables["answer"].Text);
        Assert.Equal("selected", s.State.Story.Variables["menu"].Text);
        Assert.Equal(count, draws.Count);
        Assert.Equal(final, s.State.Currency.Silver);
        Assert.Contains(status=="failed" ? "获得 1 两" : "获得 8 两", Assert.Single(host.Receipts));
    }

    [Fact]
    public async Task Preview68_GateIsNotPercentAndRevocationCancelsPress()
    {
        var host = new TeaHost();
        var s = TeaSession(host, """{"result":"gate","check":{"name":"渡牒","condition":"leaf:open"}}""");
        s.Settings.CheckDetail = CheckDisclosure.Exact;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal("渡牒 · 已满足", host.Hint);
        var cursor = new StoryOptionCursor();
        cursor.Refresh(host.Page.Refresh());
        Assert.True(cursor.Press(0));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.True(cursor.Refresh(host.Page.Refresh()));
        Assert.Null(cursor.Release(0));
        Assert.Equal("渡牒 · 未满足", host.Hint);
        Assert.False(host.Row.Enabled);
        host.Menu.Choice.SetResult(1);
        await run;
    }

    [Fact]
    public async Task Preview68_ShowAndEveryFieldCanChangeAlone()
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaCheck, """
            {"cost":"leaf:open","time":{"if":"leaf:open","then":false,"else":true},"risk":"leaf:open",
             "check":{"if":"leaf:open","then":"band","else":"hidden"},
             "note":{"if":"leaf:open","then":{"text":"leaf:account"},"else":"[b]风大[/b]"}}
            """);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Contains("余银 10", host.Hint);
        Assert.Contains("付银", host.Hint);
        Assert.Contains("若失败", host.Hint);
        Assert.DoesNotContain("耗时", host.Hint);
        Assert.Contains(host.Row.Help!.Render(ReadingLayout.Hint).Runs, r => r.Style == ReadingStyle.Positive);
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.Equal("耗时 1 时辰\n[b]风大[/b]", host.Hint);
        host.Menu.Choice.SetResult(1);
        await run;
    }

    [Theory]
    [InlineData(null)]
    [InlineData("{}")]
    [InlineData("""{"visible":false,"cost":true,"note":"不公开"}""")]
    public async Task Preview68_OptionalDisplayDoesNotControlExecution(string? show)
    {
        var host = new TeaHost();
        var s = TeaSession(host, show: show);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Null(host.Row.Help);
        Assert.Null(host.Row.Summary);
        Assert.Null(host.Row.Hint);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal(7, s.State.Currency.Silver);
        Assert.Empty(host.Receipts);
    }

    [Fact]
    public async Task Preview68_SameLabelAndHiddenNewPriceStillRevokePress()
    {
        var host = new TeaHost();
        var s = TeaSession(host, show: null);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var cursor = new StoryOptionCursor();
        cursor.Refresh(host.Page.Refresh());
        Assert.True(cursor.Press(0));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.True(cursor.Refresh(host.Page.Refresh()));
        Assert.Null(cursor.Release(0));
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Equal(10, s.State.Currency.Silver);
    }

    [Theory]
    [InlineData("menu")]
    [InlineData("menu_key")]
    [InlineData("silver")]
    public async Task Preview68_InvalidReceiptCannotSpendOrDraw(string conflict)
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaCheck.Replace("answer", conflict), story: TeaDynamic);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        host.Menu.Choice.SetResult(0);
        var error = await Record.ExceptionAsync(async () => await run);
        Assert.NotNull(error);
        Assert.DoesNotContain("unexpected draw", error.ToString());
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.False(s.State.Story.Variables.ContainsKey("menu"));
    }

    [Theory]
    [InlineData("foreign")]
    [InlineData("percent")]
    [InlineData("cap")]
    [InlineData("misspelled")]
    [InlineData("undeclared")]
    [InlineData("mixed")]
    public void Preview68_BadDefinitionsRejectWholePack(string issue)
    {
        var action = issue switch
        {
            "percent" => TeaCheck.Replace("65", "101"),
            "mixed" => TeaOrder.Replace("\"slots\"", "\"fee\":1,\"slots\""),
            _ => TeaOrder
        };
        var show = issue switch
        {
            "cap" => """{"check":"full"}""",
            "misspelled" => """{"risked":true}""",
            "foreign" => """{"note":{"if":"leaf:open","then":null,"else":{"text":"bad:hidden"}}}""",
            _ => AllFacts
        };
        var pack = TeaPack(action, show, TeaChoice);
        if (issue=="undeclared") pack = pack with { ConditionSource = pack.ConditionSource! with { StoryPreviews = false } };
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));
    }

    [Fact]
    public async Task Preview68_TimeoutAndLateAnswerLeaveActionUntouched()
    {
        var host = new TeaHost();
        var s = TeaSession(host, TeaCheck, story: TeaDynamic.Replace("['茶'])", "['茶'],80)"));
        var slot = s.State.Clock.TimeSlot;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var page = host.Page;
        await run.WaitAsync(TimeSpan.FromSeconds(5));
        host.Menu.Choice.SetResult(0);
        Assert.False(page.IsCurrent);
        Assert.Equal("timeout", s.State.Story.Variables["menu"].Text);
        Assert.False(s.State.Story.Variables.ContainsKey("answer"));
        Assert.Equal(slot, s.State.Clock.TimeSlot);
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Empty(host.Receipts);
    }

    [Fact]
    public async Task Preview68_ReplacedStateRejectsPendingExchange()
    {
        var host = new TeaHost();
        var s = TeaSession(host, story: TeaDynamic);
        var before = RoundTripTask(s);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var page = host.Page;
        Assert.Contains("3 两", host.Hint);
        s.SaveGameService.LoadSave(before);
        Assert.Equal(StoryOutcome.StateReplaced, await run);
        host.Menu.Choice.SetResult(0);
        Assert.False(page.IsCurrent);
        Assert.Null(s.State.Story.Exchange("leaf.once"));
        Assert.False(s.State.Story.Variables.ContainsKey("menu"));
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Empty(host.Receipts);
    }

    [Fact]
    public async Task Preview68_OnlyPhraseAndNestedVisibilityWithoutAnyAction()
    {
        var host = new TeaHost();
        var s = TeaSession(host, null, """
            {"visible":{"if":"leaf:open","then":{"if":"leaf:open","then":true,"else":false},"else":false},
             "note":"掌柜欲言又止。","delayMs":0}
            """);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal("掌柜欲言又止。", host.Hint);
        Assert.Null(host.Row.Summary);
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.Null(host.Row.Hint);
        Assert.Null(host.Row.Help);
        Assert.True(host.Row.Enabled);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal("tea", s.State.Story.Variables["branch"].Text);
        Assert.Equal(10, s.State.Currency.Silver);
        Assert.Empty(host.Receipts);
    }
}
