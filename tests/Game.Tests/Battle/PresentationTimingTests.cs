using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput TimingPack(string id, string json)
    {
        var pack = MediaPack(id);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "presentation-timing.json"), json);
        return pack with { EnablePresentationTiming = true };
    }

    [Theory]
    [InlineData("""{"moveStepMs":-1}""")]
    [InlineData("""{"skillNameMs":801}""")]
    [InlineData("""{"impactMs":10001}""")]
    [InlineData("""{"feedbackMs":-1}""")]
    [InlineData("""{"restMs":5001}""")]
    [InlineData("""{"floatSpacingMs":0}""")]
    [InlineData("""{"floatStartMs":5001}""")]
    [InlineData("""{"speechMs":0}""")]
    [InlineData("""{"dialogueCps":501}""")]
    [InlineData("""{"autoPageMs":99}""")]
    [InlineData("""{"autoPageMs":60001}""")]
    [InlineData("""{"autoSelectChoice":true}""")]
    [InlineData("""{"impactMs":600,"impactMs":700}""")]
    [InlineData("""{"moveStepMs":1.5}""")]
    [InlineData("null")]
    public void Timing58_BadTimingRejectedBeforePlayback(string json)
    {
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(TimingPack("beat", json)));
        Assert.Contains("presentation-timing.json", error.Message);
    }

    [Fact]
    public void Timing58_OptInAndWholeProfileOverride()
    {
        var a=TimingPack("first","""{"allowBattleSkip":true,"autoPageMs":500,"impactMs":500}""");
        var b=TimingPack("last","""{"moveStepMs":0,"skillNameMs":0,"impactMs":0,"feedbackMs":0}""");
        var original=MediaContent().Repository.Timing;
        Assert.False(original.AllowBattleSkip);
        Assert.Equal(0, original.AutoPageMs);
        Assert.Equal(800, original.ImpactMs);
        Assert.True(MediaContent(a).Repository.Timing.AllowBattleSkip);
        var together=MediaContent(a,b);
        Assert.Equal(original with { MoveStepMs=0,SkillNameMs=0,ImpactMs=0,FeedbackMs=0 },together.Repository.Timing);
        Assert.Equal(["first","last"],together.Report.History("timing","default").Select(o=>o.ModId));
        Assert.Single(together.Report.Warnings);
        Assert.Contains("ui.presentation.timing",Assert.Throws<ContentLoadException>(()=>
            MediaContent(a,b with {EnablePresentationTiming=false})).Message);
    }

    [Fact]
    public async Task Timing58_ReentryAndLateCompletionCannotAdvanceNextAction()
    {
        var lane=new PresentationLane();
        var first=new object();
        var blocked=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var second=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var events=new List<string>();
        var run=lane.Enqueue(first,async time=>
        {
            events.Add("start");
            await time.WaitAsync(blocked.Task);
            events.Add(time.Skipped?"skip":"finish");
        });
        var next=lane.Enqueue(new object(),async time=>
        {
            events.Add("next");
            entered.SetResult();
            await time.WaitAsync(second.Task);
            events.Add(time.Skipped?"wrong":"done");
        });
        Assert.Same(run,lane.Enqueue(first,_=>throw new InvalidOperationException()));
        Assert.True(lane.Skip());
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(blocked.TrySetResult());
        Assert.False(blocked.TrySetResult());
        Assert.False(next.IsCompleted);
        second.SetResult();
        await Task.WhenAll(run,next);
        Assert.Same(run,lane.Enqueue(first,_=>throw new InvalidOperationException()));
        Assert.Equal(["start","skip","next","done"],events);
        Assert.False(lane.Busy);
        Assert.False(lane.Skip());
    }

    [Fact]
    public async Task Timing58_CloseReleasesActiveAndDropsQueuedWork()
    {
        var lane=new PresentationLane();
        var signal=new TaskCompletionSource();
        var task=lane.Enqueue(new object(),run=>run.WaitAsync(signal.Task));
        var queued=lane.Enqueue(new object(),_=>throw new InvalidOperationException("stale work"));
        lane.Close();
        lane.Close();
        var after=lane.Enqueue(new object(),_=>Task.CompletedTask);
        foreach(var pending in new[] {task,queued,after})
            await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>pending.WaitAsync(TimeSpan.FromSeconds(5)));
        signal.SetResult();
        Assert.False(lane.Skip());
        Assert.False(lane.Busy);
    }

    [Fact]
    public async Task Timing58_NewActionRunsAfterEarlierFailure()
    {
        var lane=new PresentationLane();
        var issue=new InvalidOperationException("broken clip");
        var failed=lane.Enqueue(new object(),_=>throw issue);
        Assert.Same(issue,await Assert.ThrowsAsync<InvalidOperationException>(()=>failed));
        int count=0;
        await lane.Enqueue(new object(),_=>{count++;return Task.CompletedTask;});
        Assert.Equal(1,count);
        Assert.False(lane.Busy);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Timing58_ParallelEffectsJoinOnceInEitherOrder(bool reverse)
    {
        var lane=new PresentationLane();
        var left=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var right=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var presentation=lane.Enqueue(new object(),time=>time.WaitAsync(Task.WhenAll(left.Task,right.Task)));
        (reverse ? right : left).SetResult();
        Assert.False(presentation.IsCompleted);
        (reverse ? left : right).SetResult();
        await presentation;
        Assert.False(lane.Busy);
    }
}
