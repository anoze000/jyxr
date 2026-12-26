using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Battle.Talents;

public sealed record IllnessBattleEffectParameters(
    string? ProtectorCharacterId = null,
    string? SkipReason = null) : IBattleEffectParameterReferences
{
    internal CharacterDefinition? Protector { get; private set; }

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        Protector = ProtectorCharacterId is null ? null : content.GetCharacter(ProtectorCharacterId);
    }
}

public sealed class IllnessBattleEffectHandler : CustomBattleEffectHandler<IllnessBattleEffectParameters, IActionStartEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeActionStart };

    public override void Execute(
        IActionStartEffectContext context,
        IllnessBattleEffectParameters parameters)
    {
        var protectorIsPresent = context.State.GetLivingUnits().Any(unit =>
            unit.Team == context.Unit.Team &&
            string.Equals(
                unit.Character.Definition.Id,
                parameters.Protector?.Id,
                StringComparison.Ordinal));
        if (!protectorIsPresent)
        {
            context.SkipCurrentAction(parameters.SkipReason);
        }
    }
}
