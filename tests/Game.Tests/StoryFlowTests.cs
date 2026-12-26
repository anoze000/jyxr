using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private sealed class FlowHost : IRuntimeHost
    {
        public TaskCompletionSource<int> Choice { get; set; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<BattleOutcome> Battle { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Display { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ChoiceContext? Current { get; private set; }
        public int Calls { get; private set; }
        public TaskCompletionSource SecondMenu { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token)
        {
            Calls++;
            Current = choice;
            if (Calls == 2) SecondMenu.TrySetResult();
            return new(Choice.Task);
        }
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) => new(Battle.Task);
        public ValueTask DialogueAsync(DialogueContext dialogue, CancellationToken token) => new(Display.Task);
        [StoryCommand("wait")]
        private ValueTask Wait(double duration, CancellationToken cancellationToken) => new(Display.Task);
    }

    [Theory]
    [InlineData("test_story", "call", true)]
    [InlineData("test_story", "jump", true)]
    [InlineData("addon_entry", "call", false)]
    [InlineData("addon_entry", "jump", false)]
    public async Task FlowProtectionFollowsTheEffectiveSegmentAcrossPackages(string start, string transfer, bool protectedTarget)
    {
        var primary = CreateTestPrimaryModDirectory();
        var addon = CreateSparseAddonDirectory();
        var afterCall = transfer == "call" ? "change_silver(1)" : "";
        WriteStory(primary, "test.story", $"""
            # test_story
            {transfer} replaced
            {afterCall}
            # replaced
            change_silver(100)
            # original
            客人：旧段。
            """);
        WriteStory(addon, "bridge.story", $"""
            # addon_entry
            {transfer} original
            {afterCall}
            # replaced
            客人：覆盖段。
            """);
        var content = new JsonContentLoader().LoadModContent([
            new ModContentInput("test-base", primary, true),
            new ModContentInput("courtyard", addon, false) { EnableStoryFlow = true },
        ]);
        var host = new FlowHost();
        var s = new GameSession(new GameState(), content.Repository, host, capabilities: ConfigCapabilities("story.flow"));
        var run = s.StoryService.ExecuteAsync(start);
        Assert.False(run.IsCompleted);
        if (protectedTarget)
        {
            var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
            Assert.Equal("courtyard/bridge", ticket.ScriptId);
            Assert.Equal("replaced", ticket.Segment);
            Assert.Equal(2, ticket.Step);
        }
        else Assert.Null(s.Execution.Pending);
        host.Display.SetResult();
        Assert.Equal(StoryOutcome.Completed, await run);
        Assert.Null(s.Execution.Pending);
        Assert.Equal(transfer == "call" ? 1 : 0, s.State.Currency.Silver);
    }

    [Fact]
    public async Task FlowChoiceReturnsToTheCallingFileBeforeOfferingTheNextMenu()
    {
        var host = new FlowHost();
        var s = FlowSession("""
            # visit
            call inner
            flow_choose('outer_choice','返程',['west'],['西岸'])
            """, host, other: """
            # inner
            flow_choose('inner_choice','出发',['east'],['东岸'])
            return
            """);
        var run = s.StoryService.ExecuteAsync("visit");
        var first = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("courtyard/handover", first.ScriptId);
        Assert.Equal("inner", first.Segment);
        var initial = host.Choice;
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        initial.SetResult(0);
        await host.SecondMenu.Task.WaitAsync(TimeSpan.FromSeconds(3));
        var second = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("courtyard/flow", second.ScriptId);
        Assert.Equal("visit", second.Segment);
        Assert.Equal(4, second.Step);
        Assert.False(s.Execution.CancelRequest(first));
        host.Choice.SetResult(0);
        Assert.Equal(StoryOutcome.Completed, await run);
        Assert.Equal("east", s.State.Story.Variables["inner_choice_key"].Text);
        Assert.Equal("west", s.State.Story.Variables["outer_choice_key"].Text);
    }

    private const string FlowMenu = """
        # visit
        call choose_side
        if side == 'selected' and side_key == 'right'
          change_silver(5)
        # choose_side
        flow_choose('side','选一处',['left','right'],['茶席','茶席'])
        return
        """;

    [Theory]
    [InlineData("['zhang','an']","乙","b")]
    [InlineData("['04zhang','12an']","甲","a")]
    [InlineData("['剑','刀']","乙","b")]
    [InlineData("['同','同']","甲","a")]
    public async Task T383_OrderIsOrdinalStableAndSelectionReturnsTheBoundKey(string sort,string label,string key)
    {
        var script = "# school\nflow_choose('pick','武学',['a','b'],['甲','乙'],0,"+sort+")";
        var host = new FlowHost();
        var session = FlowSession(script,host,flowMinor:3);
        var run = session.StoryService.ExecuteAsync("school");
        Assert.Equal(label,host.Current!.Options.First().Text);
        Assert.Equal(2,host.Current.CancelIndex);
        host.Choice.SetResult(0);
        Assert.Equal(StoryOutcome.Completed,await run);
        Assert.Equal(key,session.State.Story.Variables["pick_key"].Text);
        Assert.Contains("1.3",Assert.Throws<ContentLoadException>(()=>FlowSession(script,flowMinor:2)).Message);
        Assert.Throws<ContentLoadException>(()=>FlowSession(script.Replace(sort,"['a']"),flowMinor:3));
    }

    [Fact]
    public async Task ReplacedNestedChoiceCannotAdvanceOrCancelItsReplacement()
    {
        var host = new FlowHost();
        var s = FlowSession(FlowMenu, host);
        var oldState = RoundTripTask(s);
        var first = s.StoryService.ExecuteAsync("visit");
        var old = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("courtyard/flow", old.ScriptId);
        Assert.Equal("choose_side", old.Segment);
        Assert.Equal(2, old.Step);
        Assert.False(s.Execution.CanSave);
        var late = host.Choice;
        s.SaveGameService.LoadSave(oldState);
        Assert.Equal(StoryOutcome.StateReplaced, await first);
        Assert.Equal("expired", old.Result);
        host.Choice = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var second = s.StoryService.ExecuteAsync("visit");
        var current = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.True(current.Generation > old.Generation && current.Number > old.Number);
        late.SetResult(1);
        Assert.False(late.TrySetResult(1));
        Assert.False(s.Execution.CancelRequest(old));
        Assert.Same(current, s.Execution.Pending);
        Assert.Empty(s.State.Story.Variables);
        host.Choice.SetResult(1);
        Assert.Equal(StoryOutcome.Completed, await second);
        Assert.Equal("right", current.Target);
        Assert.Equal(5, s.State.Currency.Silver);
        Assert.Equal(2, host.Calls);
    }

    [Theory]
    [InlineData("empty", "flow_choose('side','选',[],[])")]
    [InlineData("cancelled", "flow_choose('side','选',['x'],['甲'])")]
    [InlineData("timeout", "flow_choose('side','选',['x'],['甲'],10)")]
    public async Task ExplicitBranchesClearOldReturnAndCanContinue(string expected, string command)
    {
        var host = new FlowHost();
        var s = FlowSession("# visit\nside_key = 'old'\n" + command + "\nif side != 'selected'\n  change_silver(3)", host);
        var run = s.StoryService.ExecuteAsync("visit");
        if (expected == "cancelled") host.Choice.SetResult(host.Current!.CancelIndex!.Value);
        await run.WaitAsync(TimeSpan.FromSeconds(4));
        Assert.Equal(expected, s.State.Story.Variables["side"].Text);
        Assert.Equal("", s.State.Story.Variables["side_key"].Text);
        Assert.Equal(3, s.State.Currency.Silver);
        Assert.Equal(expected == "empty" ? 0 : 1, host.Calls);
        Assert.Null(s.Execution.Pending);
    }

    [Theory]
    [InlineData("wait(1)", "wait")]
    [InlineData("客人：请留步。", "dialogue")]
    [InlineData("battle sample_battle\n- win\n  change_silver(2)", "battle")]
    public async Task EndDuringHostTakeoverNeverCompletesAbandonedStep(string body, string owner)
    {
        var host = new FlowHost();
        var s = FlowSession("# visit\n" + body + "\nchange_silver(5)", host);
        var run = s.StoryService.ExecuteAsync("visit");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal(owner, ticket.Owner);
        s.Execution.End(StoryOutcome.MainMenu);
        Assert.Equal(StoryOutcome.MainMenu, await run.WaitAsync(TimeSpan.FromSeconds(3)));
        host.Display.SetResult();
        host.Battle.SetResult(BattleOutcome.Win);
        Assert.Equal("terminal", ticket.Result);
        Assert.False(s.State.Story.IsStoryCompleted("visit"));
        Assert.Equal(0, s.State.Currency.Silver);
    }

    [Fact]
    public async Task BattleTimeoutTakesItsOwnBranchAndReturnsOnce()
    {
        var host = new FlowHost();
        var s = FlowSession("""
            # visit
            battle sample_battle
            - win
              change_silver(100)
            - timeout
              change_silver(4)
            change_silver(1)
            """, host);
        var run = s.StoryService.ExecuteAsync("visit");
        var ticket = Assert.IsType<StoryRequestTicket>(s.Execution.Pending);
        Assert.Equal("sample_battle", ticket.Target);
        host.Battle.SetResult(BattleOutcome.Timeout);
        Assert.Equal(StoryOutcome.Completed, await run);
        Assert.Equal("Timeout", ticket.Result);
        Assert.Equal(5, s.State.Currency.Silver);
    }
}
