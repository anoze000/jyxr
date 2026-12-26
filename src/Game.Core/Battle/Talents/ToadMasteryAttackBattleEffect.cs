using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record ToadMasteryAttackBattleEffectParameters(
    [property: NotWhiteSpace] string SkillNameFragment,
    [property: NotWhiteSpace] string InternalSkillId,
    [property: NonNegative] double SkillAttackBonus,
    [property: NonNegative] double InternalSkillAttackBonus,
    [property: Probability] double SpeechChance,
    IReadOnlyList<string> SkillSpeechLines,
    IReadOnlyList<string> InternalSkillSpeechLines) : IBattleEffectParameterReferences
{
    internal InternalSkillDefinition InternalSkill { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        InternalSkill = content.GetInternalSkill(InternalSkillId);
    }
}

internal sealed class ToadMasteryAttackBattleEffectHandler
    : CustomBattleEffectHandler<ToadMasteryAttackBattleEffectParameters, IDamageCalculationEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDamageCalculation };

    public override void Execute(
        IDamageCalculationEffectContext context,
        ToadMasteryAttackBattleEffectParameters parameters)
    {
        double attackBonus;
        IReadOnlyList<string> speechLines;
        string field;
        if (context.Skill?.Name.Contains(parameters.SkillNameFragment, StringComparison.Ordinal) == true)
        {
            attackBonus = parameters.SkillAttackBonus;
            speechLines = parameters.SkillSpeechLines;
            field = "skillSpeechLines";
        }
        else if (context.Unit.Character.GetInternalSkills().Any(skill =>
            skill.IsEquipped && string.Equals(
                skill.Definition.Id,
                parameters.InternalSkill.Id,
                StringComparison.Ordinal)))
        {
            attackBonus = parameters.InternalSkillAttackBonus;
            speechLines = parameters.InternalSkillSpeechLines;
            field = "internalSkillSpeechLines";
        }
        else
        {
            return;
        }

        context.DamageCalculation.AddModifier(
            BattleDamageContextField.SourceAttack,
            ModifierOp.Add,
            attackBonus);

        var speech = BattleSpeechRuntime.TryPickLine(
            new BattleSpeechDefinition
            {
                Lines = speechLines,
                Chance = parameters.SpeechChance,
            },
            context.Random, out int index);
        if (speech is not null)
        {
            context.RequestSpeech(context.Unit, speech, $"parameters/{field}/{index}");
        }
    }
}
