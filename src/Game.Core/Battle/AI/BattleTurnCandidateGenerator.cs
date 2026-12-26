using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core.Definitions.Skills;

namespace Game.Core.Battle;

// Diagnostic only: no executable plan or mutable unit escapes through a rejected centre.
public sealed record BattleCenterAssessment(string Skill, GridPosition Landing, GridPosition Center,
    bool Occupied, int? Rank, BattleDecisionScore? Score);

public sealed record BattlePlanningSample(string Unit, int Candidates, string Exit);

public sealed class BattleTurnCandidateGenerator
{
    private readonly BattleEngine _engine;
    private readonly Func<IReadOnlyList<InventoryEntry>>? _inventory;
    private readonly IReadOnlyList<IBattleSkillAiScorer> _skillScorers;

    public BattleTurnCandidateGenerator(
        BattleEngine engine,
        IReadOnlyList<IBattleSkillAiScorer>? skillScorers = null,
        Func<IReadOnlyList<InventoryEntry>>? inventory = null)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _inventory = inventory;
        _skillScorers = skillScorers ?? [new DamageSkillAiScorer(), new SpecialSkillAiScorer()];
    }

    public IEnumerable<BattleTurnCandidate> Generate(
        BattleState state,
        string unitId,
        BattleTurnCandidateGenerationOptions? options = null) =>
        GenerateCore(state, unitId, options, null);

    public IReadOnlyList<BattleCenterAssessment> InspectCenterValues(BattleState state, string unitId,
        BattleTurnCandidateGenerationOptions? options = null)
    {
        var trace = new List<BattleCenterAssessment>();
        foreach (var _ in GenerateCore(state, unitId, options, null, trace)) { }
        return trace.AsReadOnly();
    }

    // Optional preflight before anyone acts. Never publishes the provisional candidates.
    public IReadOnlyList<BattlePlanningSample> Preflight(BattleState state, TimeProvider? time = null)
    {
        if (state.CurrentAction != null || !state.AcceptsCommands) return [];
        time ??= TimeProvider.System;
        var start = time.GetTimestamp();
        var result = new List<BattlePlanningSample>();
        foreach (var actor in state.GetLivingUnits())
        {
            if (state.StrategyFor(actor)?.Search is not { } policy) continue;
            var first = time.GetTimestamp();
            int count = 0;
            string status = policy.Budget(TimeSpan.Zero,time.GetElapsedTime(start,first));
            if (status == "stop") break;
            foreach (var _ in Generate(state,actor.Id))
            {
                count++;
                var now = time.GetTimestamp();
                status = policy.Budget(time.GetElapsedTime(first,now),time.GetElapsedTime(start,now));
                if (status != "continue") break;
            }
            result.Add(new(actor.Id,count,status));
            if (status == "stop") break;
        }
        return result;
    }

    private static double? Quote(BattleQuote q, BattleState state, BattleUnit actor, BattleAiEvaluationContext preview,
        GridPosition landing, GridPosition center)
    {
        var occupant = preview.Occupant(landing, center);
        if (q.Side == "enemy" && (occupant == null || !BattleState.AreEnemies(actor, occupant)) ||
            q.Side == "ally" && occupant?.Team != actor.Team) return 0;
        int? amount = q.Basis switch
        {
            "silver" => state.QuotedSilver,
            "maxHp" => actor.MaxHp,
            "targetHp" => occupant?.Hp,
            "constant" => 1,
            "blockedStep" => Probe(),
            _ => null
        };
        return amount == null ? null : Math.Clamp(Math.Truncate(amount.Value * q.Scale) + q.Offset, -q.Cap, q.Cap);

        int? Probe()
        {
            int dx = center.X - landing.X, dy = center.Y - landing.Y;
            if (dx == 0 && dy == 0) return null;
            for (int step = 1; step <= q.Steps; step++)
            {
                var next = new GridPosition(center.X + dx * step, center.Y + dy * step);
                if (!state.Grid.Contains(next) || preview.Occupant(landing, next) != null) return step;
            }
            return 0;
        }
    }

    internal IEnumerable<BattleTurnCandidate> Recheck(BattleState state, BattleUnit actor, BattleTurnPlan plan) =>
        GenerateCore(state, actor.Id, new(AllowSkillCandidates: plan.MainAction.Kind is
            BattleMainActionKind.CastSkill or BattleMainActionKind.UseItem), plan);

    private IEnumerable<BattleTurnCandidate> GenerateCore(BattleState state, string unitId,
        BattleTurnCandidateGenerationOptions? options, BattleTurnPlan? requested,
        List<BattleCenterAssessment>? trace = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        options ??= BattleTurnCandidateGenerationOptions.Default;
        var unit = state.GetUnit(unitId);
        var rules = state.Candidates;
        var strategy = state.StrategyFor(unit);
        var scores = strategy == null ? null : new BattleStrategyScorer(state, unit, strategy);
        if (rules != null && (!unit.IsAlive || !state.AcceptsCommands ||
            state.CurrentAction is { } current && (current.ActingUnitId != unit.Id || current.HasCommittedMainAction)))
            yield break;
        bool restOnly = rules != null && unit.AiType == BattleAiType.RestOnly;
        bool moved = (rules != null || state.Control != null) &&
            state.CurrentAction is { HasMoved: true } action && action.ActingUnitId == unitId;
        IReadOnlyDictionary<GridPosition, int> reachablePositions =
            options.AllowMovement && rules?.Move != false && !restOnly && !moved &&
            (requested == null || requested.MoveDestination != unit.Position || strategy?.Search?.Positions != null)
            ? BattleEngine.GetReachablePositions(state, unitId)
            : new Dictionary<GridPosition, int> { [unit.Position] = 0 };
        IEnumerable<KeyValuePair<GridPosition,int>> landings = reachablePositions;
        if (strategy?.Search is { Positions: int limit } search && reachablePositions.Count > limit)
        {
            var cells = reachablePositions.Keys.ToArray();
            search.Stream(state.ActionSerial, unit.Position, 0).Shuffle(cells);
            landings = search.Sample(unit.Position,cells).Select(p => KeyValuePair.Create(p,reachablePositions[p]));
        }
        var preparedSkills = options.AllowSkillCandidates && !restOnly &&
            (requested == null || requested.MainAction.Kind == BattleMainActionKind.CastSkill)
            ? PrepareSkills(state, unit, options.SkillFilter,
                requested?.Snapshot?.Skill, strategy?.Rank)
            : [];
        var items = rules is { Items.Count: > 0 } && options.AllowSkillCandidates &&
            BattleCandidatePlanner.CanUseBag(state, unit) && _inventory != null &&
            (requested == null || requested.MainAction.Kind == BattleMainActionKind.UseItem)
            ? _inventory().OfType<StackInventoryEntry>().Where(e => e.Quantity > 0 &&
                (requested == null || e == requested.Snapshot?.Item) && rules.Items.Contains(e.Definition.Id) &&
                BattleItemTargeting.IsBattleItem(e.Definition) && BattleCandidatePlanner.Supports(e.Definition)).ToArray()
            : [];
        var preview = new BattleAiEvaluationContext(state, unit);
        bool found = false;

        foreach (var (destination, moveCost) in landings)
        {
            if (requested != null && requested.MoveDestination != destination) continue;
            var distanceToNearestEnemy = preview.NearestEnemy(destination);
            if (options.AllowSkillCandidates)
            {
                foreach (var preparedSkill in preparedSkills)
                {
                    var skill = preparedSkill.Skill;
                    foreach (var target in BattleSkillTargeting.Centers(state, unit, skill, destination, preparedSkill.CastSize))
                    {
                        if (requested != null && requested.MainAction.TargetPosition != target) continue;
                        var targets = preview.PrimaryTargets(
                            skill, destination, target, preparedSkill.ImpactSize, out var hasEnemy);
                        var allyOnly = strategy?.Search?.AllyLimit != null;
                        if (allyOnly && !targets.Any(t => t != unit && t.Team == unit.Team)) continue;
                        if (!allyOnly && !hasEnemy && !preparedSkill.HasIndependentTargets &&
                            !(rules != null && skill is SpecialSkillInstance && targets.Count > 0))
                        {
                            continue;
                        }

                        var values = scores == null ? null : new BattleTargetValues();
                        var quote = skill is SpecialSkillInstance
                            ? strategy?.Quotes?.FirstOrDefault(q => q.Skill == skill.Id) : null;
                        var evaluation = quote != null ? new BattleSkillAiEvaluation(0,0,0,0,0) :
                            preparedSkill.Scorer.Score(new BattleSkillAiContext(
                            state,
                            unit,
                            skill,
                            destination,
                            target,
                            targets) { Plan = preparedSkill.Plan, Values = values });
                        if (quote == null && skill is SpecialSkillInstance && evaluation.EnemyDamage <= 0 && evaluation.Utility <= 0)
                        {
                            continue;
                        }
                        var turn = new BattleTurnPlan(unit.Id, destination,
                            BattleMainActionPlan.CastSkill(skill.SelectionKey, target));
                        if (rules != null)
                        {
                            var affected = BattleCandidateSnapshot.Recipients(state, unit, destination,
                                target, preparedSkill.Plan, targets);
                            var snapshot = new BattleCandidateSnapshot(state, unit, destination,
                                preview.Occupant(destination, target), affected, skill);
                            if (snapshot.Targets.Count == 0) continue;
                            turn = turn with { Snapshot = snapshot };
                        }
                        var candidate = new BattleTurnCandidate(
                            turn,
                            Score: evaluation.Utility,
                            evaluation.EnemyDamage,
                            evaluation.AllyDamage,
                            evaluation.EnemyKills,
                            evaluation.AllyKills,
                            evaluation.EnemyHitCount,
                            DistanceToNearestEnemy: distanceToNearestEnemy,
                            MoveCost: moveCost);
                        if (scores != null)
                        {
                            var snapshot = turn.Snapshot!;
                            var cell = strategy!.CenterValue;
                            bool useCell = cell != null && cell.Skill == skill.Id &&
                                (cell.Kind == "external" && skill is ExternalSkillInstance ||
                                 cell.Kind == "special" && skill is SpecialSkillInstance);
                            double? price = useCell ? (snapshot.Occupied ? cell!.Occupied : cell!.Empty) : null;
                            if (quote != null)
                            {
                                useCell = true;
                                price = Quote(quote, state, unit, preview, destination, target);
                            }
                            if (!useCell && strategy.Search is { } gate &&
                                (allyOnly || preview.Occupant(destination,target) is { } friend &&
                                    friend.Team == unit.Team && friend != unit))
                            {
                                if (gate.AllyChance < 1 && gate.Stream(state.ActionSerial,target,1).NextDouble() >= gate.AllyChance)
                                    continue;
                                double bonus = 0;
                                foreach (var affectedUnit in targets.Where(t => t != unit))
                                {
                                    if (allyOnly) bonus += affectedUnit.Team == unit.Team ? gate.AllyValue : -gate.EnemyCost;
                                    if (gate.Negative == null || affectedUnit.Team != unit.Team) continue;
                                    for (int index=0; index<gate.Negative.Count; index++)
                                        if (affectedUnit.HasBuff(gate.Negative[index]) &&
                                            gate.Stream(state.ActionSerial,affectedUnit.Position,2+index).NextDouble() < gate.StatusChance)
                                            bonus += gate.StatusValue;
                                }
                                if (allyOnly) price = bonus;
                                else candidate = candidate with { Score = candidate.Score + bonus };
                            }
                            if (!useCell || price.HasValue)
                                candidate = scores.Evaluate(candidate, values, preparedSkill.Rank, preparedSkill.Mp, price);
                            if (useCell)
                            {
                                trace?.Add(new(skill.Id, destination, target, snapshot.Occupied,
                                    preparedSkill.Rank, candidate.Plan.Assessment));
                                if (!price.HasValue) continue;
                            }
                            if (!candidate.Plan.Assessment!.WorthUsing) continue;
                        }
                        found = true;
                        yield return candidate;
                    }
                }
            }

            if (items.Length > 0)
                foreach (var item in BattleCandidatePlanner.ItemsAt(_engine, state, unit, preview, destination,
                    moveCost, distanceToNearestEnemy, items, requested?.MainAction, scores, strategy?.Medicine))
                {
                    found = true;
                    yield return item;
                }

            if (rules == null && options.AllowRestCandidates)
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

        if (rules == null || found || !options.AllowRestCandidates) yield break;
        var fallback = BattleCandidatePlanner.Fallback(state, unit);
        foreach (var (destination, moveCost) in reachablePositions)
        {
            if (rules.Fallback != BattleFallback.MoveRest && destination != unit.Position ||
                requested != null && requested.MoveDestination != destination) continue;
            var turn = fallback with
            {
                MoveDestination = destination,
                Snapshot = new(state, unit, destination, null, [])
            };
            var candidate = new BattleTurnCandidate(turn, 0, 0, 0, 0, 0, 0, preview.NearestEnemy(destination), moveCost);
            yield return scores?.Evaluate(candidate) ?? candidate;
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
        foreach (var skill in unit.Character.GetBattleSpecialSkills())
        {
            if (!skill.IsActive || skill.Definition.Intent != SpecialSkillIntent.Support ||
                !_engine.EvaluateSkillAvailability(state, unit.Id, skill).IsAvailable) continue;

            var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill);
            var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
            var plan = BattleSkillExecutionPlanFactory.Create(skill);
            BattleMainActionPlan? action = null;
            var skillUtility = double.NegativeInfinity;
            foreach (var target in BattleSkillTargeting.Centers(state, unit, skill, destination, castSize))
            {
                var targets = preview.PrimaryTargets(skill, destination, target, impactSize, out _);
                var evaluation = scorer.Score(new BattleSkillAiContext(
                    state, unit, skill, destination, target, targets) { Plan = plan });
                var utility = evaluation.Utility + evaluation.EnemyDamage - evaluation.AllyDamage;
                if (utility < skillUtility || (utility == skillUtility && target != destination)) continue;
                action = BattleMainActionPlan.CastSkill(skill.SelectionKey, target);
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
        Func<SkillInstance, bool>? skillFilter, SkillInstance? requested, BattleSkillRank? rank)
    {
        var preparedSkills = new List<PreparedSkill>();
        var search = state.StrategyFor(unit)?.Search;
        foreach (var skill in BattleSkillCatalog.CollectSelectableSkills(unit))
        {
            if (skillFilter is not null && !skillFilter(skill))
            {
                continue;
            }

            if (requested != null && search == null && !ReferenceEquals(requested, skill)) continue;
            if (state.Candidates is { } rules
                ? !rules.Allows(skill, unit.AiType == BattleAiType.AttackOnly)
                : skill is SpecialSkillInstance specialSkill &&
                    specialSkill.Definition.Intent != SpecialSkillIntent.Offensive)
            {
                continue;
            }

            var availability = _engine.EvaluateSkillAvailability(state, unit.Id, skill);
            if (!availability.IsAvailable)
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
                    .Any(step => step.Effects.Any(e => e is ReviveEffect) ||
                        step.Effects.OfType<ITargetedBattleEffectDefinition>()
                        .Any(effect => effect.Target is not TargetBattleUnitSelectorDefinition)),
                BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill),
                BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill), availability.MpCost,
                BattleStrategyScorer.PreRank(skill, rank)));
        }

        if (search != null)
        {
            if (search.AllyLimit is int count)
                preparedSkills = preparedSkills.Where(row => row.Skill is not SpecialSkillInstance).Take(count).ToList();
            if (search.PreferLevel)
            {
                var ordinary = preparedSkills.Where(row => row.Skill is ExternalSkillInstance skill &&
                    skill.Level < _engine.TrainingLimit(skill)).OrderBy(row => row.Skill.Level - _engine.TrainingLimit(row.Skill)).ToList();
                if (ordinary.Count > 0) preparedSkills = [ordinary[0]];
                else if (preparedSkills.Count > 0)
                    preparedSkills = [preparedSkills[search.Stream(state.ActionSerial, unit.Position, -1).Next(preparedSkills.Count)]];
            }
            preparedSkills = search.Pool(preparedSkills,row => row.Skill is FormSkillInstance,
                row => row.Rank ?? row.Skill.Power).ToList();
        }
        if (rank == null) return preparedSkills;
        // Rank only attacks, preserving the other slots and the original order at equal rank.
        var attacks = preparedSkills.Where(s => s.Rank != null).OrderByDescending(s => s.Rank).ToArray();
        if (attacks.Length == 0) return preparedSkills;
        int threshold = rank.KeepHalf ? Math.Max(1, attacks[0].Rank!.Value / 2) : 0;
        int next = 0;
        var ordered = new List<PreparedSkill>(preparedSkills.Count);
        foreach (var skill in preparedSkills)
        {
            if (skill.Rank == null) ordered.Add(skill);
            else
            {
                var attack = attacks[next++];
                if (attack.Rank >= threshold) ordered.Add(attack);
            }
        }
        return ordered;
    }

    private sealed record PreparedSkill(
        SkillInstance Skill,
        IBattleSkillAiScorer Scorer,
        BattleSkillExecutionPlan Plan,
        bool HasIndependentTargets,
        int CastSize,
        int ImpactSize,
        int Mp,
        int? Rank);
}
