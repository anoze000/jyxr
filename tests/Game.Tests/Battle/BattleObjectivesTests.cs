using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Story;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string PassGoals = """
        {"rules":[
          {"id":"gate","priority":20,"result":"lose","reason":"关口失守","any":[
            {"kind":"occupy","target":"team:2","positions":[{"x":5,"y":1}]},
            {"kind":"defeated","target":"member:a"}]},
          {"id":"keep","priority":10,"result":"win","all":[
            {"kind":"alive","target":"member:a"},{"kind":"defeated","target":"boss"}]},
          {"id":"clock","result":"timeout","at":"tick","all":[{"kind":"ticks","value":3}]}
        ]}
        """;

    private static ModContentInput PassPack(string goals = PassGoals, string? story = null, string extra = "") =>
        EncounterPack(SimplePools, story: story, settings: "\"deployment\":{},\"roundScaling\":false," +
            extra + "\"objectives\":" + goals + ",") with { EnableObjectives = true, EnableFieldRules = true };

    private static GameSession PassSession(string goals = PassGoals, string? story = null,
        IRuntimeHost? host = null, string extra = "")
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase,PassPack(goals,story,extra)]);
        var game = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game);
        var caps = new ModLoadout(game with { Manifest = game.Manifest with
            { Capabilities = [new("battle.modes","1.4"),new("story.flow","1.0")] } }, []).Capabilities;
        var s = host == null ? new GameSession(new GameState(),repo,capabilities:caps) :
            new GameSession(new GameState(),repo,host,capabilities:caps);
        s.PartyService.Join("a","ally_warrior");
        return s;
    }

    [Fact]
    public void Objective_ClockStopsBeforeSelectingAnotherActorAndCannotResume()
    {
        var s = PassSession();
        using var run = s.BattleService.BeginChallenge("raid");
        using var stage = run.OpenStage();
        var request = StageRequest(stage);
        var state = s.BattleService.BuildBattleState(request);
        var engine = new BattleEngine();
        engine.StartBattle(state);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.PreviewVictorySettlement(state,request));
        Assert.Equal(BattleCommandFailureReason.TimelineAdvanceLimitReached,
            engine.AdvanceUntilNextAction(state,2).Failure!.Reason);
        Assert.Null(state.Decision);
        var step = engine.AdvanceUntilNextAction(state);
        Assert.Equal(BattleCommandFailureReason.BattleEnded,step.Failure!.Reason);
        var last = Assert.IsType<BattleDecision>(state.Decision);
        Assert.Equal(("clock",3L,0L), (last.RuleId,last.Tick,last.CompletedActions));
        Assert.Equal(BattleOutcomeKind.Timeout,last.Outcome.Kind);
        Assert.Same(last.Outcome,BattleOutcomeEvaluator.Evaluate(state));
        Assert.False(state.TrySurrender());
        Assert.False(state.TryChangeTeam(state.Units[0].Id,2));
        Assert.False(engine.StartBattle(state).Success);
        Assert.False(engine.AdvanceUntilNextAction(state).Success);
        Assert.Equal(3,state.Tick);
        Assert.Same(last,state.Decision);
        Assert.Throws<InvalidOperationException>(() => s.BattleService.PreviewVictorySettlement(state,request));
        stage.Dispose();
        var next = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        engine.StartBattle(next);
        Assert.Null(next.Decision);
        Assert.Equal(0,next.Tick);
    }

    [Fact]
    public void Objective_GateBreachEndsOnArrivalAndLocksRollback()
    {
        var s = PassSession();
        using var run = s.BattleService.BeginChallenge("raid");
        var state = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var engine = new BattleEngine();
        engine.StartBattle(state);
        var enemy = state.Units[1];
        enemy.ActionGauge = 100;
        Assert.True(engine.BeginAction(state,enemy.Id).Success);
        Assert.False(engine.MoveTo(state,enemy.Id,new(2,1)).Success);
        Assert.Null(state.Decision);
        Assert.True(engine.MoveTo(state,enemy.Id,new(5,1)).Success);
        Assert.Equal("关口失守",state.Decision!.Reason);
        Assert.Equal(ObjectiveCheck.Move,state.Decision.Check);
        Assert.Equal(2,state.Decision.Outcome.WinningTeam);
        Assert.False(BattleEngine.RollbackMove(state,enemy.Id).Success);
        Assert.Equal(new GridPosition(5,1),enemy.Position);
        Assert.Null(state.CurrentAction);
    }

    [Fact]
    public void Objective_ReinforcementAndPhasePrecedeCountAtDeadline()
    {
        const string extra = """
            "field":{"initial":"watch","phases":{"watch":[],"alert":[]},"events":[
              {"id":"bell","when":"tick","value":3,"to":"alert","reinforcements":[
                {"template":"enemy_scout","team":2,"positions":[{"x":6,"y":0}]}]}]},
            """;
        var s = PassSession("""
            {"rules":[{"id":"timeout","result":"timeout","all":[{"kind":"ticks","value":3}]},
             {"id":"alarm","priority":1,"result":"draw","all":[{"kind":"phase","target":"alert"},
              {"kind":"count","target":"team:2","min":3,"max":3}]}]}
            """,extra:extra);
        using var run = s.BattleService.BeginChallenge("raid");
        var state = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var engine = new BattleEngine();
        engine.StartBattle(state);
        var result = engine.AdvanceUntilNextAction(state);
        Assert.Contains(result.Messages.OfType<BattleFact>(),m=>m.Kind==BattleFactKind.ReinforcementArrived);
        Assert.Equal(("alarm","alert",BattleOutcomeKind.Draw),
            (state.Decision!.RuleId,state.Decision.Phase,state.Decision.Outcome.Kind));
    }

    [Theory]
    [InlineData("disabled",false,BattleOutcomeKind.Ongoing)]
    [InlineData("draw",true,BattleOutcomeKind.Draw)]
    [InlineData("lose",true,BattleOutcomeKind.Winner)]
    public void Objective_SurrenderRespectsPolicyAndStageLifetime(string policy,bool accepted,BattleOutcomeKind expected)
    {
        var s = PassSession(PassGoals.Replace("\"rules\":","\"surrender\":\""+policy+"\",\"rules\":"));
        using var run = s.BattleService.BeginChallenge("siege");
        using var stage = run.OpenStage();
        var state = s.BattleService.BuildBattleState(StageRequest(stage));
        var engine = new BattleEngine();
        Assert.False(state.TrySurrender());
        engine.StartBattle(state);
        Assert.Equal(accepted,state.CanSurrender);
        Assert.Equal(accepted,state.TrySurrender());
        Assert.Equal(expected,BattleOutcomeEvaluator.Evaluate(state).Kind);
        if (accepted) Assert.Equal(BattleEndCause.Surrender,state.Decision!.Cause);
        Assert.False(state.TrySurrender());
        stage.Dispose();
        Assert.False(engine.AdvanceUntilNextAction(state).Success);
        Assert.False(state.TrySurrender());
    }

    [Theory]
    [InlineData("boss","win",100)]
    [InlineData("dead","lose",10)]
    [InlineData("clock","timeout",30)]
    [InlineData("clock","fallback",10)]
    [InlineData("give","surrender",50)]
    [InlineData("give","fallback",10)]
    [InlineData("tie","draw",40)]
    [InlineData("tie","fallback",10)]
    [InlineData("cancel","cancel",1)]
    public async Task Objective_StoryConsumesOnlyCommittedDecision(string path,string branch,int silver)
    {
        var host = new ModeHost();
        var story = CampStory + (branch == "fallback" ? "" :
            "\n- draw\n  change_silver(40)\n- timeout\n  change_silver(30)\n- surrender\n  change_silver(50)");
        var s = PassSession(path == "tie" ? PassGoals.Replace("timeout","draw") : PassGoals,story,host);
        var task = s.StoryService.ExecuteAsync("camp");
        var context = Assert.IsType<BattleContext>(host.Seen);
        if (path != "cancel")
        {
            var state = s.BattleService.BuildBattleState(new OrdinaryBattleRequest("yard_map",["a"])
                { Instance = context.Instance });
            var engine = new BattleEngine();
            engine.StartBattle(state);
            if (path == "give") Assert.True(state.TrySurrender());
            else
            {
                if (path == "boss") state.Units[2].TakeDamage(9999);
                if (path == "dead") state.Units[0].TakeDamage(9999);
                engine.AdvanceUntilNextAction(state);
            }
            Assert.NotNull(state.Decision);
        }
        // Even an incorrect legacy win/lose callback cannot replace the committed terminal result.
        host.Result.SetResult(path == "cancel" ? BattleOutcome.Cancel :
            path == "boss" ? BattleOutcome.Lose : BattleOutcome.Win);
        Assert.Equal(StoryOutcome.Completed,await task);
        Assert.Equal(silver,s.State.Currency.Silver);
        Assert.False(s.BattleService.InChallenge);
        Assert.Null(s.Execution.Pending);
    }

    [Theory]
    [InlineData("1.3",false,false)]
    [InlineData("1.4",true,false)]
    [InlineData("1.4",false,true)]
    public void Objective_VersionGuard(string version,bool optional,bool expected)
    {
        var m = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities = [new("battle.modes",version,optional)] };
        Assert.Equal(expected,ModCapabilities.RequestsObjectives(m));
    }

    [Fact]
    public void Objective_DefinitionAndCallerNeedTheirOwnPermission()
    {
        var pack = PassPack() with { EnableObjectives = false };
        Assert.Contains("1.4",Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,pack])).Message);
        var dir = CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader = new ModContentInput("other",dir,false)
            { EnableBattleModes=true,EnableDeployment=true,EnableEncounter=true,EnableFieldRules=true,EnableStoryFlow=true };
        Assert.Contains("1.4",Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,PassPack(),reader])).Message);
    }

    [Theory]
    [InlineData("start",true)]
    [InlineData("actionStart",false)]
    public void Objective_MissingMemberIsNotADeathAndEntryMayOverrideSurvivors(string at,bool instant)
    {
        var s = PassSession("""
            {"rules":[{"id":"missing","priority":5,"result":"lose",
                "all":[{"kind":"defeated","target":"member:nobody"}]},
              {"id":"ready","at":"AT","result":"win",
                "all":[{"kind":"alive","target":"member:a"},{"kind":"count","target":"team:2","min":2}]}]}
            """.Replace("AT",at));
        using var run = s.BattleService.BeginChallenge("raid");
        var field = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var engine = new BattleEngine();
        engine.StartBattle(field);
        Assert.Equal(instant,field.Decision != null);
        if (!instant)
        {
            field.Units[0].ActionGauge = 100;
            Assert.Null(engine.AdvanceUntilNextAction(field).Value);
        }
        Assert.Equal("ready",field.Decision!.RuleId);
        Assert.Null(field.CurrentAction);
        Assert.Equal(0,field.CompletedActions);
    }

    [Theory]
    [InlineData("gate","clock")]
    [InlineData("timeout","cancel")]
    [InlineData("team:2","team:3")]
    [InlineData("member:a","member:")]
    [InlineData("boss","character:unknown")]
    [InlineData("occupy","other")]
    [InlineData("\"x\":5","\"x\":11")]
    [InlineData("\"at\":\"tick\"","\"at\":\"before\"")]
    [InlineData("\"value\":3","\"value\":0")]
    [InlineData("\"value\":3","\"value\":3,\"target\":\"boss\"")]
    [InlineData("\"kind\":\"ticks\",\"value\":3","\"kind\":\"count\",\"target\":\"all\",\"min\":3,\"max\":2")]
    [InlineData("\"kind\":\"ticks\",\"value\":3","\"kind\":\"phase\",\"target\":\"ghost\"")]
    [InlineData("\"rules\":","\"surrender\":\"win\",\"rules\":")]
    [InlineData("\"any\":[","\"all\":[],\"any\":[")]
    public void Objective_InvalidConfigurationIsRejectedBeforePlay(string from,string to)
    {
        var invalid = PassPack(PassGoals.Replace(from,to));
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,invalid]));
    }
}

