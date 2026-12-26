using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static HookAffix Chained(HookTiming timing, string key, params BattleEffectDefinition[] effects) =>
        new() { Timing = timing, WindowKey = key, EventRule = new(Chain: new()), Effects = effects };

    private static HookAffix Reaction(HookTiming timing, string key, bool secondary = false) =>
        Chained(timing, key, new ReactionStrikeBattleEffectDefinition(0.5, secondary)) with
        {
            Continuation = new() { CheckOnly = true, Counter = key, Limit = 5 },
        };

    [Theory]
    [InlineData(false, 8, 32, "miss")]
    [InlineData(true, 8, 32, "reentrant")]
    [InlineData(true, 1, 32, "depth")]
    [InlineData(true, 8, 1, "budget")]
    public void CounterChainsKeepOneCastAndStopBeforeAnotherRoll(bool secondary, int depth, int budget, string reason)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var response = Reaction(HookTiming.OnDamageResolved, "reply", secondary) with
        {
            Conditions = [new ChanceBattleHookConditionDefinition(0.95)],
            EventRule = new(Chain: new(depth, budget), Write: Field("battle", "add", 1)),
        };
        var art = TestContentFactory.CreateExternalSkill("circle", powerBase: 10,
            impactType: SkillImpactType.SingleTarget, impactSize: 0, castSize: 3);
        var talent = EventTalent("respond", response);
        var a = CreateUnit("a", 1, new(0,0), maxHp: 50000, talents: [talent],
            stats: new Dictionary<StatType,int> { [StatType.Bili] = 120, [StatType.Quanzhang] = 100 },
            externalSkills: [new InitialExternalSkillEntryDefinition(art, 1)]);
        var b = CreateUnit("b", 2, new(1,0), maxHp: 50000, talents: [talent]);
        var state = new BattleState(new BattleGrid(4,4), [a,b]);
        a.ActionGauge = 100;
        var skill = a.Character.ExternalSkills.Single();
        engine.BeginAction(state, a.Id);
        var result = engine.CastSkill(state, a.Id, skill, b.Position);
        Assert.True(result.Success);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        var cast = Assert.Single(facts, f => f.Kind == BattleFactKind.SkillCast).SkillCast!;
        var hits = facts.Where(f => f.Damage != null).ToArray();
        var reply = reason == "reentrant";
        Assert.Equal(reply ? 3 : 2, hits.Length);
        Assert.Null(hits[0].Chain);
        Assert.Equal(BattleDamageOrigin.Counter, hits[1].Damage!.Origin);
        Assert.Equal(hits[0].Damage!.Amount / 2, hits[1].Damage!.Amount);
        Assert.Equal("b", hits[1].Damage!.SourceUnitId);
        Assert.Null(hits[1].Damage!.SkillId);
        var attempts = Decisions(result.Messages);
        Assert.Equal(reason, attempts[0].HookLabels![0]);
        if (reason != "miss") Assert.Empty(attempts[0].Window!.Draws);
        var first = attempts[^1].Window!;
        var root = first.Chain!;
        Assert.Equal("accepted", attempts[^1].HookLabels![0]);
        Assert.Equal(cast.Source, root.Cast);
        Assert.Equal(skill.SelectionKey, root.Cast!.SelectionKey);
        Assert.Equal("a", root.Cast.Caster);
        Assert.Equal("b", root.Owner);
        Assert.Equal("respond", Assert.IsType<CharacterAffixOrigin>(root.Origin).SourceId);
        Assert.Equal(root.Root, root.Node);
        Assert.Equal(root.Node, hits[1].Chain!.Node);
        Assert.Equal(first.Hit, hits[1].Chain!.ParentHit);
        Assert.Equal(Assert.Single(root.Steps).Scope.Sequence, hits[1].Chain!.Effect);
        Assert.Equal(["a"], first.Branch!.Recipients);
        Assert.Equal(hits[1].Damage!.Amount, first.Branch.Actual);
        if (reply)
        {
            var nested = attempts[1].Window!.Chain!;
            Assert.Equal(root.Root, nested.Root);
            Assert.Equal(root.Node, nested.Parent);
            Assert.Equal(2, nested.Depth);
            Assert.Equal(hits[1].Chain!.Hit, hits[2].Chain!.ParentHit);
            Assert.Equal(hits[1].Damage!.Amount / 2, hits[2].Damage!.Amount);
            Assert.Equal("a", hits[2].Damage!.SourceUnitId);
            Assert.Equal(hits[1].Chain!.Effect, nested.Steps.Single().Scope.ParentSequence);
        }
        Assert.Equal(reply ? 2 : 1, session.ModState.Read("bell:battle").Number);
        Assert.Equal(1, b.GetAbilityUsageCount("hook:success:reply"));
        Assert.Equal(reply ? 1 : 0, a.GetAbilityUsageCount("hook:success:reply"));
        Assert.Null(state.CurrentExecutionScope);
    }

    [Theory]
    [InlineData(1, true)]
    [InlineData(999999, false)]
    public void FollowUpUsesNetDamageAndKeepsBranchAndKillOwnership(int threshold, bool wins)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var self = new SelfBattleUnitSelectorDefinition();
        var follow = Chained(HookTiming.OnHitConfirmed, "follow", new ReactionStrikeBattleEffectDefinition(10000)) with
        {
            Continuation = new()
            {
                Minimum = threshold, Counter = "credit", Limit = 1,
                OnSuccess = [new AddMpBattleEffectDefinition(self, 2), new AddHpBattleEffectDefinition(self, 4)],
                OnMiss = [new AddHpBattleEffectDefinition(self, 1)],
            },
        };
        var owner = Striker(EventTalent("wave", follow,
            CountAt(HookTiming.OnKillConfirmed, "kill", "battle")));
        owner.TakeDamage(10);
        var target = CreateUnit("b", 2, new(1,0), maxHp: 50000);
        var state = new BattleState(new BattleGrid(4,4), [owner,target]);
        engine.BeginAction(state, owner.Id);
        var result = engine.CastSkill(state, owner.Id, owner.Character.ExternalSkills.Single(), target.Position);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        var hits = facts.Where(f => f.Damage != null).ToArray();
        Assert.Equal(2, hits.Length);
        Assert.Equal(BattleDamageOrigin.ExtraStrike, hits[1].Damage!.Origin);
        Assert.Equal("a", hits[1].Damage!.SourceUnitId);
        Assert.Equal("strike", hits[1].Damage!.SkillId);
        Assert.Equal(target.MaxHp, hits.Sum(h => h.Damage!.Amount));
        Assert.Single(facts, f => f.Kind == BattleFactKind.UnitDefeated);
        Assert.Single(facts, f => f.Kind == BattleFactKind.SkillCast);
        var action = Decisions(result.Messages);
        Assert.Equal(["accepted", wins ? "accepted" : "miss"], action.Select(e => e.HookLabels![0]));
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Equal(wins ? 94 : 91, owner.Hp);
        var window = action[1].Window!;
        Assert.Equal(hits[1].Damage!.Amount, window.Branch!.Actual);
        Assert.Equal(wins ? new[] { "main","success","success" } : ["main","miss"],
            window.Chain!.Steps.Select(s => s.Stage));
        Assert.Equal(wins ? 1 : 0, owner.GetAbilityUsageCount("hook:success:credit"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WithdrawalStopsRemainingRecipientsAndDoesNotCommitTheBranch(bool replace)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var self = new SelfBattleUnitSelectorDefinition();
        var hook = Chained(HookTiming.BeforeActionStart,"first",
            new ApplyBuffBattleEffectDefinition(new AllAlliesBattleUnitSelectorDefinition(), "signal", 1, 3)) with
        {
            ExclusiveGroup = "team", Priority = 10,
            EventRule = new(Write: Field("battle","add",1), Chain: new()),
            Continuation = new() { Limit = 1, Counter = "first", OnSuccess = [new AddRageBattleEffectDefinition(self, 4)] },
            FloatText = new BattleFloatTextDefinition { Text = "stale" },
        };
        var marker = new BuffDefinition { Id = "marker", Name = "M", IsDebuff = false, Affixes = [hook] };
        var signal = new BuffDefinition { Id = "signal", Name = "S", IsDebuff = false };
        var change = new HookAffix
        {
            Timing = HookTiming.OnBuffApplied, Conditions = [new ContextBuffIdBattleHookConditionDefinition("signal")],
            Effects = [replace ? new ApplyBuffBattleEffectDefinition(self, "marker", 2, 3)
                : new RemoveBuffBattleEffectDefinition(self,"marker")],
        };
        var fallback = Chained(hook.Timing, "other", new AddRageBattleEffectDefinition(self,1)) with
            { ExclusiveGroup = "team" };
        var a = Striker(EventTalent("pulse", change, fallback));
        var b = CreateUnit("b", 1, new(1,0));
        a.TryApplyBuff(new BattleBuffInstance(marker,1,3,b.Id,1));
        var state = new BattleState(new BattleGrid(4,4), [a,b]);
        var engine = new BattleEngine(buffResolver: id => id == "marker" ? marker : signal,
            ruleWindows: session.ModState.BattleWindows);
        var result = engine.BeginAction(state, a.Id);
        var attempts = Decisions(result.Messages);
        Assert.Equal(["withdrawn","accepted"], attempts.Select(e => e.HookLabels![0]));
        var trace = attempts[0].Window!.Chain!;
        Assert.Equal(b.Id, trace.Provider);
        Assert.Equal(["a"], Assert.Single(trace.Steps).Recipients);
        Assert.True(a.HasBuff("signal"));
        Assert.False(b.HasBuff("signal"));
        Assert.Equal(replace, a.HasBuff("marker"));
        Assert.Empty(result.Messages.OfType<BattleCue>());
        Assert.Equal(1, a.Rage);
        Assert.Equal(0, session.ModState.Read("bell:battle").Number);
        Assert.Equal(0, a.GetAbilityUsageCount("hook:success:first"));
    }

    [Theory]
    [InlineData(1,"depth",0)]
    [InlineData(2,"repeated",1)]
    public void TwoSiblingBuffsShareOneAttemptAndReleaseItNextAction(int depth,string reason,int credits)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var self = new SelfBattleUnitSelectorDefinition();
        var apply = new ApplyBuffBattleEffectDefinition(self,"echo",1,2);
        var trigger = Chained(HookTiming.BeforeActionStart, "send", apply, apply) with
            { EventRule = new(Chain: new(MaxDepth: depth)) };
        var receiver = Chained(HookTiming.OnBuffApplied,"receive",new AddRageBattleEffectDefinition(self,1)) with
        {
            Conditions = [new ChanceBattleHookConditionDefinition(0.5)],
            EventRule = new(Chain: new(), Write: Field("battle","add",1)),
        };
        var owner = Striker(EventTalent("echo", trigger, receiver));
        var state = new BattleState(new BattleGrid(4,4), [owner]);
        var buff = new BuffDefinition { Id = "echo", Name = "Echo", IsDebuff = false };
        var engine = new BattleEngine(random: new FixedRandomService(0.25), buffResolver: _ => buff,
            ruleWindows: session.ModState.BattleWindows);
        long? previous = null;
        for (int turn = 1; turn <= 2; turn++)
        {
            owner.ActionGauge = 100;
            var start = engine.BeginAction(state, owner.Id);
            var events = Decisions(start.Messages);
            Assert.Equal([credits > 0 ? "accepted" : reason,reason,"accepted"], events.Select(e => e.HookLabels![0]));
            Assert.Empty(events[1].Window!.Draws);
            Assert.Equal(credits, events.Sum(e => e.Window!.Draws.Count));
            Assert.Equal(2, events[2].Window!.Chain!.Steps.Count);
            var root = events[2].Window!.Chain!.Root;
            Assert.All(events, e => Assert.Equal(root, e.Window!.Chain!.Root));
            Assert.NotEqual(previous, root);
            previous = root;
            Assert.Equal(turn*credits, owner.Rage);
            Assert.Equal(turn*credits, session.ModState.Read("bell:battle").Number);
            Assert.Null(state.CurrentExecutionScope);
            engine.EndAction(state, owner.Id);
        }
    }

    [Fact]
    public void TheSixtyFifthEffectStopsBeforeRollingAndReturnsToTheRoot()
    {
        var self = new SelfBattleUnitSelectorDefinition();
        var buffs = Enumerable.Range(1, 65).ToDictionary(i => "link" + i,
            i => new BuffDefinition { Id = "link" + i, Name = "Link", IsDebuff = false });
        var hooks = Enumerable.Range(1, 65).Select(i =>
            Chained(i == 1 ? HookTiming.BeforeActionStart : HookTiming.OnBuffApplied,
                "step" + i, new ApplyBuffBattleEffectDefinition(self, "link" + i, 1, 2)) with
            {
                EventRule = new(Chain: new(64,128)),
                Conditions = i == 1 ? [] : [new ContextBuffIdBattleHookConditionDefinition("link" + (i-1)),
                    new ChanceBattleHookConditionDefinition(0.5)],
            }).ToArray();
        var a = Striker(EventTalent("links",hooks));
        var state = new BattleState(new BattleGrid(3,3), [a]);
        var draws = new HookDraws(0.2);
        var engine = new BattleEngine(random: draws,buffResolver: id => buffs[id]);
        var result = engine.BeginAction(state,a.Id);
        Assert.True(result.Success);
        Assert.Equal(64, a.Buffs.Count);
        Assert.False(a.HasBuff("link65"));
        var traces = Decisions(result.Messages);
        Assert.Equal(64, traces.Count(t => t.HookLabels![0] == "accepted"));
        Assert.Contains(traces, t => t.HookLabels![0] == "depth" && t.HookLabels[1] == "step65");
        Assert.Equal(63, draws.Count);
        Assert.Null(state.CurrentExecutionScope);
    }

    [Fact]
    public void WithdrawingDuringAContinuationStopsBeforeCreditAndAllowsTheNextSource()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var self = new SelfBattleUnitSelectorDefinition();
        var hook = Chained(HookTiming.BeforeActionStart, "active", new AddHpBattleEffectDefinition(self,3)) with
        {
            ExclusiveGroup = "one", Priority = 10,
            EventRule = new(Chain:new(), Write:Field("battle","add",1)),
            Continuation = new()
            {
                Counter = "one", Limit = 1,
                OnSuccess = [new RemoveBuffBattleEffectDefinition(self,"permit"), new AddRageBattleEffectDefinition(self,5)],
            }
        };
        var fallback = Chained(hook.Timing, "other", new AddRageBattleEffectDefinition(self,1)) with
            { ExclusiveGroup = "one" };
        var buff = new BuffDefinition { Id = "permit", Name = "Permit", IsDebuff = false, Affixes = [hook] };
        var a = Striker(EventTalent("fallback",fallback));
        a.TakeDamage(10);
        a.TryApplyBuff(new BattleBuffInstance(buff,1,2,a.Id,0));
        var result = EventEngine(session).BeginAction(new BattleState(new BattleGrid(3,3),[a]),a.Id);
        var attempts = Decisions(result.Messages);
        Assert.Equal(["withdrawn","accepted"], attempts.Select(t => t.HookLabels![0]));
        Assert.Equal(["main","success"], attempts[0].Window!.Chain!.Steps.Select(s => s.Stage));
        Assert.Equal(93,a.Hp);
        Assert.Equal(1,a.Rage);
        Assert.Equal(0,a.GetAbilityUsageCount("hook:success:one"));
        Assert.Equal(0,session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void AFailedOwnWriteLeavesTheLastUseAvailableForRetry()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var hook = Chained(HookTiming.BeforeActionStart, "last", new AddRageBattleEffectDefinition(
            new SelfBattleUnitSelectorDefinition(), 1)) with
        {
            EventRule = new(Chain: new(), Write: Field("battle", "add", 1)),
            Continuation = new() { Counter = "last", Limit = 1, CheckOnly = true },
        };
        var a = Striker(EventTalent("retry", hook));
        var state = new BattleState(new BattleGrid(4, 4), [a]);
        var engine = EventEngine(session);
        session.ModState.SetRule("bell:battle", Game.Expressions.ExpressionValue.FromNumber(int.MaxValue));
        Assert.Throws<Game.Expressions.ExpressionEvaluationException>(() => engine.BeginAction(state, a.Id));
        Assert.Equal(1, a.Rage);
        Assert.Equal(0, a.GetAbilityUsageCount("hook:success:last"));
        Assert.Null(state.CurrentExecutionScope);

        session.ModState.SetRule("bell:battle", Game.Expressions.ExpressionValue.FromNumber(0));
        a.ActionGauge = 100;
        var trace = Assert.Single(Decisions(engine.BeginAction(state, a.Id).Messages));
        Assert.Equal("accepted", trace.HookLabels![0]);
        Assert.Null(trace.Window!.Chain!.Parent);
        Assert.Equal(1, a.GetAbilityUsageCount("hook:success:last"));
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Equal(2, a.Rage);
    }

    [Fact]
    public void AFailedChildLeavesNoParentLockOrSuccessOnTheNextCommand()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var marker = new BuffDefinition { Id = "ready", Name = "Ready", IsDebuff = false };
        var applied = new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(),marker.Id,1,2);
        var first = Chained(HookTiming.BeforeActionStart,"open",applied) with
        {
            Continuation = new() { Counter = "commit", Limit = 1, CheckOnly = true },
        };
        var second = Chained(HookTiming.OnBuffApplied,"inner",new AddRageBattleEffectDefinition(
            new SelfBattleUnitSelectorDefinition(),1)) with
        {
            EventRule = new(Chain:new(),Write:Field("battle","add",1)),
        };
        var a = Striker(EventTalent("aura",first,second));
        var state = new BattleState(new BattleGrid(4,4),[a]);
        var engine = new BattleEngine(buffResolver:_ => marker,ruleWindows:session.ModState.BattleWindows);
        session.ModState.SetRule("bell:battle",Game.Expressions.ExpressionValue.FromNumber(int.MaxValue));
        Assert.Throws<Game.Expressions.ExpressionEvaluationException>(() => engine.BeginAction(state,a.Id));
        Assert.Null(state.CurrentExecutionScope);
        Assert.Null(state.CurrentAction);
        Assert.Equal(0,a.GetAbilityUsageCount("hook:success:commit"));
        session.ModState.SetRule("bell:battle",Game.Expressions.ExpressionValue.FromNumber(0));
        a.ActionGauge = 100;
        var trace = Decisions(engine.BeginAction(state,a.Id).Messages);
        Assert.Equal(["accepted","accepted"], trace.Select(t => t.HookLabels![0]));
        Assert.Null(trace[^1].Window!.Chain!.Parent);
        Assert.Equal(1,a.GetAbilityUsageCount("hook:success:commit"));
        Assert.Equal(1,session.ModState.Read("bell:battle").Number);
    }

    [Theory]
    [InlineData("source",2)]
    [InlineData("owner",1)]
    public void EquipmentAndLearnedCopiesKeepSeparateIdentitiesThroughARealCast(string once,int expected)
    {
        var same = Chained(HookTiming.AfterSkillCast,"echo",new AddRageBattleEffectDefinition(
            new SelfBattleUnitSelectorDefinition(),1)) with { EventRule = new(Once:once,Chain:new()) };
        var skill = CreateCustomSpecialSkill("wind","mutual_destruction_sword") with
        {
            Cooldown = 3, Effects = [new AddMpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(),2)],
        };
        var first = TestContentFactory.CreateEquipment("charm") with { Affixes = [same] };
        var second = TestContentFactory.CreateEquipment("coat",EquipmentSlotType.Armor) with { Affixes = [same] };
        var actor = TestContentFactory.CreateCharacterInstance("owner",
            TestContentFactory.CreateCharacterDefinition("hero",equipment:[first,second],specialSkills:[skill]));
        var worn = actor.EquippedItems.Values.ToArray();
        actor.GrantEquippedSkill(worn[0].Id,skill,2);
        actor.GrantEquippedSkill(worn[1].Id,skill,4);
        var choices = actor.GetBattleSpecialSkills();
        var selected = choices.Single(s => s.SourceEquipmentId == worn[0].Id);
        var other = choices.Single(s => s.SourceEquipmentId == worn[1].Id);
        var own = choices.Single(s => s.SourceEquipmentId == null);
        var a = new BattleUnit("a",actor,1,new(0,0)) {ActionGauge=100};
        var b = CreateUnit("b",2,new(1,0));
        var state = new BattleState(new BattleGrid(4,4),[a,b]);
        var engine = new BattleEngine();
        engine.BeginAction(state,a.Id);
        var result = engine.CastSkill(state,a.Id,selected,b.Position);
        Assert.True(result.Success);
        var attempts = Decisions(result.Messages);
        Assert.Equal(2,attempts.Length);
        Assert.Equal(expected,attempts.Count(x => x.HookLabels![0] == "accepted"));
        Assert.Equal(worn.Select(w => w.Id).Order(),attempts.Select(t =>
            Assert.IsType<CharacterAffixOrigin>(t.Window!.Chain!.Origin).SourceId).Order());
        Assert.All(attempts,t =>
        {
            var source = t.Window!.Chain!.Cast!;
            Assert.Equal("a",source.Caster);
            Assert.Equal("owner",source.Character);
            Assert.Equal(selected.SelectionKey,source.SelectionKey);
            Assert.Equal(worn[0].Id,source.Equipment);
            Assert.Null(source.Lender);
        });
        actor.RemoveEquipment(EquipmentSlotType.Armor);
        actor.RebuildSnapshot();
        Assert.False(engine.EvaluateSkillAvailability(state,a.Id,other).IsAvailable);
        Assert.Equal((2,3,0),(selected.Level,selected.CurrentCooldown,own.CurrentCooldown));
        Assert.Same(selected,actor.GetBattleSpecialSkills().Single(s => s.SourceEquipmentId != null));
    }
}

