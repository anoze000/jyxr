using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    // Let real commands commit immediately, but hold their presentation or the decision frame.
    private sealed class ControlScene : IBattleFlowContext
    {
        public BattleEngine Engine { get; } = new();
        public BattleState State { get; }
        public BattleUnit Hero { get; }
        public BattleUnit Enemy { get; }
        public BattleUnit? ActingUnit => State.CurrentAction is { } action ? State.GetUnit(action.ActingUnitId) : null;
        public bool IsAutoBattleEnabled { get; private set; }
        public bool IsSurrenderRequested { get; private set; }
        public bool IsActive { get; set; } = true;
        public int PlayerTeam => 1;
        public GameSession? Session { get; init; }
        public IReadOnlyList<InventoryEntry> InventoryEntries => Session?.State.Inventory.Entries ?? [];
        public Func<ControlScene, BattleTurnPlan>? Pick { get; init; }
        public int Moves, Rollbacks, Choices, Casts, Rests, Ends, Items;
        public TaskCompletionSource HoldMove { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource HoldSkill { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource HoldFrame { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<InventoryEntry?> Bag { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool ReplanRest { get; init; }
        public bool FailMove { get; init; }
        public GridPosition Landing { get; } = new(0,0);

        public ControlScene(bool auto = false,bool next = false,bool rollback = true,bool wait = false,
            ControlOverride? force = null, ControlGauge? gauge = null, bool endAfterFirst = true,
            BattleCandidateRules? candidates = null, IReadOnlyList<BattleStrategy>? strategy = null,
            BattleUnit? extraEnemy = null)
        {
            IsAutoBattleEnabled = auto;
            Hero = StageCaster([Direct(10)]);
            Enemy = LifeTarget(80,0);
            var control = new BattleControl(next,rollback,wait,force == null ? [] : [force],gauge);
            var goals = new BattleObjectives([new("finish","finish",0,ObjectiveResult.Win,ObjectiveCheck.ActionEnd,
                true,[new(ObjectiveKind.Actions,Value:1)])],SurrenderPolicy.Lose);
            var p = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
                { Control=control, Objectives=endAfterFirst ? goals : null, Candidates=candidates, Strategy=strategy };
            State = new BattleState(new BattleGrid(7,4),
                extraEnemy == null ? [Hero,Enemy] : [Hero,Enemy,extraEnemy],new()
            {
                Instance=new(Guid.NewGuid(),1,new("pass","escort","map","pass",p)),
                DeployedMemberUnits=new HashSet<string>{Hero.Id}
            });
            Engine.StartBattle(State);
            Assert.True(Engine.BeginAction(State,Hero.Id).Success);
        }

        public Task WaitForDecisionAsync() => HoldFrame.Task;
        public void RenderInteraction(BattleInteractionState interaction) { }
        public void CommitBattleStateToView(BattleInteractionState interaction) { }
        public void BeginActionPresentation(BattleInteractionState interaction) { }
        public void ToggleAutoBattle() => IsAutoBattleEnabled=!IsAutoBattleEnabled;
        public void RequestSurrender() => IsSurrenderRequested=State.TrySurrender();
        public BattleUnit? AdvanceTimelineToNextAction() => throw new InvalidOperationException("Unexpected advance");
        public void AppendTurnLog(BattleUnit unit,bool isAutomated) { }
        public BattleTurnPlan DecideAutomatedTurn(BattleUnit unit)
        {
            Choices++;
            if (Choices > 2) throw new InvalidOperationException("Duplicate control");
            if (Pick != null) return Pick(this);
            return new(unit.Id, State.CurrentAction!.HasMoved || Rollbacks != 0 ? unit.Position : Landing,
                ReplanRest && Choices > 1 ? BattleMainActionPlan.Rest() :
                    BattleMainActionPlan.CastSkill("echo",Enemy.Position));
        }
        public async Task<bool> ExecuteMoveAsync(BattleUnit unit,GridPosition cell)
        {
            Moves++;
            var ok = !FailMove && Engine.MoveTo(State,unit.Id,cell).Success;
            await HoldMove.Task;
            return ok;
        }
        public async Task<bool> ExecuteSkillAsync(BattleUnit unit,SkillInstance skill,GridPosition cell)
        {
            Casts++;
            var cast = Engine.CastSkill(State,unit.Id,skill,cell);
            await HoldSkill.Task;
            return cast.Success;
        }
        public bool ExecuteItem(BattleUnit unit,InventoryEntry entry,BattleItemPlan plan)
        {
            Items++;
            return Session?.ItemUseService.UseInBattle(Engine,State,entry,plan).Success == true;
        }
        public void ShowCommandFailure(BattleCommandFailure failure) => throw new InvalidOperationException();
        public Task<bool> ExecuteRestAsync(BattleUnit unit)
        {
            Rests++;
            return Task.FromResult(Engine.Rest(State,unit.Id).Success);
        }
        public bool ExecuteEndAction(BattleUnit unit) => Engine.EndAction(State,unit.Id).Success;
        public Task<bool> RollbackMoveAsync(BattleUnit unit)
        {
            Rollbacks++;
            return Task.FromResult(BattleEngine.RollbackMove(State,unit.Id).Success);
        }
        public SkillInstance? ResolveDefaultSkill(BattleUnit unit) => unit.Character.ExternalSkills.FirstOrDefault();
        public SkillInstance? ResolveSkill(BattleUnit unit,string? skillId) => ResolveDefaultSkill(unit);
        public Task<InventoryEntry?> ShowItemPanelAsync() => Bag.Task;
        public void ShowStatusPanel() { }
        public bool TryGetBattleResult(out bool isWin)
        {
            isWin = State.Decision?.Outcome.WinningTeam == PlayerTeam;
            return State.Decision != null;
        }
        public Task CompleteBattleAsync(bool isWin) { Ends++; return Task.CompletedTask; }
    }

    [Theory]
    [InlineData(0,false,0)]
    [InlineData(1,true,1)]
    [InlineData(1,false,0)]
    [InlineData(2,true,0)]
    [InlineData(3,true,1)]
    public async Task Control_ManualMoveRechecksLatestChoiceAtArrival(int toggles,bool rollback,int returns)
    {
        var scene = new ControlScene(rollback:rollback);
        scene.HoldSkill.SetResult();
        var flow = new BattleFlowStateMachine(scene);
        var action = scene.State.CurrentAction!;
        await flow.StartAsync();
        var move = flow.DispatchAsync(new BattleUiIntent.ActivateCell(scene.Landing));
        Assert.Equal(1,scene.Moves);
        for (int i=0;i<toggles;i++) await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        Assert.Equal(0,scene.Choices);
        scene.HoldMove.SetResult();
        await move.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(returns,scene.Rollbacks);
        Assert.Equal(1,scene.Moves);
        Assert.Equal(returns == 1 ? action.StartPosition : scene.Landing,scene.Hero.Position);
        if (returns == 1) Assert.Equal(action.StartFacing,scene.Hero.Facing);
        Assert.Equal(toggles%2,scene.Choices);
        Assert.Equal(toggles%2,scene.Casts);
        Assert.Equal(40-3*(toggles%2),scene.Hero.Mp);
        Assert.Equal(toggles%2,scene.Ends);
        if (toggles%2 == 0)
        {
            Assert.Same(action,scene.State.CurrentAction);
            Assert.IsType<SelectingSkillTargetState>(flow.Current);
        }
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    public async Task Control_AutoMoveCannotCastStaleChoiceAfterCancellation(bool fail,bool delegateAgain)
    {
        var scene = new ControlScene(auto:true) { ReplanRest=true, FailMove=fail };
        scene.HoldSkill.SetResult();
        var flow = new BattleFlowStateMachine(scene);
        var start = flow.StartAsync();
        Assert.Equal(1,scene.Moves);
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        if (delegateAgain) await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        scene.HoldMove.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(1,scene.Moves);
        Assert.Equal(0,scene.Casts);
        Assert.Equal(80,scene.Enemy.Hp);
        Assert.Equal(delegateAgain ? 2 : 1,scene.Choices);
        Assert.Equal(delegateAgain ? 1 : 0,scene.Rests);
        if (!delegateAgain) Assert.IsAssignableFrom<InteractiveBattleFlowState>(flow.Current);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_NextActionDefersAChangedPreference(bool auto)
    {
        var scene = new ControlScene(auto:auto,next:true);
        var flow = new BattleFlowStateMachine(scene);
        scene.HoldSkill.SetResult();
        var start = flow.StartAsync();
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        Assert.Equal(!auto,scene.IsAutoBattleEnabled);
        Assert.Equal(!auto,flow.IsManual(scene.Hero));
        scene.HoldMove.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(auto ? 1 : 0,scene.Casts);
        Assert.Equal(auto ? 1 : 0,scene.Ends);
    }

    [Theory]
    [InlineData("manual",false)]
    [InlineData("close",false)]
    [InlineData("dispose",false)]
    [InlineData("surrender",true)]
    public async Task Control_LateDecisionChecksRequestAndOwner(string mode,bool ended)
    {
        var scene = new ControlScene(auto:true,wait:true);
        var flow = new BattleFlowStateMachine(scene);
        var start = flow.StartAsync();
        Assert.Equal(0,scene.Choices);
        switch (mode)
        {
            case "manual": await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle()); break;
            case "close": flow.Close(); break;
            case "dispose": scene.State.CloseStage(); break;
            case "surrender": await flow.DispatchAsync(new BattleUiIntent.Surrender()); break;
        }
        scene.HoldFrame.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((0,0,0),(scene.Choices,scene.Moves,scene.Casts));
        Assert.Equal(ended ? 1 : 0,scene.Ends);
        if (mode == "manual") Assert.IsType<SelectingMoveState>(flow.Current);
    }

    [Fact]
    public async Task Control_LateBagSelectionCannotSpendAfterControlChanges()
    {
        var scene = new ControlScene();
        var flow = new BattleFlowStateMachine(scene);
        var origin = new SelectingMoveState();
        var pending = flow.StartAsync(new SelectingItemState(origin));
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        scene.Bag.SetResult(new StackInventoryEntry(1,new NormalItemDefinition
            { Id="item",Name="item",ConsumeOnUse=true },1));
        await pending;
        Assert.Same(origin,flow.Current);
        Assert.Equal((0,0,0),(scene.Items,scene.Casts,scene.Choices));
    }

    [Fact]
    public async Task Control_CommittedCastConsumesOnlyOnceAcrossLateIntents()
    {
        var scene = new ControlScene(auto:true);
        var flow = new BattleFlowStateMachine(scene);
        scene.HoldMove.SetResult();
        var start = flow.StartAsync();
        Assert.Equal((1,37,70),(scene.Casts,scene.Hero.Mp,scene.Enemy.Hp));
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        await flow.DispatchAsync(new BattleUiIntent.EndAction());
        await flow.DispatchAsync(new BattleUiIntent.Surrender());
        Assert.Equal(0,scene.Ends);
        scene.HoldSkill.SetResult();
        await start;
        Assert.Equal((1,1,1,0),(scene.Ends,scene.Casts,scene.Moves,scene.Rests));
        Assert.Equal((37,70),(scene.Hero.Mp,scene.Enemy.Hp));
    }

    [Theory]
    [InlineData(true,false)]
    [InlineData(false,true)]
    public async Task Control_MemberOverrideTakesPrecedenceOverPlayerPreference(bool auto,bool forced)
    {
        var scene = new ControlScene(auto,force:new("member:actor",forced,null,null));
        scene.HoldMove.SetResult();
        scene.HoldSkill.SetResult();
        var flow = new BattleFlowStateMachine(scene);
        Assert.Equal(BattleDriver.Computer,scene.State.ResolveDriver(scene.Enemy,false));
        await flow.StartAsync();
        Assert.Equal(forced ? 1 : 0,scene.Casts);
        if (!forced) Assert.IsType<SelectingMoveState>(flow.Current);
        Assert.Equal(auto,scene.IsAutoBattleEnabled);
    }

    [Fact]
    public async Task Control_ChangingActorDuringDelayedDecisionCannotApplyOldPlan()
    {
        var scene = new ControlScene(auto:true,wait:true,endAfterFirst:false);
        var flow = new BattleFlowStateMachine(scene);
        var start = flow.StartAsync();
        Assert.True(scene.Engine.EndAction(scene.State,scene.Hero.Id).Success);
        scene.Enemy.ActionGauge=100;
        Assert.True(scene.State.TryChangeTeam(scene.Enemy.Id,1));
        Assert.True(scene.Engine.BeginAction(scene.State,scene.Enemy.Id).Success);
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        scene.HoldFrame.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(scene.Enemy,scene.ActingUnit);
        Assert.IsType<SelectingMoveState>(flow.Current);
        Assert.Equal((0,0,0),(scene.Moves,scene.Choices,scene.Casts));
    }

    [Fact]
    public async Task Control_StaleTargetAtLandingDoesNotReceiveOldSkill()
    {
        var scene = new ControlScene(auto:true) { ReplanRest=true };
        var flow = new BattleFlowStateMachine(scene);
        var start = flow.StartAsync();
        Assert.Equal(1,scene.Moves);
        Assert.True(scene.State.TryChangeTeam(scene.Enemy.Id,1));
        scene.HoldMove.SetResult();
        scene.HoldSkill.SetResult();
        await start.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal((1,2,0,1),(scene.Moves,scene.Choices,scene.Casts,scene.Rests));
    }

    [Fact]
    public async Task Control_BagTargetTakeoverRollsBackFacingAndDoesNotUseItem()
    {
        var scene = new ControlScene(auto:true);
        var action = scene.State.CurrentAction!;
        Assert.True(scene.Engine.MoveTo(scene.State,scene.Hero.Id,scene.Landing).Success);
        var flow = new BattleFlowStateMachine(scene);
        var item = new StackInventoryEntry(1,new NormalItemDefinition
            { Id="item",Name="item",ConsumeOnUse=true },1);
        scene.HoldSkill.SetResult();
        await flow.StartAsync(new SelectingItemTargetState(item,new SelectingMoveState()));
        Assert.Equal((1,0,1,1),(scene.Rollbacks,scene.Items,scene.Choices,scene.Casts));
        Assert.Equal(action.StartPosition,scene.Hero.Position);
        Assert.Equal(action.StartFacing,scene.Hero.Facing);
    }

    [Fact]
    public async Task Control_SettingChangedDuringCastAppliesToNextActorOnly()
    {
        var scene = new ControlScene(endAfterFirst:false);
        var flow = new BattleFlowStateMachine(scene);
        scene.HoldMove.SetResult();
        await flow.StartAsync();
        await flow.DispatchAsync(new BattleUiIntent.SelectSkill(scene.Hero.Character.ExternalSkills.Single()));
        var cast = flow.DispatchAsync(new BattleUiIntent.ActivateCell(scene.Enemy.Position));
        Assert.Equal((1,37),(scene.Casts,scene.Hero.Mp));
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        await flow.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());
        scene.Hero.ActionGauge = 100;
        Assert.True(scene.Engine.BeginAction(scene.State,scene.Hero.Id).Success);
        scene.HoldSkill.SetResult();
        await cast.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.IsType<SelectingMoveState>(flow.Current);
        Assert.Equal((1,0,0,37),(scene.Casts,scene.Moves,scene.Choices,scene.Hero.Mp));
    }

    [Theory]
    [InlineData(false,true,false,180,80)]
    [InlineData(true,true,false,180,100)]
    [InlineData(false,true,false,260,100)]
    [InlineData(false,false,false,180,0)]
    [InlineData(true,true,true,180,0)]
    public void Control_GaugeDependsOnLiveStatusAndExclusions(bool ready,bool buff,bool blocked,int start,int left)
    {
        var scene = new ControlScene(gauge:new("team:1","keep",new HashSet<string>{"seal"},ready));
        var hero = scene.Hero;
        hero.ActionGauge=start;
        if (buff) hero.TryApplyBuff(new(MistStatus(new(),id:"keep"),1,2,hero.Id,0));
        if (blocked) hero.TryApplyBuff(new(MistStatus(new(),id:"seal"),1,2,hero.Id,0));
        Assert.True(scene.Engine.EndAction(scene.State,hero.Id).Success);
        Assert.Equal(left,hero.ActionGauge);
    }
}

public sealed partial class ModSystemTests
{
    private const string ControlSettings = """
        {"handoff":"selection","onTakeover":"stay","waitFrame":true,
         "overrides":[{"target":"member:a","owner":"auto","buff":"burning"},
                      {"target":"team:1","owner":"manual"}],
         "gauge":{"target":"all","mode":"carry","buff":"guarded","unless":["burning"]}}
        """;

    private static ModContentInput EscortPack(string rules = ControlSettings) =>
        EncounterPack(SimplePools,settings:"\"deployment\":{},\"control\":"+rules+",")
            with { EnableControl = true };

    [Fact]
    public void Control_InheritedPolicyUsesStatusBeforeTeamDefaultAndRetires()
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase,EscortPack()]);
        var game = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game);
        var caps = new ModLoadout(game with { Manifest = game.Manifest with
            { Capabilities = [new("battle.modes","1.5")] } }, []).Capabilities;
        var session = new GameSession(new GameState(),repo,capabilities:caps);
        session.PartyService.Join("a","ally_warrior");
        using var run = session.BattleService.BeginChallenge("raid");
        using var stage = run.OpenStage();
        var field = session.BattleService.BuildBattleState(StageRequest(stage));
        var engine = new BattleEngine();
        engine.StartBattle(field);
        var actor = field.Units[0];
        Assert.True(field.Control!.WaitFrame);
        Assert.False(field.Control.Rollback);
        Assert.Equal(BattleDriver.ForcedManual,field.ResolveDriver(actor,true));
        actor.TryApplyBuff(new(repo.GetBuff("burning"),1,2,actor.Id,0));
        Assert.Equal(BattleDriver.ForcedAuto,field.ResolveDriver(actor,false));
        Assert.True(field.TryChangeTeam(actor.Id,2));
        Assert.Equal(BattleDriver.Computer,field.ResolveDriver(actor,false));
        stage.Dispose();
        Assert.False(field.AcceptsCommands);
        Assert.False(engine.AdvanceUntilNextAction(field).Success);
    }

    [Theory]
    [InlineData("selection","always")]
    [InlineData("stay","repeat")]
    [InlineData("team:1","team:3")]
    [InlineData("member:a","member:")]
    [InlineData("member:a","character:missing")]
    [InlineData("manual","forbidden")]
    [InlineData("burning","missing")]
    [InlineData("carry","raise")]
    [InlineData("guarded","burning")]
    [InlineData("\"owner\":\"auto\"","\"owner\":\"auto\",\"phase\":\"absent\"")]
    public void Control_InvalidSettingCannotReachBattle(string from,string to)
    {
        var bad = EscortPack(ControlSettings.Replace(from,to));
        Assert.Throws<ContentLoadException>(()=>new JsonContentLoader().LoadFromMods([TableBase,bad]));
    }

    [Theory]
    [InlineData("1.4",false,false)]
    [InlineData("1.5",true,false)]
    [InlineData("1.5",false,true)]
    public void Control_RequiresExplicitCapability(string version,bool optional,bool supported)
    {
        var m = CreateContext(CreateTempProjectDataRoot(),"yard",ModType.Game).Manifest with
            { Capabilities = [new("battle.modes",version,optional)] };
        Assert.Equal(supported,ModCapabilities.RequestsControl(m));
    }

    [Fact]
    public void Control_WriterAndStoryCallerEachNeedPermission()
    {
        var bad = EscortPack() with { EnableControl = false };
        Assert.Contains("1.5",Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,bad])).Message);
        var dir=CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader=new ModContentInput("other",dir,false)
            { EnableBattleModes=true,EnableDeployment=true,EnableEncounter=true,EnableStoryFlow=true };
        Assert.Contains("1.5",Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,EscortPack(),reader])).Message);
    }
}
