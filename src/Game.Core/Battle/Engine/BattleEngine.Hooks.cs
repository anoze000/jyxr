using Game.Core.Definitions;
using Game.Core.Affix;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    internal int ApplyDirectHpRecovery(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        int amount)
    {
        var actual = _recoveryResolver.Apply(state, source, target, BattleRecoveryKind.Hp, amount).ActualAmount;
        AddMessage(state, new BattleFact(BattleFactKind.Healed, target.Id, detail: BattleFact.FormatAmount(actual)));
        return actual;
    }

    internal bool ApplyBuffByEffect(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BuffDefinition buff,
        int level,
        int duration,
        HookTiming? timing = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(buff);
        ArgumentOutOfRangeException.ThrowIfNegative(level);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(duration);

        return _battleBuffResolver.Apply(
            state,
            source,
            target,
            buff,
            level,
            duration,
            timing);
    }

    internal BattleHookContext TriggerHooks(
        BattleState state,
        HookTiming timing,
        BattleUnit unit,
        Action<BattleHookContext>? configure = null,
        BattleHookExecutionMode executionMode = BattleHookExecutionMode.Execute,
        bool recordEvents = true,
        Func<HookAffix, bool>? hookFilter = null,
        HookWindow? window = null)
        => _hookRunner.Run(state, timing, unit, configure, executionMode, recordEvents, hookFilter, window);

    private int ResolveSkillMpCostPreview(BattleState state, BattleUnit unit, SkillInstance skill) =>
        ResolveSkillMpCost(state, unit, skill, BattleHookExecutionMode.Preview);

    private int ResolveSkillMpCostExecute(BattleState state, BattleUnit unit, SkillInstance skill) =>
        ResolveSkillMpCost(state, unit, skill, BattleHookExecutionMode.Execute);

    private int ResolveSkillMpCost(
        BattleState state,
        BattleUnit unit,
        SkillInstance skill,
        BattleHookExecutionMode executionMode)
    {
        var budget = SkillBudget.For(skill);
        var initial = budget?.PowerCost?.Calculate(skill) ?? skill.MpCost;
        var context = TriggerHooks(
            state,
            HookTiming.BeforeSkillCost,
            unit,
            hookContext =>
            {
                hookContext.Skill = skill;
                hookContext.MpCost = initial;
            },
            executionMode,
            recordEvents: false);
        var cost = Math.Max(0, context.MpCost ?? initial);
        return budget?.Price(skill, initial, cost) ?? cost;
    }

}