public sealed partial class ModSystemTests
{
    [Fact]
    public async Task BorrowedCastKeepsItsTeacherAcrossThreeChainsAndTrainsOnce()
    {
        var s = LinkSession();
        await s.StoryService.ExecuteAsync("lend");
        var p = s.State.Party;
        var a = p.GetMember("a");
        var b = p.Followers.Single();
        var hook = new HookAffix
        {
            Timing = HookTiming.OnHitConfirmed, WindowKey = "linked", EventRule = new(Chain:new()),
            Effects = [new ReactionStrikeBattleEffectDefinition(0.5)],
            Continuation = new() { CheckOnly = true },
        };
        a.LearnTalent(new TalentDefinition { Id="echo", Name="Echo", Affixes=[hook] });
        a.RebuildSnapshot();
        var u = new BattleUnit("caster",a,1,new(0,1)) {ActionGauge=100};
        var targets = Enumerable.Range(0,3).Select(i =>
        {
            s.PartyService.Join("e"+i,"ally_mage");
            var victim = p.GetMember("e"+i);
            victim.BaseStats[StatType.MaxHp] = 50000;
            victim.RebuildSnapshot();
            return new BattleUnit("e"+i,victim,2,new(2,i));
        }).ToArray();
        var state = new BattleState(new BattleGrid(5,5),[u,..targets]);
        var engine = new BattleEngine();
        var loan = BattleSkillCatalog.CollectSelectableSkills(u).Single(x => x.Id=="circle" && x.Loan!=null);
        var own = a.ExternalSkills.Single(x=>x.Id=="circle");
        engine.BeginAction(state,u.Id);
        int before = u.Mp;
        var result = engine.CastSkill(state,u.Id,loan,new(2,1));
        Assert.True(result.Success);
        var traces = result.Messages.OfType<BattleTrace>().Where(t => t.Window?.Chain != null).ToArray();
        Assert.Equal(3,traces.Length);
        Assert.Equal(3,traces.Select(t => t.Window!.Chain!.Root).Distinct().Count());
        Assert.All(traces,t =>
        {
            var source = t.Window!.Chain!.Cast!;
            Assert.Equal(("caster","a","b"),(source.Caster,source.Character,source.Lender));
            Assert.Equal(loan.SelectionKey, source.SelectionKey);
            Assert.NotEqual(own.SelectionKey, source.SelectionKey);
        });
        Assert.Single(result.Messages.OfType<BattleFact>(),f => f.Kind == BattleFactKind.SkillCast);
        Assert.Equal((before-1,3,0),(u.Mp,loan.CurrentCooldown,own.CurrentCooldown));
        Assert.Equal((25,35,25,0),(b.ExternalSkills.Single(x=>x.Id=="circle").Exp,
            b.InternalSkills.Single().Exp,a.InternalSkills.Single().Exp,own.Exp));
    }

