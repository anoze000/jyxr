using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record FiveElementsFormationDamageShareParameters(
    [property: NotWhiteSpace] string TalentId,
    [property: NotWhiteSpace] string Speech,
    [property: NonNegative] int Radius = 5,
    [property: Probability] double Chance = 0.5d) : IBattleEffectParameterReferences
{
    internal TalentDefinition Talent { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        Talent = content.GetTalent(TalentId);
    }
}

internal sealed class FiveElementsFormationDamageShareHandler
    : CustomBattleEffectHandler<FiveElementsFormationDamageShareParameters, IDamageApplicationRuntimeContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDamageApplied };

    public override void Execute(
        IDamageApplicationRuntimeContext context,
        FiveElementsFormationDamageShareParameters parameters)
    {
        if (!context.DamageSpec.Allows(BattleDamageResponse.Share) ||
            context.DamageAmount <= 0 || context.Target is null) return;
        var target = context.Target;
        var participants = context.State.GetLivingUnits()
            .Where(unit => unit.Team == target.Team && unit.Id != target.Id)
            .Where(unit => unit.Position.ManhattanDistanceTo(target.Position) <= parameters.Radius)
            .Where(unit => unit.Character.HasCandidateTalent(parameters.Talent.Id))
            .Where(_ => Probability.RollChance(context.Random, parameters.Chance))
            .ToList();
        if (participants.Count == 0) return;

        var share = context.DamageAmount / (participants.Count + 1);
        var targetShare = context.DamageAmount - share * participants.Count;
        foreach (var participant in participants)
        {
            context.ShareDamage(participant, share, parameters.Talent.Id);
            context.RequestSpeech(participant, parameters.Speech);
        }
        context.CapDamage(targetShare);
    }
}
