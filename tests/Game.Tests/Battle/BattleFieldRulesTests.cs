using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string PeakRules = """
        {"initial":"watch","always":[{"target":"member:a","stats":{"max_hp":30}}],
         "phases":{"watch":[{"target":"team:1","disabledSkills":["basic_attack"]}],
                   "rush":[{"target":"team:2","stats":{"max_mp":9},"disabledSources":["basic_attack"]}],
                   "end":[]},
         "events":[
           {"id":"alarm","when":"belowHp","watch":"boss","value":5000,"limit":2,"to":"rush",
            "reinforcements":[{"template":"enemy_scout","team":2,"positions":[
              {"x":8,"y":1},{"x":4,"y":1},{"x":5,"y":1},{"x":6,"y":1}]}]},
           {"id":"retreat","when":"defeated","watch":"character:enemy_brute","to":"end"}
         ]}
        """;
    private static ModContentInput PeakPack(string rules = PeakRules) =>
        EncounterPack(settings: """
            "deployment":{"excludedPositions":[{"x":4,"y":1}]},"roundScaling":false,"field":
            """ + rules + ",") with { EnableFieldRules = true };

    private static GameSession PeakSession(string rules = PeakRules)
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase, PeakPack(rules)]);
        var game = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game);
        var caps = new ModLoadout(game with { Manifest = game.Manifest with
            { Capabilities = [new("battle.modes","1.3")] } }, []).Capabilities;
        var session = new GameSession(new GameState(), repo, randomService: new EncounterDraws(0,0,1,0,0,1), capabilities: caps);
        session.PartyService.Join("a","ally_warrior");
        return session;
    }

    private static void PeakTurn(BattleEngine engine, BattleState field)
    {
        var actor = field.Units[0];
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, actor.Id).Success);
        Assert.True(engine.EndAction(field, actor.Id).Success);
    }

    [Fact]
    public void Field_BossStrictCrossingsRearmUpToLimitAndReserveCells()
    {
        var s = PeakSession();
        using var run = s.BattleService.BeginChallenge("raid");
        var field = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var boss = field.GetUnitAt(new(9,2))!;
        var actor = field.Units[0];
        var engine = new BattleEngine();
        engine.StartBattle(field);
        var skill = actor.Character.ExternalSkills.Single(x => x.Id == "basic_attack");
        Assert.Equal(BattleSkillAvailabilityStatus.Disabled,engine.EvaluateSkillAvailability(field,actor.Id,skill).Status);
        boss.TakeDamage(boss.Hp - boss.MaxHp / 2);
        PeakTurn(engine,field);
        Assert.Equal("watch",field.FieldPhase);
        boss.TakeDamage(1);
        Assert.False(engine.EndAction(field,actor.Id).Success);
        Assert.Equal(0,field.FieldEventCount("alarm"));
        PeakTurn(engine,field);
        Assert.Equal("rush",field.FieldPhase);
        Assert.Equal(BattleSkillAvailabilityStatus.Available,engine.EvaluateSkillAvailability(field,actor.Id,skill).Status);
        var scout = Assert.Single(field.Units.Where(u => u.IsReinforcement));
        Assert.Equal(new GridPosition(5,1),scout.Position);
        Assert.Equal(scout.Character.GetStat(StatType.MaxMp)+9,scout.MaxMp);
        var attack = Assert.Single(scout.Character.ExternalSkills);
        Assert.Equal(BattleSkillAvailabilityStatus.Disabled,engine.EvaluateSkillAvailability(field,scout.Id,attack).Status);
        scout.ActionGauge = 100;
        Assert.True(engine.BeginAction(field,scout.Id).Success);
        Assert.Equal(BattleCommandFailureReason.SkillDisabled,engine.CastSkill(field,scout.Id,attack,actor.Position).Failure!.Reason);
        Assert.True(engine.EndAction(field,scout.Id).Success);
        Assert.Equal(1, field.FieldEventCount("alarm"));
        for (int pass = 0; pass < 2; pass++)
        {
            boss.RestoreHp(boss.MaxHp);
            PeakTurn(engine,field);
            boss.TakeDamage(boss.Hp-1);
            PeakTurn(engine,field);
        }
        Assert.Equal(2,field.FieldEventCount("alarm"));
        Assert.Equal(5,field.Units.Count);
        var other = field.GetUnitAt(new(6,1))!;
        Assert.NotSame(scout.Character,other.Character);
        Assert.NotEqual(scout.Id,other.Id);
        var guard = field.GetUnitAt(new(8,1))!;
        guard.TakeDamage(guard.Hp);
        PeakTurn(engine,field);
        Assert.Equal("end",field.FieldPhase);
        Assert.Equal(scout.Character.GetStat(StatType.MaxMp),scout.MaxMp);
        Assert.Equal(BattleSkillAvailabilityStatus.Available,engine.EvaluateSkillAvailability(field,scout.Id,attack).Status);
    }

    [Fact]
    public void Field_EntryAndDisposeSeparatePermanentGrowthLimitsAndOtherSeals()
    {
        var s = PeakSession();
        using var run = s.BattleService.BeginChallenge("raid");
        using var stage = run.OpenStage();
        var field = s.BattleService.BuildBattleState(StageRequest(stage));
        var actor = field.Units[0];
        var hp = actor.MaxHp;
        actor.AddDisabledSkill("guard_shout");
        var engine = new BattleEngine();
        engine.StartBattle(field);
        engine.StartBattle(field);
        Assert.Equal(hp+30,actor.MaxHp);
        Assert.Equal(hp,actor.Hp);
        actor.Character.AddBaseStat(StatType.MaxHp,7);
        actor.RestoreHp(1000);
        s.BattleService.ApplyPlayerBattleCarryover(field);
        Assert.Equal(hp+7,actor.Character.CurrentHp);
        stage.Dispose();
        Assert.Null(field.FieldPhase);
        Assert.Equal((hp+7,hp+7),(actor.MaxHp,actor.Hp));
        Assert.Contains("guard_shout",actor.DisabledSkillIds);
        var next = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        engine.StartBattle(next);
        Assert.Equal(hp+37,next.Units[0].MaxHp);
        Assert.Empty(next.Units[0].DisabledSkillIds);
    }

    [Fact]
    public void Field_TickDuringFastForwardRespectsOccupancyCapAndDeclarationOrder()
    {
        var s = PeakSession("""
            {"initial":"one","phases":{"one":[],"two":[],"three":[]},
             "events":[{"id":"garrison","when":"start","to":"two"},
                {"id":"bell","when":"tick","value":2,"limit":2,"reinforcements":[
                  {"team":1,"template":"enemy_scout","positions":[{"x":5,"y":0}]}]},
                {"id":"shift","when":"tick","from":"two","value":2,"to":"three"}]}
            """);
        using var run = s.BattleService.BeginChallenge("siege");
        var field = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var engine = new BattleEngine();
        engine.StartBattle(field);
        Assert.Equal("two",field.FieldPhase);
        Assert.Empty(engine.StartBattle(field).Messages);
        var action = engine.AdvanceUntilNextAction(field,7);
        Assert.Equal(7,field.Tick);
        Assert.Equal("three",field.FieldPhase);
        var messages = action.Messages.OfType<BattleFact>().ToList();
        Assert.Single(messages.Where(f => f.Kind == BattleFactKind.ReinforcementArrived));
        Assert.Single(messages.Where(f => f.Kind == BattleFactKind.ReinforcementBlocked));
        var ally = field.GetUnitAt(new(5,0))!;
        Assert.Equal(ally.ActionSpeed*5,ally.ActionGauge,6);
        Assert.Equal(2,field.FieldEventCount("bell"));
        Assert.Equal(1,field.FieldEventCount("shift"));
    }

    [Fact]
    public void Field_ChangingTeamReplacesOnlyTeamModifiers()
    {
        var s = PeakSession();
        using var run = s.BattleService.BeginChallenge("raid");
        var field = s.BattleService.BuildBattleState(StageRequest(run.OpenStage()));
        var actor = field.Units[0];
        var engine = new BattleEngine();
        engine.StartBattle(field);
        var hp = actor.MaxHp;
        Assert.True(field.TryChangeTeam(actor.Id,2));
        Assert.Equal(hp,actor.MaxHp);
        Assert.Equal(BattleSkillAvailabilityStatus.Available,engine.EvaluateSkillAvailability(field,actor.Id,
            actor.Character.ExternalSkills.Single(x => x.Id == "basic_attack")).Status);
    }

    [Theory]
    [InlineData("5000","0")]
    [InlineData("5000","10001")]
    [InlineData("belowHp","unknown")]
    [InlineData("enemy_scout","missing")]
    [InlineData("character:enemy_brute","character:nobody")]
    [InlineData("member:a","unknown")]
    [InlineData("team:1","team:9")]
    [InlineData("basic_attack","unknown")]
    [InlineData("\"initial\":\"watch\"","\"initial\":\"absent\"")]
    [InlineData("\"to\":\"rush\"","\"to\":\"gone\"")]
    [InlineData("\"team\":2","\"team\":3")]
    [InlineData("\"x\":6","\"x\":5")]
    [InlineData("\"x\":6","\"x\":11")]
    [InlineData("\"limit\":2","\"limit\":0")]
    [InlineData("\"limit\":2","\"limit\":65")]
    [InlineData("retreat","alarm")]
    public void Field_MalformedRulesFailDuringBinding(string from,string to)
    {
        var input = PeakPack(PeakRules.Replace(from,to));
        var failure = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,input]));
        Assert.Contains("camp/field",failure.Message);
    }

    [Fact]
    public void Field_CapabilityRequiredOnDefinitionAndStoryCaller()
    {
        var input = PeakPack() with { EnableFieldRules = false };
        Assert.Contains("1.3",Assert.Throws<ContentLoadException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,input])).Message);
        var dir = CreateSparseAddonDirectory();
        WriteStory(dir,"other.story",CampStory);
        var reader = new ModContentInput("other",dir,false)
            {EnableBattleModes=true,EnableDeployment=true,EnableEncounter=true,EnableStoryFlow=true};
        Assert.Contains("1.3",Assert.Throws<InvalidOperationException>(() =>
            new JsonContentLoader().LoadFromMods([TableBase,PeakPack(),reader])).Message);
    }

    [Theory]
    [InlineData("1.2",false,false)]
    [InlineData("1.3",true,false)]
    [InlineData("1.3",false,true)]
    public void Field_OlderOrOptionalCapabilitiesCannotActivateRules(string version,bool optional,bool enabled)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(), "yard", ModType.Game).Manifest with
        {
            Capabilities = [new("battle.modes",version,optional)]
        };
        Assert.Equal(enabled, ModCapabilities.RequestsFieldRules(manifest));
    }
}