    private static ModContentInput ChainPatch(string chain, string effect, string timing = "OnHitConfirmed") =>
        ConditionalPatch($$$"""
            {"type":"hook","timing":"{{{timing}}}","windowKey":"pulse","eventRule":{{{chain}}},
             "effects":[{{{effect}}}],"continuation":{"checkOnly":true} }
            """) with { EnableWindows=true, EnableBattleEvents=true, EnableEffectChains=true };

    private const string StrikeJson = """{"type":"reaction_strike","factor":0.5}""";

    [Theory]
    [InlineData("1.0",false,false)]
    [InlineData("1.1",false,false)]
    [InlineData("1.2",true,false)]
    [InlineData("1.2",false,true)]
    public void OnlyTheAuthorOfTheChainCanOptIn(string version,bool optional,bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(),"courtyard",ModType.Game);
        var manifest = mod.Manifest with { Capabilities=[new("rules.windows",version,optional)] };
        Assert.Equal(enabled,ModCapabilities.RequestsEffectChains(manifest));
        var input = ChainPatch("""{"chain":{"maxDepth":4,"maxRules":6}}""",StrikeJson)
            with { EnableEffectChains=enabled };
        var primary = TableBase with {EnableWindows=true,EnableBattleEvents=true,EnableEffectChains=true};
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            var error = Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([primary,input]));
            Assert.Contains("rules.windows 1.2",error.Message);
            return;
        }
        var repository = loader.LoadFromMods([primary,input]);
        var hook = Assert.Single(repository.Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.Equal(new BattleChainRule(4,6),hook.EventRule!.Chain);
        Assert.IsType<ReactionStrikeBattleEffectDefinition>(Assert.Single(hook.Effects));
    }

    [Theory]
    [InlineData("{}",StrikeJson,"OnDamageResolved")]
    [InlineData("""{"chain":{"maxDepth":0}}""",StrikeJson,"OnHitConfirmed")]
    [InlineData("""{"chain":{"maxDepth":65}}""",StrikeJson,"OnHitConfirmed")]
    [InlineData("""{"chain":{"maxRules":0}}""",StrikeJson,"OnHitConfirmed")]
    [InlineData("""{"chain":{"maxRules":129}}""",StrikeJson,"OnDamageResolved")]
    [InlineData("""{"chain":{}}""","""{"type":"reaction_strike","factor":0}""","OnHitConfirmed")]
    [InlineData("""{"chain":{}}""",StrikeJson,"BeforeActionStart")]
    [InlineData("""{"chain":{}}""",StrikeJson,"BeforeSkillCost")]
    public void InvalidChainsFailDuringAssembly(string chain,string effect,string timing)
    {
        var input = ChainPatch(chain,effect,timing);
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase,input]));
    }
}
