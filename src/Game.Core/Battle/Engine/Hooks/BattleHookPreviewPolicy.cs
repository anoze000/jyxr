using Game.Core.Affix;

namespace Game.Core.Battle;

public static class BattleHookPreviewPolicy
{
    public static void EnsureSafe(HookAffix hook)
    {
        if (hook.EventRule?.Chain != null) throw Unsupported(hook, "effect chain");
        if (hook.EventRule?.Write != null) throw Unsupported(hook, "state write");
        if (hook.Continuation is not null) throw Unsupported(hook, "continuation");
        if (hook.Speech is not null)
        {
            throw Unsupported(hook, "speech");
        }

        if (hook.FloatText is not null)
        {
            throw Unsupported(hook, "float text");
        }

        if (BattleConditionTree.Leaves(hook.Conditions).Any(static condition => condition is
                ChanceBattleHookConditionDefinition or UnitLevelChanceBattleHookConditionDefinition))
        {
            throw Unsupported(hook, "random chance conditions");
        }

        foreach (var effect in hook.Effects)
        {
            switch (effect)
            {
                case ModifyDamageBattleHookEffectDefinition:
                case ModifyDamageContextBattleHookEffectDefinition:
                case ModifyMpCostBattleHookEffectDefinition:
                case ModifyRecoveryBattleHookEffectDefinition:
                case CustomBattleEffectDefinition { SupportsPreview: true }:
                    break;
                default:
                    throw Unsupported(hook, $"side-effect effect '{effect.GetType().Name}'");
            }
        }
    }

    private static InvalidOperationException Unsupported(HookAffix hook, string feature) =>
        new($"Preview battle hook execution does not support {feature} on timing '{hook.Timing}'.");
}
