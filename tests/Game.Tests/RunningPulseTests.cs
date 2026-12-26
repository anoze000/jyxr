using System.Text.Json;
using Game.Application;
using Game.Content.Loading;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private sealed class PulseClock : TimeProvider
    {
        public double Seconds;
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UnixEpoch.AddSeconds(Seconds);
    }

    [Fact]
    public async Task R9_T2696_T2699_T2700_RestoreRearmsAndRejectsOldPulseAndBrokenSlot()
    {
        var time=new PulseClock();
        var game=ClockSession(time,PulseStory);
        await game.StoryService.ExecuteAsync("replace_clock");
        var prior=game.Generation;
        time.Seconds=6;
        game.ModState.AdvancePulses(prior,1);
        await game.StoryService.ExecuteAsync("collect_clock");
        var save=game.SaveGameService.CreateSave();
        Assert.Equal(7,game.State.Currency.Silver);
        game.SaveGameService.LoadSave(save);
        game.ModState.AdvancePulses(prior,1);
        await game.StoryService.ExecuteAsync("collect_clock");
        Assert.Equal(7,game.State.Currency.Silver);
        game.ModState.AdvancePulses(game.Generation,1);
        var state=game.State;
        var broken=save with { ModValues=[save.ModValues![0] with { Value=JsonSerializer.SerializeToElement(new[]{1}) }] };
        Assert.Contains("courtyard:@pulse.0",Assert.Throws<InvalidDataException>(()=>game.SaveGameService.LoadSave(broken)).Message);
        Assert.Same(state,game.State);
        await game.StoryService.ExecuteAsync("collect_clock");
        Assert.Equal(14,state.Currency.Silver);
    }

    [Theory]
    [InlineData("pulse_start('courtyard',50,1)",true)]
    [InlineData("pulse_clear('courtyard',-1)",true)]
    [InlineData("pulse_clear('courtyard',1)",false)]
    [InlineData("pulse_clear_all('another')",true)]
    [InlineData("pulse_start('courtyard',1)",true)]
    public void R9_RejectUndeclaredOrMalformedClockCommands(string input,bool declared) =>
        Assert.Throws<ContentLoadException>(()=>ClockSession(new(),"# clock\n"+input+"\n",declared));

    [Fact]
    public async Task R9_T2689_T2690_T2694_T2698_T2701_ReplacementGroupRescheduleAndClear()
    {
        var time=new PulseClock();
        var game=ClockSession(time,PulseStory);
        var story=game.StoryService;
        void Tick(double seconds=1)=>game.ModState.AdvancePulses(game.Generation,seconds);
        await story.ExecuteAsync("replace_clock");
        Tick(.9);
        await story.ExecuteAsync("secondary");
        Tick(.2);
        time.Seconds=10;
        await story.ExecuteAsync("collect_clock");
        Assert.Equal(0,game.State.Currency.Silver);
        Tick();
        time.Seconds=-1;
        await story.ExecuteAsync("take_other");
        Assert.Equal(0,game.State.Currency.Silver);
        time.Seconds=1;
        await story.ExecuteAsync("take_other");
        await story.ExecuteAsync("collect_clock");
        Assert.Equal(20,game.State.Currency.Silver);
        await story.ExecuteAsync("start_clock");
        time.Seconds=3;
        await story.ExecuteAsync("collect_clock");
        Assert.Equal(27,game.State.Currency.Silver);
        await story.ExecuteAsync("clear_one");
        Assert.EndsWith(".49",Assert.Single(game.SaveGameService.CreateSave().ModValues!).Key);
        await story.ExecuteAsync("clear_pulses");
        Assert.Null(game.SaveGameService.CreateSave().ModValues);
    }

    private static GameSession ClockSession(PulseClock clock, string script, bool allowed = true)
    {
        var input=TableInput("[]") with { EnablePulse=allowed };
        WriteStory(input.ModDirectoryPath,"pulse.story",script);
        var content=new JsonContentLoader().LoadModContent([TableBase,input]);
        return new GameSession(new GameState(),content.Repository,timeProvider:clock,capabilities:ConfigCapabilities("rules.pulse"));
    }

    private const string PulseStory="""
        # start_clock
        pulse_start('courtyard',0,3.9)
        # replace_clock
        pulse_start('courtyard',0,1,true)
        # secondary
        pulse_start('courtyard',49,-3)
        # preview_clock
        if pulse_ready('courtyard',0,3)
          change_silver(1)
        # collect_clock
        pulse_take('courtyard',0,3,'status_clock')
        if status_clock == 'taken'
          change_silver(7)
        # take_other
        pulse_take('courtyard',49,0,'status_clock')
        if status_clock == 'taken'
          change_silver(20)
        # clear_one
        pulse_clear('courtyard',0)
        # clear_pulses
        pulse_clear_all('courtyard')
        """;

    [Theory]
    [InlineData(2.99,0)]
    [InlineData(3,9)]
    [InlineData(3.01,9)]
    public async Task R9_T2691_T2693_T2695_BothGatesAndOnlyExplicitConsumption(double seconds,int expected)
    {
        var time=new PulseClock();
        var game=ClockSession(time,PulseStory);
        await game.StoryService.ExecuteAsync("start_clock");
        time.Seconds=3600;
        game.ModState.AdvancePulses(game.Generation,3600);
        game.ModState.AdvancePulses(game.Generation,1);
        await game.StoryService.ExecuteAsync("collect_clock");
        Assert.Equal(0,game.State.Currency.Silver);
        time.Seconds=seconds;
        game.ModState.AdvancePulses(game.Generation,1);
        for (int i=0;i<2;i++) await game.StoryService.ExecuteAsync("preview_clock");
        for (int i=0;i<2;i++) await game.StoryService.ExecuteAsync("collect_clock");
        Assert.Equal(expected,game.State.Currency.Silver);
        Assert.Single(game.SaveGameService.CreateSave().ModValues!);
        Assert.Equal(0,game.State.Clock.TotalDays);
    }
}