public sealed partial class BattleEngineTests
{
    [Theory]
    [InlineData("guard", 1, "alert", 3)]
    [InlineData("revive", 50, "calm", 2)]
    [InlineData("none", 0, "lost", 2)]
    public void Field_PreviewAndCommitObserveFinalLifeAndForkReinforcementRoster(
        string rescue, int hp, string phase, int roster)
    {
        var actor = StageCaster([Direct(100)]);
        var target = rescue switch
        {
            "guard" => LifeTarget(80, 0, SaveLife(new("protect", "write"))),
            "revive" => LifeTarget(80, 0, new HookAffix
            {
                Timing = HookTiming.AfterDefeat, Effects = [new ReviveEffect(5000)]
            }),
            _ => LifeTarget(80, 0)
        };
        var deployment = new BattleDeployment(null, null, false, new HashSet<string>(), new HashSet<string>(),
            new Dictionary<string,int>(), new HashSet<GridPosition>(), []);
        var watch = "character:" + target.Character.Definition.Id;
        var aid = new FieldReinforcement(target.Character.Definition, 2, 0, [new(2,2), new(3,2)]);
        var rules = new BattleFieldRules("calm", [],
            new Dictionary<string,IReadOnlyList<FieldModifier>> { ["calm"]=[], ["alert"]=[], ["lost"]=[] },
            [new("call",FieldTrigger.BelowHp,watch,5000,1,null,"alert",[aid]),
             new("gone",FieldTrigger.Defeated,watch,0,1,null,"lost",[])]);
        var parameters = new BattleModeParameters(null,null,null,new Dictionary<string,Game.Expressions.ExpressionValue>())
            { Deployment = deployment, Field = rules };
        var state = new BattleState(new BattleGrid(7,6,[new(2,2)]),[actor,target],new()
        {
            EnableGuardRules = true, EnableDefeatRules = true,
            Instance = new(Guid.NewGuid(),1,new("test","test","map","test",parameters))
        });
        var engine = new BattleEngine();
        engine.StartBattle(state);
        var skill = Ready(engine,state);
        var view = engine.PreviewCast(state,actor.Id,skill,target.Position);
        Assert.True(view.Resolved,view.Unavailable);
        Assert.Equal(roster,view.Units.Count);
        Assert.Equal("calm",state.FieldPhase);
        Assert.Equal(0,state.FieldEventCount("call"));
        Assert.Equal(2,state.Units.Count);
        Assert.Equal(80,target.Hp);
        var result = engine.CastSkill(state,actor.Id,skill,target.Position);
        Assert.True(result.Success);
        Assert.Equal((phase,hp,roster),(state.FieldPhase,target.Hp,state.Units.Count));
        Assert.Equal(view.Units.Select(u => u.Id),state.Units.Select(u => u.Id));
        if (roster == 3) Assert.True(state.GetUnitAt(new(3,2))!.IsReinforcement);
        Assert.Equal(rescue == "none" ? 1 : 0,state.FieldEventCount("gone"));
    }
}
