using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static NormalItemDefinition Mist(bool live = false, bool sight = false)
    {
        var item = new NormalItemDefinition
        {
            Id = "mist", Name = "mist", Type = ItemType.Consumable, ConsumeOnUse = true, Cooldown = 3,
            UseEffects = [new AddHpItemUseEffectDefinition(12)]
        };
        item.BindAccess(new("area", null, true, new(2, SkillImpactType.Plus, 1,
            new(CellOrder.Near, Sight: sight, Live: live), InjuredOnly: true)));
        return item;
    }

    private static BattleUnit Doctor() => CreateUnit("doctor", 1, new(0, 1), talents:
        [new TalentDefinition { Id = "medic", Name = "medic", Affixes = [new TraitAffix(TraitId.CanUseItemOnAlly)] }]);

    [Fact]
    public void AreaCentersAreNotRecipientsAndAnEmptyCenterCanReachBeyondTwoCells()
    {
        var doctor = Doctor();
        var far = CreateUnit("far", 1, new(3, 1), hp: 40);
        var near = CreateUnit("near", 1, new(1, 1), hp: 60);
        var enemy = CreateUnit("enemy", 2, new(2, 2), hp: 15);
        var blocked = CreateUnit("blocked", 1, new(2, 0), hp: 20);
        blocked.AddItemCooldown(4);
        var field = new BattleState(new BattleGrid(5, 4), [far, doctor, enemy, blocked, near]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var item = Mist();
        var plan = BattleItemTargeting.Plan(field, doctor, item, new(2, 1));
        Assert.Equal(["near", "far"], plan.PreviewIds);
        Assert.Contains(far.Position, plan.Cells);
        Assert.DoesNotContain(far.Position, BattleItemTargeting.Centers(field, doctor, item));
        Assert.Null(BattleItemTargeting.Check(field, doctor, far, item));
        Assert.Equal((40, 60, 0), (far.Hp, near.Hp, far.ItemCooldown));
        var result = engine.UsePlannedItem(field, plan);
        Assert.True(result.Success);
        Assert.Equal(plan.PreviewIds, result.Value!.AffectedUnitIds);
        Assert.Equal(plan.Cells, result.Value.ImpactedPositions);
        Assert.Equal((52, 72, 15, 20), (far.Hp, near.Hp, enemy.Hp, blocked.Hp));
        Assert.Equal((3, 3, 4), (far.ItemCooldown, near.ItemCooldown, blocked.ItemCooldown));
        Assert.Single(result.Messages.OfType<BattleFact>(), f => f.Kind == BattleFactKind.ItemUsed);
        Assert.False(engine.UsePlannedItem(field, plan).Success);
        Assert.Equal(52, far.Hp);
    }

    [Theory]
    [InlineData("dead")]
    [InlineData("enemy")]
    [InlineData("full")]
    [InlineData("cooldown")]
    [InlineData("outside")]
    [InlineData("movedActor")]
    [InlineData("stale")]
    public void InvalidatedAreaRecipientDoesNotCommitAction(string cause)
    {
        var doctor = Doctor();
        var ally = CreateUnit("ally", 1, new(3, 1), hp: 30);
        var field = new BattleState(new BattleGrid(6, 4), [doctor, ally, CreateUnit("other", 2, new(5, 3))]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var plan = BattleItemTargeting.Plan(field, doctor, Mist(), new(2, 1));
        Assert.Single(plan.PreviewIds);
        switch (cause)
        {
            case "dead": ally.TakeDamage(99); break;
            case "enemy": Assert.True(field.TryChangeTeam("ally", 2)); break;
            case "full": ally.RestoreHp(100); break;
            case "cooldown": ally.AddItemCooldown(2); break;
            case "outside":
                Assert.True(BattleSpace.Displace(field, doctor, ally, new(1)).Success);
                Assert.Equal(new GridPosition(4, 1), ally.Position);
                break;
            case "movedActor":
                Assert.True(engine.MoveTo(field, doctor.Id, new(0, 0)).Success);
                break;
            case "stale":
                Assert.True(engine.EndAction(field, doctor.Id).Success);
                doctor.ActionGauge = 100;
                Assert.True(engine.BeginAction(field, doctor.Id).Success);
                break;
        }
        var before = (ally.Hp, ally.ItemCooldown);
        var action = field.CurrentAction;
        var rejected = engine.UsePlannedItem(field, plan);
        Assert.False(rejected.Success);
        Assert.Equal(before, (ally.Hp, ally.ItemCooldown));
        Assert.Same(action, field.CurrentAction);
        Assert.DoesNotContain(rejected.Messages.OfType<BattleFact>(), f => f.Kind == BattleFactKind.ItemUsed);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void OnlyLiveModeAdmitsANewlyEligibleUnit(bool live, bool success)
    {
        var doctor = Doctor();
        var ally = CreateUnit("ally", 2, new(3, 1), hp: 30);
        var field = new BattleState(new BattleGrid(6, 4), [doctor, ally, CreateUnit("other", 2, new(5, 3))]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var plan = BattleItemTargeting.Plan(field, doctor, Mist(live), new(2, 1));
        Assert.Empty(plan.PreviewIds);
        Assert.True(field.TryChangeTeam(ally.Id, doctor.Team));
        Assert.Equal(success, engine.UsePlannedItem(field, plan).Success);
        Assert.Equal(success ? 42 : 30, ally.Hp);
    }

    [Fact]
    public void OnlyEligibleCooldownRecipientsContributeToWaitAndBagGate()
    {
        var doctor = Doctor();
        var a = CreateUnit("a", 1, new(3, 1), hp: 30);
        var b = CreateUnit("b", 1, new(2, 0), hp: 40);
        var field = new BattleState(new BattleGrid(5, 4), [doctor, a, b, CreateUnit("enemy", 2, new(2, 2), hp: 5)]);
        var item = Mist();
        var entry = new StackInventoryEntry(1, item, 2);
        doctor.AddItemCooldown(7);
        b.AddItemCooldown(4);
        Assert.NotNull(BattleItemTargeting.CheckAny(field, doctor));
        Assert.Null(BattleItemTargeting.CheckAny(field, doctor, [entry]));
        a.AddItemCooldown(2);
        Assert.Equal(2, BattleItemTargeting.CheckAny(field, doctor, [entry])!.RemainingTurns);
        Assert.Equal(2, BattleItemTargeting.Plan(field, doctor, item, new(2, 1)).Check(field)!.RemainingTurns);
    }

    [Fact]
    public void WallsBlockTheCenterAndTheSpreadIndependently()
    {
        var actor = Doctor();
        var field = new BattleState(new BattleGrid(6, 4, [new(1, 1)]), [actor]);
        Assert.DoesNotContain(new GridPosition(2, 1), BattleItemTargeting.Centers(field, actor, Mist(sight: true)));
        Assert.Contains(new GridPosition(2, 1), BattleItemTargeting.Centers(field, actor, Mist()));
        Assert.False(BattleSpace.Visible(field.Grid, actor.Position, new(1, 2)));
        var plan = BattleItemTargeting.Plan(field, actor, Mist(sight: true), new(0, 1));
        Assert.DoesNotContain(new GridPosition(1, 1), plan.Cells);
        Assert.Contains(new GridPosition(0, 2), plan.Cells);
        Assert.Empty(BattleItemTargeting.Plan(field, actor, Mist(), new(-1, 1)).Cells);
    }

    [Fact]
    public void RollbackCannotOverwriteAnOccupantAndRestoresTheOriginalTraceAfterTheyLeave()
    {
        var doctor = Doctor();
        var ally = CreateUnit("ally", 1, new(1, 1));
        var enemy = CreateUnit("enemy", 2, new(2, 1));
        var field = new BattleState(new BattleGrid(6, 4), [doctor, ally, enemy]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var action = field.CurrentAction!;
        Assert.True(engine.MoveTo(field, doctor.Id, new(0, 2)).Success);
        var remaining = action.RemainingMovePower;
        var trace = action.MovementTrace.ToArray();
        Assert.True(BattleSpace.Displace(field, enemy, ally, new(1)).Success);
        Assert.Same(ally, field.GetUnitAt(action.StartPosition));
        Assert.False(BattleEngine.RollbackMove(field, doctor.Id).Success);
        Assert.Equal(remaining, action.RemainingMovePower);
        Assert.Equal(trace, action.MovementTrace);
        Assert.Equal(new GridPosition(0, 2), doctor.Position);
        Assert.True(BattleSpace.Displace(field, enemy, ally, new(1, Pull: true)).Success);
        Assert.True(BattleEngine.RollbackMove(field, doctor.Id).Success);
        Assert.Same(doctor, field.GetUnitAt(action.StartPosition));
        Assert.Empty(action.MovementTrace);
        Assert.Equal(action.StartFacing, doctor.Facing);
    }

    [Theory]
    [InlineData("removed", 2, 30)]
    [InlineData("moved", 2, 30)]
    [InlineData("single", 1, 42)]
    [InlineData("group", 1, 42)]
    public void PublicBagChargesExactlyOnceForTheOriginalEntry(string mode, int remaining, int hp)
    {
        var doctor = Doctor();
        var ally = CreateUnit("ally", 1, new(3, 1), hp: 30);
        var other = CreateUnit("other", 1, new(2, 2), hp: mode == "group" ? 30 : 100);
        var field = new BattleState(new BattleGrid(6, 4), [doctor, ally, other, CreateUnit("enemy", 2, new(5, 3))]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var item = Mist();
        var session = new GameSession(new GameState(), TestContentFactory.CreateRepository(items: [item]));
        var entry = session.InventoryService.AddItem(item, 2);
        var current = entry;
        var plan = BattleItemTargeting.Plan(field, doctor, item, new(2, 1));
        if (mode == "removed")
        {
            session.InventoryService.RemoveItem(item, 2);
            current = session.InventoryService.AddItem(item, 2);
        }
        if (mode == "moved") Assert.True(BattleSpace.Displace(field, doctor, ally, new(1)).Success);
        var result = session.ItemUseService.UseInBattle(engine, field, entry, plan);
        Assert.Equal(remaining == 1, result.Success);
        Assert.False(session.ItemUseService.UseInBattle(engine, field, entry, plan).Success);
        Assert.Equal(remaining, current.Quantity);
        Assert.Equal(hp, ally.Hp);
        Assert.Equal(mode == "group" ? 42 : 100, other.Hp);
    }

    [Fact]
    public void AiRejectsEmptyAndObscuredOriginsWithoutSimulatingAnyMoveOrPayment()
    {
        var actor = Wave(new(Sight: true, RequireOccupied: true), new(1));
        var enemy = CreateUnit("enemy", 2, new(3, 1));
        var field = new BattleState(new BattleGrid(6, 4, [new(2, 1)]), [actor, enemy]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var generator = new BattleTurnCandidateGenerator(engine);
        Assert.Empty(generator.Generate(field, actor.Id, new(AllowMovement: false, AllowRestCandidates: false)));
        Assert.Equal(new GridPosition(3, 1), enemy.Position);
        Assert.Equal(20, actor.Mp);
        Assert.Empty(actor.AbilityUsageCounts);
    }

    [Theory]
    [InlineData(CollisionRule.Stop, 2)]
    [InlineData(CollisionRule.Return, 4)]
    public void PullNeverCarriesADiagonalTargetFurtherAway(CollisionRule collision, int x)
    {
        var caster = CreateUnit("caster", 1, new(2, 1));
        var enemy = CreateUnit("enemy", 2, new(4, 2));
        var field = new BattleState(new BattleGrid(6, 4), [caster, enemy]);
        var outcome = BattleSpace.Displace(field, caster, enemy, new(4, Pull: true, Collision: collision));
        Assert.Equal(x != 4, outcome.Success);
        Assert.Equal(new GridPosition(x, 2), enemy.Position);
    }

    [Fact]
    public void SnapshotFollowsTheSameAllyAcrossCoveredCellsButDoesNotReplaceThem()
    {
        var doctor = Doctor();
        var ally = CreateUnit("ally", 1, new(2, 1), hp: 30);
        var other = CreateUnit("other", 1, new(2, 3), hp: 20);
        var field = new BattleState(new BattleGrid(6, 4), [doctor, ally, other]);
        var engine = FeeEngine();
        doctor.ActionGauge = 100;
        engine.BeginAction(field, doctor.Id);
        var plan = BattleItemTargeting.Plan(field, doctor, Mist(), new(2, 1));
        Assert.True(BattleSpace.Displace(field, doctor, ally, new(1)).Success);
        Assert.True(BattleSpace.Displace(field, ally, other, new(1, Pull: true)).Success);
        Assert.Contains(other.Position, plan.Cells);
        Assert.True(engine.UsePlannedItem(field, plan).Success);
        Assert.Equal((42, 3, 20, 0), (ally.Hp, ally.ItemCooldown, other.Hp, other.ItemCooldown));
    }

    private static BattleUnit Wave(SpacePolicy policy, Displacement move, int limit = 5)
    {
        var fee = Fee(SkillChargePoint.EachHit, limit);
        var art = TestContentFactory.CreateExternalSkill("flow", mpCost: 3, powerBase: 10,
            impactType: SkillImpactType.Line, impactSize: 3, castSize: 4);
        var actor = CreateUnit("caster", 1, new(0, 1), maxHp: 1000, maxMp: 20,
            stats: new Dictionary<StatType, int> { [StatType.Quanzhang] = 100, [StatType.Bili] = 120 },
            externalSkills: [new InitialExternalSkillEntryDefinition(art, 1)]);
        actor.ActionGauge = 100;
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s => s.Stat),
            Budgets = new Dictionary<string, SkillBudget> { ["flow"] = fee },
            Spaces = new Dictionary<string, SkillSpace> { ["flow"] = new("wave", policy, TargetSide.Enemies, move) }
        });
        return actor;
    }

    [Theory]
    [InlineData(false, false, 2, 1)]
    [InlineData(true, false, 2, 1)]
    [InlineData(true, true, 4, 3)]
    public void MovementIntoLaterCellsDoesNotDuplicateFeesUnlessExplicit(bool live, bool repeat, int x, int hits)
    {
        var actor = Wave(new(Live: live, Repeat: repeat), new(1));
        var enemy = CreateUnit("enemy", 2, new(1, 1), maxHp: 100000);
        var field = new BattleState(new BattleGrid(6, 4), [actor, enemy]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var art = actor.Character.ExternalSkills.Single();
        var cells = BattleSkillTargeting.Impact(field, art, actor.Position, enemy.Position, 3, actor.Facing).ToArray();
        Assert.Equal(20, actor.Mp);
        var result = engine.CastSkill(field, actor.Id, art, enemy.Position);
        Assert.True(result.Success);
        Assert.Equal(cells, result.Value!.ImpactedPositions);
        Assert.Equal([enemy.Id], result.Value.AffectedUnitIds);
        Assert.Equal(new GridPosition(x, 1), enemy.Position);
        Assert.Equal(20 - hits * 3, actor.Mp);
        Assert.Equal(hits, Payments(result.Messages).Count(p => p.Outcome == "charged"));
    }

    [Theory]
    [InlineData("edge", CollisionRule.Stop, 3)]
    [InlineData("wall", CollisionRule.Stop, 2)]
    [InlineData("unit", CollisionRule.Stop, 2)]
    [InlineData("unit", CollisionRule.Return, 1)]
    [InlineData("adjacent", CollisionRule.Stop, 1)]
    [InlineData("edge", CollisionRule.Return, 1)]
    public void DisplacementPreviewsAndFactsRespectTheWholePath(string cause, CollisionRule collision, int x)
    {
        var move = new Displacement(4, Collision: collision);
        var actor = Wave(new(), move);
        var enemy = CreateUnit("enemy", 2, new(1, 1), maxHp: 10000);
        var ally = CreateUnit("ally", 1, cause == "unit" ? new(3, 1) : new(0, 2));
        var grid = new BattleGrid(4, 4, cause switch
        {
            "wall" => [new(3, 1)], "adjacent" => [new(2, 1)], _ => []
        });
        var field = new BattleState(grid, [actor, enemy, ally]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var path = BattleSpace.PreviewMove(field, actor, enemy, move);
        Assert.Equal(x - 1, path.Count);
        Assert.Equal(1, enemy.Position.X);
        var result = engine.CastSkill(field, actor.Id, actor.Character.ExternalSkills.Single(), enemy.Position);
        Assert.Equal(x, enemy.Position.X);
        Assert.Equal(path, result.Messages.OfType<BattleFact>().Where(f => f.Kind == BattleFactKind.Moved)
            .Select(f => f.EffectDestination!.Value));
    }

    [Theory]
    [InlineData(CellOrder.Near, "near")]
    [InlineData(CellOrder.Far, "far")]
    public void CellOrderControlsTheLastAffordableHit(CellOrder order, string first)
    {
        var actor = Wave(new(order), new(1, Pull: true), limit: 1);
        var near = CreateUnit("near", 2, new(1, 1), maxHp: 10000);
        var far = CreateUnit("far", 2, new(3, 1), maxHp: 10000);
        var field = new BattleState(new BattleGrid(6, 4), [actor, far, near]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var result = engine.CastSkill(field, actor.Id, actor.Character.ExternalSkills.Single(), near.Position);
        Assert.Equal([first], result.Value!.AffectedUnitIds);
        Assert.Equal(1, near.Position.X);
        Assert.Equal(first == "far" ? 2 : 3, far.Position.X);
        Assert.Equal(17, actor.Mp);
    }

    [Fact]
    public void OccupiedCenterAndOcclusionAreAppliedBeforeBudgetReservation()
    {
        var actor = Wave(new(Sight: true, RequireOccupied: true), new(1));
        var enemy = CreateUnit("enemy", 2, new(3, 1));
        var field = new BattleState(new BattleGrid(6, 4, [new(2, 1)]), [actor, enemy]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var art = actor.Character.ExternalSkills.Single();
        var centers = BattleSkillTargeting.Centers(field, actor, art, actor.Position, 4).ToArray();
        foreach (var center in new GridPosition[] { new(1, 1), enemy.Position })
        {
            Assert.DoesNotContain(center, centers);
            var result = engine.CastSkill(field, actor.Id, art, center);
            Assert.False(result.Success);
            Assert.Empty(Payments(result.Messages));
        }
        Assert.Equal(20, actor.Mp);
        Assert.Equal(0, art.CurrentCooldown);
    }
}

public sealed partial class ModSystemTests
{
    private const string SpaceBindings = """
        {"items":[{"id":"area","item":"healing_potion","area":{"range":2,"shape":"plus","size":1}}],
         "spaces":[{"id":"wave","skill":"basic_attack","side":"enemies","policy":{"order":"far","sight":true},
                    "move":{"direction":"pull","steps":2,"collision":"return"}}]}
        """;

    [Theory]
    [InlineData("1.2", false, false)]
    [InlineData("1.3", true, false)]
    [InlineData("1.3", false, true)]
    public void SpaceBindingsRequireTheirOwnCapability(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "space", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsBattleSpace(manifest));
        var input = BoundInput(SpaceBindings) with { EnableBattleSpace = enabled };
        var primary = TableBase with { EnableFoundation = true, EnableBattleSpace = true };
        if (!enabled)
        {
            var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([primary, input]));
            Assert.Contains("rules.foundation 1.3", error.Message);
            return;
        }
        var repo = new JsonContentLoader().LoadFromMods([primary, input]);
        Assert.Equal(2, repo.GetItem("healing_potion").Access!.Area!.Range);
        Assert.Equal(CellOrder.Far, repo.GetCharacter("ally_warrior").Rules!.Spaces["basic_attack"].Policy.Order);
    }

    [Fact]
    public void SpaceBindingRejectsCustomAbilitiesWithoutOrdinaryDamageSteps()
    {
        var input = BoundInput(SpaceBindings.Replace("basic_attack", "river")) with { EnableBattleSpace = true };
        WriteFoundationSkills(input);
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
        Assert.Contains("普通外功或招式", error.Message);
    }

    [Theory]
    [InlineData("healing_potion", "iron_blade")]
    [InlineData("enemies", "self")]
    [InlineData("basic_attack", "absent")]
    [InlineData("enemies", "unknown")]
    [InlineData("far", "random")]
    [InlineData("pull", "jump")]
    [InlineData("return", "overwrite")]
    [InlineData("\"steps\":2", "\"steps\":0")]
    [InlineData("\"range\":2", "\"range\":-1")]
    [InlineData("\"size\":1", "\"size\":257")]
    [InlineData("\"sight\":true", "\"repeat\":true")]
    [InlineData("\"size\":1", "\"size\":1,\"policy\":{\"selection\":\"live\",\"repeat\":true}")]
    public void InvalidSpaceBindingsFailAtAssembly(string fragment, string replacement)
    {
        var input = BoundInput(SpaceBindings.Replace(fragment, replacement)) with { EnableBattleSpace = true };
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }
}
