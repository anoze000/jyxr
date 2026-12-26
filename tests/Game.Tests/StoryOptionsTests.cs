using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Story;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string FerryButtons = """
        [{"id":"mist","visible":false,"contexts":["game"],"label":"leaf:cross","action":[{"return":"selected"}]},
        {"id":"night","enabled":false,"hint":{"text":"leaf:why","trigger":"both","delayMs":250},"contexts":["game"],"label":"leaf:cross","action":[{"return":"selected"}]},
        {"id":"west","visible":"leaf:open","contexts":["game"],"label":"leaf:cross","action":[{"return":"selected"}]},
        {"id":"east","contexts":["game"],"label":"leaf:cross","action":[{"return":"selected"}]}]
        """;
    private const string FerryMenu = """
        {"ferry_side":{"mist":"leaf:mist","night":"leaf:night","west":"leaf:west","east":"leaf:east"},"ferry_late":{"night":"leaf:night"}}
        """;
    private const string FerryScene = """
        # ferry_visit
        船家：客官，想在哪边上岸？
        - @option(leaf:mist)
          ferry_path = 'mist'
        - @option(leaf:night)
          ferry_path = 'night'
        - @option(leaf:west)
          ferry_path = 'west'
        - @option(leaf:east)
          ferry_path = 'east'
        flow_choose('ferry_side','换一条船？',['mist','night','west','east'],['雾渡','夜渡','过河','过河'])

        # ferry_late_visit
        flow_choose('ferry_late','夜渡已停。',['night'],['夜渡'])

        # ferry_scroll
        flow_choose('ferry_book','要查哪一页？',['p1','p2','p3','p4','p5','p6','p7','p8','p9','p10','p11','p12'],['渡船名录·1','渡船名录·2','渡船名录·3','渡船名录·4','渡船名录·5','渡船名录·6','渡船名录·7','渡船名录·8','渡船名录·9','渡船名录·10','渡船名录·11','渡船名录·12'])
        """;

    private static ModManifest FerryManifest() => ReadingManifest() with
    {
        States = [new("active", "session", "bool", System.Text.Json.JsonSerializer.SerializeToElement(true), "rule")],
        Capabilities = [new("story.options", "1.0"), new("story.flow", "1.0"), new("ui.buttons", "1.0"),
            new("ui.rich-text", "1.0"), new("ui.conditions", "1.0"), new("state.scoped", "1.0"), new("ui.inspection", "1.0")]
    };

    private static ModContentInput FerryPack(string story = FerryScene, string? menu = FerryMenu,
        string buttons = FerryButtons, ModManifest? manifest = null)
    {
        var pack = RichPack("""
            {"id":"cross","contexts":["game"],"fallback":"过河","parts":["过河"]},
            {"id":"why","contexts":["game"],"fallback":"未开放","parts":["夜航暂停"]}
            """, manifest: manifest ?? FerryManifest()) with { RequiredStoryFlow = new Version(1, 0) };
        WriteStory(pack.ModDirectoryPath, "ferry.story", story);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-buttons.json"), buttons);
        if (menu != null) File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "story-options.json"), menu);
        return pack;
    }

    private static GameSession FerrySession(FlowHost host, string story = FerryScene)
    {
        var pack = FerryPack(story);
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, "main", new ModManifest("main", "main", "1", ModType.Game,
            SaveImpact.Structural, Dependencies: []));
        var set = new ModLoadout(main, [new ModContext(root, pack.ModDirectoryPath, FerryManifest())]);
        return new GameSession(new GameState(), MediaContent(pack).Repository, host,
            randomService: new NoReadingDraw(), capabilities: set.Capabilities);
    }

    [Theory]
    [InlineData(1, "west")]
    [InlineData(2, "east")]
    public async Task Options67_DuplicateLabelsMapToBranchThenStableKey(int digit, string key)
    {
        var host = new FlowHost();
        var s = FerrySession(host);
        var run = s.StoryService.ExecuteAsync("ferry_visit");
        var first = host.Current!;
        Assert.Equal([2, 3], first.Options.Select(o => o.Index));
        var cursor = new StoryOptionCursor();
        cursor.Refresh(first.Page!.Refresh());
        Assert.Equal([1, 2, 3], cursor.Rows.Select(r => r.Index));
        Assert.Equal("夜航暂停", cursor.Rows[0].Help!.Render(Game.Core.Definitions.ReadingLayout.Hint).PlainText);
        var old = host.Choice;
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        old.SetResult(cursor.Shortcut(digit)!.Value);
        await host.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(first.Page.IsCurrent);
        Assert.Equal(key, s.State.Story.Variables["ferry_path"].Text);
        var second = host.Current!.Page!;
        var next = new StoryOptionCursor();
        next.Refresh(second.Refresh());
        Assert.Null(next.Release(2));
        Assert.Null(next.Shortcut(3));
        Assert.Equal(key, next.Rows.Single(r => r.Index == next.Shortcut(digit)).Key);
        host.Choice.SetResult(next.Shortcut(digit)!.Value);
        Assert.Equal(StoryOutcome.Completed, await run);
        Assert.Equal("selected", s.State.Story.Variables["ferry_side"].Text);
        Assert.Equal(key, s.State.Story.Variables["ferry_side_key"].Text);
        Assert.False(second.IsCurrent);
    }

    [Fact]
    public async Task Options67_RemovingOwnerCancelsGestureAndRevealingItPreservesValidFocus()
    {
        var host = new FlowHost();
        var s = FerrySession(host);
        var run = s.StoryService.ExecuteAsync("ferry_visit");
        var cursor = new StoryOptionCursor();
        var page = host.Current!.Page!;
        cursor.Refresh(page.Refresh());
        Assert.True(cursor.Press(2));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.True(cursor.Refresh(page.Refresh()));
        Assert.Equal(3, cursor.Focus);
        Assert.Null(cursor.Release(2));
        Assert.Null(cursor.Release(3));
        s.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(true));
        cursor.Refresh(page.Refresh());
        Assert.Equal(3, cursor.Focus);
        Assert.True(cursor.Press(3));
        Assert.False(cursor.Refresh(page.Refresh()));
        Assert.Equal(3, cursor.Release(3));
        Assert.Null(cursor.Release(3));
        s.Execution.End(StoryOutcome.MainMenu);
        await run;
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(99)]
    public async Task Options67_InvalidHostCannotBypassLocks(int answer)
    {
        var host = new FlowHost();
        var s = FerrySession(host);
        var run = s.StoryService.ExecuteAsync("ferry_visit");
        host.Choice.SetResult(answer);
        var error = await Record.ExceptionAsync(async () => await run);
        Assert.Contains("隐藏、锁定", error!.ToString());
        Assert.False(s.State.Story.Variables.ContainsKey("ferry_path"));
        Assert.Null(s.Execution.Pending);
    }

    [Theory]
    [InlineData("mist")]
    [InlineData("night")]
    public async Task Options67_NoRequiredExitReportsInsteadOfAnswering(string button)
    {
        var host = new FlowHost();
        var s = FerrySession(host, $"# visit\n客：请选择\n- @option(leaf:{button})\n  change_silver(3)");
        var error = await Record.ExceptionAsync(async () => await s.StoryService.ExecuteAsync("visit"));
        Assert.Contains("必选项全部隐藏或锁定", error!.ToString());
        Assert.Equal(0, host.Calls);
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.Null(s.Execution.Pending);
    }

    [Theory]
    [InlineData(0, "cancelled")]
    [InlineData(60, "timeout")]
    public async Task Options67_NoEnabledBusinessRowStillHasCancelAndIndependentDeadline(int ms, string status)
    {
        var host = new FlowHost();
        var s = FerrySession(host, $"# visit\nflow_choose('ferry_late','夜渡',['night'],['夜渡'],{ms})");
        var run = s.StoryService.ExecuteAsync("visit");
        var choice = host.Current!;
        var page = choice.Page!;
        var cursor = new StoryOptionCursor();
        cursor.Refresh(page.Refresh());
        Assert.Null(cursor.Shortcut(1));
        Assert.Equal(choice.CancelIndex, cursor.Focus);
        if (ms == 0) host.Choice.SetResult(cursor.Focus);
        await run.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.False(page.IsCurrent);
        host.Choice.TrySetResult(0);
        Assert.Equal(status, s.State.Story.Variables["ferry_late"].Text);
        Assert.Equal("", s.State.Story.Variables["ferry_late_key"].Text);
    }

    [Theory]
    [InlineData("ferry_visit")]
    [InlineData("ferry_scroll")]
    public async Task Options67_ReloadDuringPressAndLateCallbackCannotAnswerNewPage(string segment)
    {
        var host = new FlowHost();
        var s = FerrySession(host);
        var state = RoundTripTask(s);
        var first = s.StoryService.ExecuteAsync(segment);
        var previous = host.Current!.Page!;
        var late = host.Choice;
        s.SaveGameService.LoadSave(state);
        Assert.Equal(StoryOutcome.StateReplaced, await first);
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var next = s.StoryService.ExecuteAsync("ferry_scroll");
        var current = host.Current!.Page!;
        late.SetResult(2);
        Assert.False(previous.IsCurrent);
        Assert.Throws<OperationCanceledException>(() => previous.Refresh());
        Assert.True(current.IsCurrent);
        var cursor = new StoryOptionCursor();
        cursor.Refresh(current.Refresh());
        cursor.Move(11);
        Assert.Equal(11, cursor.Focus);
        Assert.Null(cursor.Shortcut(12));
        host.Choice.SetResult(cursor.Focus);
        await next;
        Assert.Equal("p12", s.State.Story.Variables["ferry_book_key"].Text);
        Assert.False(s.State.Story.Variables.ContainsKey("ferry_path"));
    }

    [Theory]
    [InlineData("missing")]
    [InlineData("owner")]
    [InlineData("action")]
    [InlineData("duplicate")]
    [InlineData("undeclared")]
    public void Options67_RefuseBadBindingsBeforePublishing(string bad)
    {
        var pack = FerryPack(
            bad == "missing" ? FerryScene.Replace("leaf:west", "leaf:gone") : FerryScene,
            bad == "owner" ? FerryMenu.Replace("leaf:west", "foreign:west") :
            bad == "duplicate" ? """{"side":{"a":"leaf:east","a":"leaf:west"}}""" : FerryMenu,
            bad == "action" ? FerryButtons.Replace("selected", "other") : FerryButtons);
        if (bad == "undeclared") pack = pack with { ConditionSource = pack.ConditionSource! with { StoryOptions = false } };
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));
    }

    [Fact]
    public async Task Options67_FilteredSourceKeepsOriginalIndexAndInsertedMarkerRemainsPlain()
    {
        var host = new FlowHost();
        var s = FerrySession(host, """
            # visit
            客：选路
            - 剪去 if false
              change_silver(2)
            - @option(leaf:night)
              change_silver(3)
            - 入城
              change_silver(7)
            flow_choose('plain','出城',['road'],['@option(leaf:night)'])
            """);
        var run = s.StoryService.ExecuteAsync("visit");
        Assert.Equal(2, Assert.Single(host.Current!.Options).Index);
        var first = host.Choice;
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        first.SetResult(2);
        await host.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(7, s.State.Currency.Silver);
        Assert.Equal("@option(leaf:night)", host.Current!.Page!.Refresh()[0].Text);
        host.Choice.SetResult(0);
        await run;
        Assert.Equal("road", s.State.Story.Variables["plain_key"].Text);
    }

    [Fact]
    public async Task Options67_NoOptInLeavesMarkerLiteral()
    {
        var pack = FerryPack(menu: null);
        var s = ReadSession(pack with { ConditionSource = pack.ConditionSource! with { StoryOptions = false } });
        var host = new FlowHost();
        var run = new StoryService(s, host).ExecuteAsync("ferry_visit");
        Assert.Null(host.Current!.Page);
        Assert.Equal("@option(leaf:mist)", host.Current.Options[0].Text);
        s.Execution.End(StoryOutcome.MainMenu);
        await run;
    }
}
