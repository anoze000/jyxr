using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record SurviveAtOneHpBattleEffectParameters(
    [property: NotWhiteSpace] string AbilityId,
    [property: Probability] double Chance,
    string? FloatText = null,
    string? Speech = null);

public sealed class SurviveAtOneHpBattleEffectHandler
    : CustomBattleEffectHandler<SurviveAtOneHpBattleEffectParameters, IDefeatPreventionEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDefeated };

    public override void Execute(
        IDefeatPreventionEffectContext context,
        SurviveAtOneHpBattleEffectParameters parameters)
    {
        if (!Probability.RollChance(context.Random, parameters.Chance))
        {
            return;
        }

        Complete(context, parameters.AbilityId, new DefeatRecovery(1), parameters.FloatText, parameters.Speech);
    }

    internal static void Complete(
        IDefeatPreventionEffectContext context,
        string abilityId,
        DefeatRecovery recovery,
        string? floatText,
        string? speech)
    {
        if (!context.TryPreventDefeat(abilityId, recovery))
            return;
        if (!string.IsNullOrWhiteSpace(floatText))
        {
            context.RequestFloatText(context.Unit, floatText, BattleFloatTextStyle.Special);
        }

        if (!string.IsNullOrWhiteSpace(speech))
        {
            context.RequestSpeech(context.Unit, speech);
        }
    }
}

public sealed record QiShieldDefeatPreventionBattleEffectParameters(
    [property: NotWhiteSpace] string AbilityId,
    [property: Probability] double Chance,
    [property: Positive] int MpCostPerDamage,
    string? FloatText = null,
    string? Speech = null);

public sealed class QiShieldDefeatPreventionBattleEffectHandler
    : CustomBattleEffectHandler<QiShieldDefeatPreventionBattleEffectParameters, IDefeatPreventionEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDefeated };

    public override void Execute(
        IDefeatPreventionEffectContext context,
        QiShieldDefeatPreventionBattleEffectParameters parameters)
    {
        var mpCost = (long)context.IncomingDamageAmount * parameters.MpCostPerDamage;
        if (context.Unit.Mp < mpCost || !Probability.RollChance(context.Random, parameters.Chance))
        {
            return;
        }

        SurviveAtOneHpBattleEffectHandler.Complete(
            context,
            parameters.AbilityId,
            new DefeatRecovery(1, MpCost: (int)mpCost),
            parameters.FloatText,
            parameters.Speech);
    }
}

public sealed record EndlessFightingSpiritBattleEffectParameters(
    [property: NotWhiteSpace] string AbilityId,
    [property: NotWhiteSpace] string GuaranteedFirstTalentId,
    [property: Probability] double Chance,
    string? FloatText = null,
    string? Speech = null) : IBattleEffectParameterReferences
{
    internal TalentDefinition GuaranteedFirstTalent { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        GuaranteedFirstTalent = content.GetTalent(GuaranteedFirstTalentId);
    }
}

public sealed class EndlessFightingSpiritBattleEffectHandler
    : CustomBattleEffectHandler<EndlessFightingSpiritBattleEffectParameters, IDefeatPreventionEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDefeated };

    public override void Execute(
        IDefeatPreventionEffectContext context,
        EndlessFightingSpiritBattleEffectParameters parameters)
    {
        var guaranteed = context.GetAbilityUsageCount(parameters.AbilityId) == 0 &&
            context.Unit.Character.HasCandidateTalent(parameters.GuaranteedFirstTalent.Id);
        if (!guaranteed && !Probability.RollChance(context.Random, parameters.Chance))
        {
            return;
        }

        SurviveAtOneHpBattleEffectHandler.Complete(
            context,
            parameters.AbilityId,
            new DefeatRecovery(context.Unit.MaxHp, Mp: context.Unit.MaxMp, Rage: BattleUnit.MaxRage, RecordUsage: true),
            parameters.FloatText,
            parameters.Speech);
    }
}
