using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core.Definitions.Skills;

namespace Game.Core.Battle;

public sealed class BattleTurnCandidateGenerator
{
    private readonly BattleEngine _engine;
    private readonly IReadOnlyList<IBattleSkillAiScorer> _skillScorers;

    public BattleTurnCandidateGenerator(
        BattleEngine engine,
        IReadOnlyList<IBattleSkillAiScorer>? skillScorers = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _skillScorers = skillScorers ?? [new DamageSkillAiScorer(), new SpecialSkillAiScorer()];
    }

    public IEnumerable<BattleTurnCandidate> Generate(
        BattleState state,
        string unitId,
        BattleTurnCandidateGenerationOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        options ??= BattleTurnCandidateGenerationOptions.Default;
        var unit = state.GetUnit(unitId);
        IReadOnlyDictionary<GridPosition, int> reachablePositions = options.AllowMovement
            ? BattleEngine.GetReachablePositions(state, unitId)
            : new Dictionary<GridPosition, int> { [unit.Position] = 0 };
        var preparedSkills = options.AllowSkillCandidates
            ? PrepareSkills(state, unit, options.SkillFilter)
            : [];
        var preview = new BattleAiEvaluationContext(state, unit);

        foreach (var (destination, moveCost) in reachablePositions)
        {
            var distanceToNearestEnemy = preview.NearestEnemy(destination);
            if (options.AllowSkillCandidates)
            {
                foreach (var preparedSkill in preparedSkills)
                {
                    var skill = preparedSkill.Skill;
                    foreach (var target in BattleSkillTargeting.CastTargets(
                                 destination,
                                 preparedSkill.CastSize,
                                 skill.CanCastAtSelf,
                                 state.Grid))
                    {
                        var targets = preview.PrimaryTargets(
                            skill, destination, target, preparedSkill.ImpactSize, out var hasEnemy);
                        if (!hasEnemy && !preparedSkill.HasIndependentTargets)
                        {
                            continue;
                        }

                        var evaluation = preparedSkill.Scorer.Score(new BattleSkillAiContext(
                            state,
                            unit,
                            skill,
                            destination,
                            target,
                            targets) { Plan = preparedSkill.Plan });
                        if (skill is SpecialSkillInstance && evaluation.EnemyDamage <= 0 && evaluation.Utility <= 0)
                        {
                            continue;
                        }
                        yield return new BattleTurnCandidate(
                            new BattleTurnPlan(unit.Id, destination, BattleMainActionPlan.CastSkill(skill.Id, target)),
                            Score: evaluation.Utility,
                            evaluation.EnemyDamage,
                            evaluation.AllyDamage,
                            evaluation.EnemyKills,
                            evaluation.AllyKills,
                            evaluation.EnemyHitCount,
                            DistanceToNearestEnemy: distanceToNearestEnemy,
                            MoveCost: moveCost);
                    }
                }
            }

            if (options.AllowRestCandidates)
            {
                yield return new BattleTurnCandidate(
                    new BattleTurnPlan(unit.Id, destination, BattleMainActionPlan.Rest()),
                    Score: 0d,
                    EnemyDamage: 0,
                    AllyDamage: 0,
                    EnemyKills: 0,
                    AllyKills: 0,
                    EnemyHitCount: 0,
                    DistanceToNearestEnemy: distanceToNearestEnemy,
                    MoveCost: moveCost);
            }
        }
    }

    public BattleTurnPlan? CreateRandomSupportSpecialSkillPlan(
        BattleState state,
        string unitId,
        GridPosition destination)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        var unit = state.GetUnit(unitId);
        var preview = new BattleAiEvaluationContext(state, unit);
        var best = new List<BattleMainActionPlan>();
        var bestUtility = 0d;
        var scorer = new SpecialSkillAiScorer();
        foreach (var skill in unit.Character.GetSpecialSkills())
        {
            if (!skill.IsActive || skill.Definition.Intent != SpecialSkillIntent.Support ||
                !_engine.EvaluateSkillAvailability(state, unit.Id, skill).IsAvailable) continue;

            var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill);
            var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
            var plan = BattleSkillExecutionPlanFactory.Create(skill);
            BattleMainActionPlan? action = null;
            var skillUtility = double.NegativeInfinity;
            foreach (var target in BattleSkillTargeting.CastTargets(destination, castSize, skill.CanCastAtSelf, state.Grid))
            {
                var targets = preview.PrimaryTargets(skill, destination, target, impactSize, out _);
                var evaluation = scorer.Score(new BattleSkillAiContext(
                    state, unit, skill, destination, target, targets) { Plan = plan });
                var utility = evaluation.Utility + evaluation.EnemyDamage - evaluation.AllyDamage;
                if (utility < skillUtility || (utility == skillUtility && target != destination)) continue;
                action = BattleMainActionPlan.CastSkill(skill.Id, target);
                skillUtility = utility;
            }
            if (action is null || skillUtility < bestUtility ||
                (skillUtility == 0d && plan.Steps.Count > 0)) continue;
            if (skillUtility > bestUtility)
            {
                bestUtility = skillUtility;
                best.Clear();
            }
            best.Add(action);
        }

        return best.Count == 0 ? null :
            new BattleTurnPlan(unit.Id, destination, best[_engine.RandomService.NextInt(0, best.Count)]);
    }

    internal bool ShouldUseSupportSpecialSkill() =>
        _engine.RandomService.NextInt(0, 2) == 0;

    private List<PreparedSkill> PrepareSkills(
        BattleState state,
        BattleUnit unit,
        Func<SkillInstance, bool>? skillFilter)
    {
        var preparedSkills = new List<PreparedSkill>();
        foreach (var skill in BattleSkillCatalog.CollectSelectableSkills(unit))
        {
            if (skillFilter is not null && !skillFilter(skill))
            {
                continue;
            }

            if (skill is SpecialSkillInstance specialSkill &&
                specialSkill.Definition.Intent != SpecialSkillIntent.Offensive)
            {
                continue;
            }

            if (!_engine.EvaluateSkillAvailability(state, unit.Id, skill).IsAvailable)
            {
                continue;
            }

            var scorer = _skillScorers.FirstOrDefault(candidateScorer => candidateScorer.CanScore(skill));
            if (scorer is null)
            {
                continue;
            }

            var plan = BattleSkillExecutionPlanFactory.Create(skill);
            preparedSkills.Add(new PreparedSkill(
                skill,
                scorer,
                plan,
                plan.Steps.OfType<ApplyDefinedSkillEffectsStep>()
                    .Any(step => step.Effects.OfType<ITargetedBattleEffectDefinition>()
                        .Any(effect => effect.Target is not TargetBattleUnitSelectorDefinition)),
                BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill),
                BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill)));
        }

        return preparedSkills;
    }

    private sealed record PreparedSkill(
        SkillInstance Skill,
        IBattleSkillAiScorer Scorer,
        BattleSkillExecutionPlan Plan,
        bool HasIndependentTargets,
        int CastSize,
        int ImpactSize);
}
