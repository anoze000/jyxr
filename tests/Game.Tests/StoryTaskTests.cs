using System.Text.Json;
using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Core.Story;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static GameSession FlowSession(string script, IRuntimeHost? host = null, bool enabled = true,
        string tables = "[]", string? other = null, int flowMinor = 0)
    {
        var input = TableInput(tables) with
        {
            RequiredStoryFlow = enabled ? new Version(1, flowMinor) : null, EnableContext = true
        };
        WriteStory(input.ModDirectoryPath, "flow.story", script);
        if (other != null) WriteStory(input.ModDirectoryPath, "handover.story", other);
        var content = new JsonContentLoader().LoadModContent([TableBase, input]);
        return new GameSession(new GameState(), content.Repository, host ?? new ModGameplayTests.Host(),
            capabilities: ConfigCapabilities("story.flow", "data.tables", "rules.context"));
    }

    private const string TaskEntry = """
        # open_gate
        call setup
        change_silver(100)
        # setup
        task_wait('gate','east','collect',2,'missed')
        change_silver(100)
        # take
        task_resume('gate','east','taken',1)
        # stop_gate
        task_cancel('gate','east','stopped',1)
        # peek
        if task_ready('gate','east') and task_status('gate') == 'waiting'
          seen = task_stage('gate')
        """;

    private const string TaskExit = """
        # collect
        change_silver(7)
        # missed
        change_silver(2)
        """;

    private static SaveGame RoundTripTask(GameSession session) =>
        JsonSerializer.Deserialize<SaveGame>(JsonSerializer.Serialize(session.SaveGameService.CreateSave(), GameJson.Default),
            GameJson.Default)!;

    [Fact]
    public async Task SuspensionSurvivesSaveAndResumesAnotherFileOnlyOnce()
    {
        var s = FlowSession(TaskEntry, other: TaskExit);
        Assert.Null(RoundTripTask(s).StoryState?.Tasks);
        await s.StoryService.ExecuteAsync("open_gate");
        Assert.False(s.State.Story.IsStoryCompleted("setup"));
        Assert.False(s.State.Story.IsStoryCompleted("open_gate"));
        Assert.True(s.Execution.CanSave);
        var waiting = RoundTripTask(s);
        var old = new GameSession(new GameState(), s.ContentRepository);
        var previous = old.State;
        Assert.Throws<InvalidDataException>(() => old.SaveGameService.LoadSave(waiting));
        Assert.Same(previous, old.State);
        s.SaveGameService.LoadSave(waiting);
        await s.StoryService.ExecuteAsync("peek");
        Assert.Equal("east", s.State.Story.Variables["seen"].Text);
        await s.StoryService.ExecuteAsync("take");
        Assert.Equal("completed", s.State.Story.Variables["taken"].Text);
        Assert.True(s.State.Story.IsStoryCompleted("collect"));
        s.SaveGameService.LoadSave(RoundTripTask(s));
        await s.StoryService.ExecuteAsync("open_gate");
        await s.StoryService.ExecuteAsync("take");
        Assert.Equal("closed", s.State.Story.Variables["taken"].Text);
        Assert.Equal(7, s.State.Currency.Silver);
        s.State.Clock.AdvanceTimeSlots(3);
        Assert.Empty(s.StoryTimeKeyExpirationService.CheckExpired());
    }

    [Fact]
    public async Task ExactDeadlineWinsEvenBeforeTheMapPumpsAndCannotBeExtendedOrReplayed()
    {
        var s = FlowSession(TaskEntry, other: TaskExit);
        await s.StoryService.ExecuteAsync("open_gate");
        s.State.Clock.AdvanceTimeSlots(1);
        await s.StoryService.ExecuteAsync("open_gate");
        s.State.Clock.AdvanceTimeSlots(1);
        var service = s.StoryTimeKeyExpirationService;
        var old = Assert.Single(service.CheckExpired());
        await s.StoryService.ExecuteAsync("take");
        Assert.Equal("due", s.State.Story.Variables["taken"].Text);
        s.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.False(await service.ExecuteAsync(old));
        var current = Assert.Single(service.CheckExpired());
        await service.ExecuteAsync(current);
        Assert.False(await service.ExecuteAsync(current));
        Assert.Equal("timeout", s.State.Story.FindTask("gate")!.Status);
        Assert.Equal(2, s.State.Currency.Silver);
    }

    [Fact]
    public async Task ExplicitCancelAndRevisionRejectStaleRevisit()
    {
        var s = FlowSession(TaskEntry, other: TaskExit + """

            # restart
            task_wait('gate','east','collect',0,'',1)
            # retry
            task_resume('gate','east','taken',task_revision('gate'))
            """);
        await s.StoryService.ExecuteAsync("open_gate");
        await s.StoryService.ExecuteAsync("stop_gate");
        Assert.Equal("cancelled", s.State.Story.FindTask("gate")!.Status);
        await s.StoryService.ExecuteAsync("restart");
        await s.StoryService.ExecuteAsync("take");
        Assert.Equal("stale", s.State.Story.Variables["taken"].Text);
        await s.StoryService.ExecuteAsync("retry");
        Assert.Equal(7, s.State.Currency.Silver);
        Assert.Equal(2, s.State.Story.FindTask("gate")!.Revision);
    }

    [Fact]
    public async Task FailedContinuationRestoresTaskAndPaymentTogether()
    {
        var s = FlowSession(TaskEntry, other: TaskExit.Replace("change_silver(7)", "change_silver(7)\nchange_silver(-8)"));
        await s.StoryService.ExecuteAsync("open_gate");
        await Assert.ThrowsAnyAsync<Exception>(() => s.StoryService.ExecuteAsync("take"));
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.Equal("waiting", s.State.Story.FindTask("gate")!.Status);
        Assert.False(s.State.Story.IsStoryCompleted("collect"));
        Assert.True(s.Execution.CanSave);
    }

    [Theory]
    [InlineData("task_wait('key','stage','unknown')", true, "未找到剧情")]
    [InlineData("task_wait('key','stage','here',1)", true, "超时剧情")]
    [InlineData("flagged = task_ready('key','stage')", false, "story.flow")]
    public void TaskCallRequiresDeclaredFlowAndRealSuccessors(string command, bool enabled, string reason)
    {
        var error = Assert.Throws<ContentLoadException>(() => FlowSession("# here\n" + command, enabled: enabled));
        Assert.Contains(reason, error.Message);
        Assert.Contains("courtyard", error.Message);
    }
}
