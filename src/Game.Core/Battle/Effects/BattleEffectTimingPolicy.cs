using Game.Core.Affix;

namespace Game.Core.Battle;

public static class BattleEffectTimingPolicy
{
    public static bool SupportsAbility(BattleEffectDefinition effect) =>
        effect is CustomAbilityBattleEffectDefinition { SupportsAbility: true } || IsShared(effect);

    private static bool IsShared(BattleEffectDefinition effect) => effect is
        ApplyBuffBattleEffectDefinition or RemoveBuffBattleEffectDefinition or
        RemoveNegativeBuffsBattleEffectDefinition or RemovePositiveBuffsBattleEffectDefinition or
        AddRageBattleEffectDefinition or SetRageBattleEffectDefinition or
        AddActionGaugeBattleEffectDefinition or SetActionGaugeBattleEffectDefinition or
        AddHpBattleEffectDefinition or AddMpBattleEffectDefinition;

    public static bool Supports(HookTiming timing, BattleEffectDefinition effect)
    {
        ArgumentNullException.ThrowIfNull(effect);
        if (!Enum.IsDefined(timing)) return false;
        return effect switch
        {
            ModifyDamageBattleHookEffectDefinition => timing == HookTiming.BeforeDamageApplied,
            ModifyDamageContextBattleHookEffectDefinition => timing == HookTiming.BeforeDamageCalculation,
            ModifyMpCostBattleHookEffectDefinition => timing == HookTiming.BeforeSkillCost,
            ModifyRecoveryBattleHookEffectDefinition => timing == HookTiming.BeforeRecoveryResolved,
            ModifyLifestealBattleHookEffectDefinition => timing == HookTiming.OnDamageDealt,
            StrengthenContextBuffBattleHookEffectDefinition => timing == HookTiming.BeforeBuffApplied,
            CancelHitBattleHookEffectDefinition or SetHitSuccessBattleHookEffectDefinition =>
                timing == HookTiming.BeforeHitResolved,
            ExtraStrikeBattleHookEffectDefinition => timing == HookTiming.OnHitConfirmed,
            RemoveContextBuffBattleEffectDefinition => timing == HookTiming.AfterBuffRound,
            GrantScopedBattleEffectDefinition => timing == HookTiming.OnBattleStart,
            CustomBattleEffectDefinition custom => custom.SupportsTiming(timing) &&
                (timing != HookTiming.BeforeSkillCost || custom.SupportsPreview),
            // Preview must be pure; a new recovery during recovery resolution recurses.
            _ => IsShared(effect) && timing is not (HookTiming.BeforeSkillCost or HookTiming.BeforeRecoveryResolved),
        };
    }
}