public sealed partial class BattleEngineTests
{
    private static BattleState ObjectiveBoard(BattleUnit[] units, BattleObjective[] rules,
        BattleFieldRules? field = null, EnemyOrigin? boss = null)
    {
        var deploy = new BattleDeployment(null,null,false,new HashSet<string>(),new HashSet<string>(),
            new Dictionary<string,int>(),new HashSet<GridPosition>(),[]);
        var parameters = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
        {
            Deployment = deploy, Objectives = new(rules.OrderByDescending(x=>x.Priority).ToArray(),SurrenderPolicy.Lose),
            Field = field
        };
        return new(new BattleGrid(7,4),units,new()
        {
            EnableGuardRules = true, EnableDefeatRules = true,
            Instance = new(Guid.NewGuid(),1,new("pass","watch","map","six",parameters)),
            EnemyOrigins = boss == null ? [] : [boss]
        });
    }

    [Theory]
    [InlineData("none",30,"protect",2)]
    [InlineData("none",20,"protect",2)]
    [InlineData("none",10,"kill",1)]
    [InlineData("guard",30,"kill",1)]
    [InlineData("revive",30,"kill",1)]
    public void Objective_FinalStrikeResolvesHostageBossAndDeadlineOnce(string rescue,int priority,string expected,int team)
    {
        var actor = StageCaster([Direct(100)],area:true);
        var hostage = rescue switch
        {
            "guard" => LifeTarget(80,0,SaveLife(new("protect","write"))),
            "revive" => LifeTarget(80,0,new HookAffix
                { Timing = HookTiming.AfterDefeat,Effects = [new ReviveEffect(5000)] }),
            _ => LifeTarget(80,0)
        };
        var origin = new EnemyOrigin(0,"chief",true,"bandit",0,[]);
        var boss = CreateUnit(origin.UnitId,2,new(2,1),hp:80);
        var state = ObjectiveBoard([actor,hostage,boss],[
            new("protect","人质退场",priority,ObjectiveResult.Lose,ObjectiveCheck.Any,true,
                [new(ObjectiveKind.Defeated,"character:victim")]),
            new("kill","首领退场",20,ObjectiveResult.Win,ObjectiveCheck.ActionEnd,true,
                [new(ObjectiveKind.Defeated,"boss"),new(ObjectiveKind.Actions,Value:1)]),
            new("deadline","最后行动结束",0,ObjectiveResult.Timeout,ObjectiveCheck.Any,true,
                [new(ObjectiveKind.Actions,Value:1)])],boss:origin);
        var engine = new BattleEngine();
        engine.StartBattle(state);
        var skill = Ready(engine,state);
        var forecast = engine.PreviewCast(state,actor.Id,skill,boss.Position);
        Assert.True(forecast.Resolved,forecast.Unavailable);
        Assert.Null(state.Decision);
        Assert.Equal(0,state.CompletedActions);
        var cast = engine.CastSkill(state,actor.Id,skill,boss.Position);
        Assert.True(cast.Success);
        Assert.False(boss.IsAlive);
        Assert.Equal(rescue == "none" ? 0 : rescue == "guard" ? 1 : 50,hostage.Hp);
        var decision = Assert.IsType<BattleDecision>(state.Decision);
        Assert.Equal(expected,decision.RuleId);
        Assert.Equal(team,decision.Outcome.WinningTeam);
        Assert.Equal(1,decision.CompletedActions);
        var mp = actor.Mp;
        Assert.False(state.TrySurrender());
        Assert.False(engine.CastSkill(state,actor.Id,skill,boss.Position).Success);
        Assert.False(engine.EndAction(state,actor.Id).Success);
        Assert.False(engine.BeginAction(state,actor.Id).Success);
        Assert.Equal(mp,actor.Mp);
        Assert.Same(decision,state.Decision);
    }

