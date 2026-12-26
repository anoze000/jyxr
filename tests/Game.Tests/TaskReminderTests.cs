using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string DueStory = """
        # timed
        task_wait('letter','west','delivered',1,'lost',0,false)
        # precise
        task_wait('letter','west','delivered',1,'lost')
        # reissue
        task_wait('letter','west','delivered',1,'lost',1,false)
        # revoke
        task_cancel('letter','west','revoked',1)
        # handover
        task_resume('letter','west','handed',1)
        # delivered
        change_silver(7)
        # lost
        change_silver(2)
        """;
    private const string DueRule = """
        {"id":"letter","task":"letter","stage":"west","target":"delivered","title":"leaf:cross","detail":"leaf:why"}
        """;
    private const string DueShow = """
        {"time":true,"reminders":true,"delivery":"leaf:letter","placement":"both"}
        """;
    private static ModManifest CourierManifest() => TeaManifest() with
    {
        Capabilities = [.. TeaManifest().Capabilities!.Where(c => c.Id != "story.flow"),
            new("story.flow","1.2"), new("ui.task-reminders","1.0")]
    };

    private static ModContentInput CourierPack(string rules, string show = DueShow, ModManifest? manifest = null,
        string? action = """{"result":"travel","slots":1}""")
    {
        manifest ??= CourierManifest();
        var pack = TeaPack(action, show, DueStory + "\n" + TeaChoice) with
        {
            ConditionSource = ModStateDeclaration.ReadingSource(manifest),
            RequiredStoryFlow = new Version(1, 2)
        };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "task-reminders.json"), "[" + rules + "]");
        return pack;
    }

    private static GameSession CourierSession(TeaHost host, string rules = DueRule, string show = DueShow)
    {
        var pack = CourierPack(rules, show);
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, "main", new ModManifest("main", "main", "1", ModType.Game,
            SaveImpact.Structural, Dependencies: []));
        var set = new ModLoadout(main, [new ModContext(root, pack.ModDirectoryPath, CourierManifest())]);
        var s = new GameSession(new GameState(), MediaContent(pack).Repository, host,
            randomService: new NoReadingDraw(), capabilities: set.Capabilities);
        s.State.Clock.AdvanceTimeSlots(7);
        return s;
    }

    [Theory]
    [InlineData("precise", false)]
    [InlineData("timed", true)]
    public async Task Reminder73_HaiToZiMatchesActualClaimAfterSave(string entry, bool allowed)
    {
        var host = new TeaHost();
        var s = CourierSession(host);
        await s.StoryService.ExecuteAsync(entry);
        Assert.Equal(TimeSlot.Hai, s.State.Clock.TimeSlot);
        var old = Assert.Single(s.Reminders.Journal());
        var save = RoundTripTask(s);
        s.SaveGameService.LoadSave(save);
        var fresh = Assert.Single(s.Reminders.Journal());
        Assert.NotEqual(old.Identity, fresh.Identity);
        Assert.Equal(old.Detail, fresh.Detail);
        var forecast = s.Reminders.ForAction(1,"leaf:letter")!;
        Assert.Equal(!allowed, forecast.Late);
        Assert.Contains("次日子时", forecast.Text);
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Contains(forecast.Text, host.Hint);
        Assert.Contains(forecast.Text, host.Row.Summary!.Render(ReadingLayout.Hint).PlainText);
        Assert.Equal(TimeSlot.Hai, s.State.Clock.TimeSlot);
        Assert.Empty(s.StoryTimeKeyExpirationService.CheckExpired());
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal(TimeSlot.Zi, s.State.Clock.TimeSlot);
        Assert.Equal(2, s.State.Clock.Day);
        Assert.Equal("waiting", s.State.Story.FindTask("letter")!.Status);
        Assert.Equal(allowed, s.Reminders.Headline() != null);
        await s.StoryService.ExecuteAsync("handover");
        Assert.Equal(allowed ? "completed" : "due", s.State.Story.Variables["handed"].Text);
        Assert.Equal(allowed ? 7 : 0, s.State.Currency.Silver);
        Assert.Empty(s.Reminders.Journal());
    }

    [Fact]
    public async Task Reminder73_ArrivalIsNotDeliveryAndReadingDoesNotPumpTimers()
    {
        var s = CourierSession(new TeaHost(), DueRule.Replace("\"id\":", "\"deliverySlots\":1,\"id\":"));
        await s.StoryService.ExecuteAsync("timed");
        var state = s.State;
        state.Story.SetSlotDeadline("silent", state.Clock, 1, "", true);
        var task = state.Story.FindTask("letter");
        var quote = s.Reminders.ForAction(1,"leaf:letter")!;
        Assert.Contains("次日子时", quote.Text);
        Assert.Contains("次日丑时", quote.Text);
        Assert.Contains("可按时抵达，交付将逾期", quote.Text);
        var unrelated = s.Reminders.ForAction(1)!;
        Assert.False(unrelated.Late);
        Assert.DoesNotContain("交付", unrelated.Text);
        Assert.DoesNotContain("抵达", unrelated.Text);
        Assert.True(quote.Late);
        state.Clock.AdvanceTimeSlots(1);
        for (int i = 0; i < 10; i++) Assert.Contains("本时辰", s.Reminders.Headline());
        Assert.True(state.Story.HasTimeKey("silent"));
        Assert.Equal(TimeSlot.Zi, state.Clock.TimeSlot);
        state.Clock.AdvanceTimeSlots(1);
        Assert.Empty(s.Reminders.Journal());
        Assert.Same(task, state.Story.FindTask("letter"));
        Assert.Equal(0, state.Currency.Silver);
        Assert.True(state.Story.HasTimeKey("silent"));
        var expired = Assert.Single(s.StoryTimeKeyExpirationService.CheckExpired());
        await s.StoryTimeKeyExpirationService.ExecuteAsync(expired);
        Assert.Equal("timeout", state.Story.FindTask("letter")!.Status);
        Assert.Equal(2, state.Currency.Silver);
        Assert.False(await s.StoryTimeKeyExpirationService.ExecuteAsync(expired));
    }

    [Fact]
    public async Task Reminder73_IdenticalNewRoundForcesAnotherChoiceBeforeTimeAdvances()
    {
        var host = new TeaHost();
        var s = CourierSession(host);
        await s.StoryService.ExecuteAsync("timed");
        var before = s.Reminders.ForAction(1,"leaf:letter")!;
        var run = s.StoryService.ExecuteAsync("tea_visit");
        var first = host.Menu.Choice;
        host.Menu.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        Assert.True(s.State.Story.TryClaimTask(s.State.Story.FindTask("letter")!, "cancelled"));
        Assert.Empty(s.Reminders.Journal());
        s.State.Story.WaitForTask("letter", "west", "delivered", 1, s.State.Clock, 1, "lost", false);
        var current = s.Reminders.ForAction(1,"leaf:letter")!;
        Assert.Equal(before.Text, current.Text);
        Assert.NotEqual(before.Identity, current.Identity);
        first.SetResult(0);
        await host.Menu.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(TimeSlot.Hai, s.State.Clock.TimeSlot);
        Assert.False(s.State.Story.Variables.ContainsKey("travel"));
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Equal(TimeSlot.Hai, s.State.Clock.TimeSlot);
    }

    [Fact]
    public void Reminder73_StableOrderVisibleOnlyAndPriorityChangesRetainSelection()
    {
        var s = CourierSession(new TeaHost(), """
            {"id":"z","task":"z","stage":"west","target":"delivered","title":"leaf:why","priority":{"if":"leaf:open","then":3,"else":0}},
            {"id":"b","task":"b","stage":"west","target":"delivered","title":"leaf:cross","priority":1},
            {"id":"a","task":"a","stage":"west","target":"delivered","title":"leaf:cross","priority":1},
            {"id":"first","task":"first","stage":"west","target":"delivered","title":"leaf:cross","priority":-1},
            {"id":"hidden","task":"hidden","stage":"west","target":"delivered","title":"leaf:account","visible":false,"priority":1000},
            {"id":"later","task":"later","stage":"west","target":"delivered","title":"leaf:cross","urgentSlots":0,"priority":200},
            {"id":"plain","task":"plain","stage":"west","target":"delivered","title":"leaf:cross"}
            """, show: """{"time":true,"reminders":true}""");
        foreach (var key in new[] {"hidden","later","plain","b","a","first","z","unpublished"})
        {
            int slots = key switch { "first" or "later" => 1, "plain" => 0, _ => 2 };
            s.State.Story.WaitForTask(key, "west", "delivered", 0, s.State.Clock, slots, slots == 0 ? "" : "lost");
        }
        var cursor = new Game.Application.Formatters.InfoCursor();
        var initial = s.Reminders.Journal();
        Assert.Equal(["leaf:first","leaf:z","leaf:a","leaf:b","leaf:later","leaf:plain"], initial.Select(r => r.Identity.Id));
        Assert.Equal(initial[0].Text, s.Reminders.Headline());
        Assert.DoesNotContain("余银", string.Join("", initial.Select(r => r.Detail)));
        cursor.Replace(initial);
        Assert.True(cursor.Select(initial[1].Identity));
        for (int i = 0; i < 10; ++i) Assert.False(cursor.Replace(s.Reminders.Journal()));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.True(cursor.Replace(s.Reminders.Journal()));
        Assert.Equal("leaf:z", cursor.Current!.Identity.Id);
        Assert.Equal(3, cursor.Index);
        Assert.True(cursor.Move(1));
        Assert.Contains("不限时", cursor.Current!.Detail);
        s.ReplaceState(new GameState());
        Assert.Empty(s.Reminders.Journal());
        Assert.Null(s.Reminders.Headline());
    }

    [Theory]
    [InlineData("{}",false)]
    [InlineData("""{"time":true}""",false)]
    [InlineData("""{"time":false,"reminders":true}""",false)]
    [InlineData("""{"visible":false,"time":true,"reminders":true}""",false)]
    [InlineData("""{"time":true,"reminders":{"if":"leaf:open","then":true,"else":false}}""",true)]
    public async Task Reminder73_AuthorControlsPublicTimeAndWarningIndependently(string show, bool visible)
    {
        var host = new TeaHost();
        var s = CourierSession(host, show: show);
        await s.StoryService.ExecuteAsync("precise");
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Equal(visible, host.Hint.Contains("逾期"));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.DoesNotContain("逾期", host.Hint);
        host.Menu.Choice.SetResult(1);
        await run;
        Assert.Equal(TimeSlot.Hai, s.State.Clock.TimeSlot);
    }

    [Fact]
    public async Task Reminder73_CancelRestartAndStageMismatchWithdrawImmediately()
    {
        var s = CourierSession(new TeaHost());
        await s.StoryService.ExecuteAsync("timed");
        var prior = Assert.Single(s.Reminders.Journal());
        await s.StoryService.ExecuteAsync("revoke");
        Assert.Null(s.Reminders.Headline());
        await s.StoryService.ExecuteAsync("reissue");
        Assert.NotEqual(prior.Identity, Assert.Single(s.Reminders.Journal()).Identity);
        await s.StoryService.ExecuteAsync("handover");
        Assert.Equal("stale", s.State.Story.Variables["handed"].Text);
        Assert.True(s.State.Story.TryClaimTask(s.State.Story.FindTask("letter")!, "cancelled"));
        s.State.Story.WaitForTask("letter","east","delivered",2,s.State.Clock,1,"lost");
        Assert.Null(s.Reminders.ForAction(1,"leaf:letter"));
    }

    [Fact]
    public async Task Reminder73_OrdinaryActionShowsRiskWithoutPromisingDelivery()
    {
        var host = new TeaHost();
        var s = CourierSession(host, show: """{"time":true,"reminders":true}""");
        await s.StoryService.ExecuteAsync("precise");
        var run = s.StoryService.ExecuteAsync("tea_visit");
        Assert.Contains("行动结束时已逾期", host.Hint);
        Assert.DoesNotContain("交付", host.Hint);
        Assert.DoesNotContain("抵达", host.Hint);
        host.Menu.Choice.SetResult(0);
        await run;
        Assert.Equal("waiting", s.State.Story.FindTask("letter")!.Status);
        Assert.Empty(s.Reminders.Journal());
        Assert.Equal(0, s.State.Currency.Silver);
    }

    [Fact]
    public async Task Reminder73_ChangedConditionAndOtherSuccessorDoNotDisclose()
    {
        var s = CourierSession(new TeaHost(), DueRule.Replace("delivered", "lost"));
        await s.StoryService.ExecuteAsync("timed");
        Assert.Empty(s.Reminders.Journal());
        Assert.Null(s.Reminders.ForAction(2));
        var hidden = CourierSession(new TeaHost(), DueRule.Replace("\"id\":", "\"visible\":\"leaf:open\",\"id\":"));
        await hidden.StoryService.ExecuteAsync("precise");
        Assert.NotNull(hidden.Reminders.Headline());
        hidden.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.Empty(hidden.Reminders.Journal());
        Assert.Null(hidden.Reminders.ForAction(2,"leaf:letter"));
    }

    [Theory]
    [InlineData("version")]
    [InlineData("wrong-type")]
    [InlineData("missing-limit")]
    public void Reminder73_DeadlineOverrideRequiresFlow12AndValidArguments(string kind)
    {
        string change = kind switch { "wrong-type" => "1,'lost',0,1", "missing-limit" => "0,'',0,false", _ => "1,'lost',0,false" };
        Assert.Contains("task_wait", Assert.Throws<ContentLoadException>(() =>
            FlowSession(DueStory.Replace("1,'lost',0,false", change), flowMinor: kind == "version" ? 1 : 2)).Message);
    }

    [Theory]
    [InlineData("permission")]
    [InlineData("duplicate")]
    [InlineData("target")]
    [InlineData("title")]
    [InlineData("location")]
    [InlineData("slots")]
    [InlineData("condition")]
    [InlineData("unknown")]
    [InlineData("no-action")]
    [InlineData("bad-link")]
    public void Reminder73_AssemblyRejectsBrokenOrUnauthorizedDisclosure(string kind)
    {
        var row = kind switch
        {
            "duplicate" => DueRule + "," + DueRule,
            "target" => DueRule.Replace("delivered", "missing"),
            "title" => DueRule.Replace("leaf:cross", "unknown:cross"),
            "location" => DueRule.Replace("\"id\":", "\"map\":\"missing\",\"id\":"),
            "slots" => DueRule.Replace("\"id\":", "\"deliverySlots\":-1,\"id\":"),
            "condition" => DueRule.Replace("\"id\":", "\"visible\":\"leaf:unknown\",\"id\":"),
            "unknown" => DueRule.Replace("\"id\":", "\"execute\":true,\"id\":"),
            _ => DueRule
        };
        var pack = CourierPack(row, show: kind == "bad-link" ? DueShow.Replace("leaf:letter", "leaf:lost") : DueShow,
            manifest: kind == "permission" ? TeaManifest() : null,
            action: kind == "no-action" ? null : """{"result":"travel","slots":1}""");
        Assert.Contains(kind is "no-action" or "bad-link" ? "story-previews.json" : "task-reminders.json",
            Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }
}