    [Theory]
    [InlineData(1,50)]
    [InlineData(2,100)]
    public void Objective_FullRoundClockHonorsLastTick(int rounds,int expected)
    {
        var actor = CreateUnit("guard",1,new(0,0),actionSpeed:0);
        var foe = CreateUnit("scout",2,new(5,0),actionSpeed:0);
        var state = ObjectiveBoard([actor,foe],[
            new("hold","守住",1,ObjectiveResult.Win,ObjectiveCheck.Tick,true,
                [new(ObjectiveKind.Rounds,Value:rounds),new(ObjectiveKind.Alive,"character:guard")])]);
        var engine = new BattleEngine();
        engine.StartBattle(state);
        engine.AdvanceUntilNextAction(state,expected-1);
        Assert.Equal(expected-1,state.Tick);
        Assert.Null(state.Decision);
        engine.AdvanceUntilNextAction(state);
        Assert.Equal(expected,state.Tick);
        Assert.Equal("hold",state.Decision!.RuleId);
        Assert.Equal(0,state.ActionSerial);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Objective_EliminationWaitsForSameBatchReinforcementsOnly(bool immediate)
    {
        var actor = StageCaster([Direct(100)]);
        var target = LifeTarget(50,0);
        var aid = new FieldReinforcement(target.Character.Definition,2,0,[new(1,1)]);
        var rule = immediate ? new FieldEvent("call",FieldTrigger.Defeated,"character:victim",0,1,null,null,[aid]) :
            new FieldEvent("call",FieldTrigger.Tick,null,1,1,null,null,[aid]);
        var field = new BattleFieldRules("watch",[],new Dictionary<string,IReadOnlyList<FieldModifier>>{["watch"]=[]},[rule]);
        var state = ObjectiveBoard([actor,target],[
            new("later","超时",0,ObjectiveResult.Timeout,ObjectiveCheck.Tick,true,[new(ObjectiveKind.Ticks,Value:7)])],field);
        var engine = new BattleEngine();
        engine.StartBattle(state);
        StrikeStages(engine,state,actor,target);
        Assert.Equal(immediate ? 3 : 2,state.Units.Count);
        if (immediate)
        {
            Assert.Null(state.Decision);
            Assert.True(state.GetUnitAt(new(1,1))!.IsReinforcement);
        }
        else
        {
            Assert.Equal(BattleEndCause.Elimination,state.Decision!.Cause);
            Assert.Equal(1,state.Decision.Outcome.WinningTeam);
            Assert.False(engine.AdvanceUntilNextAction(state).Success);
            Assert.Equal(0,state.Tick);
        }
    }
}
