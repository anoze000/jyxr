using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Core.Battle;

// Heuristic in damage-equivalent points, positive for the recipient. Never roll RNG in a preview.
internal static class BattleAiUtility
{
    public static double ApplyBuff(BattleUnit target, BuffDefinition buff, double level, double duration, double chance)
    {
        if (target.TryGetBuff(buff.Id) is { } current &&
            (current.Level > level || current.Level == level && current.RemainingTurns >= duration))
            return 0;
        if (buff.IsDebuff)
        {
            if (target.HasBuff(BattleContentIds.HolyWar)) return 0;
            chance *= 1d - Math.Clamp(target.GetStat(StatType.AntiDebuff), 0d, 1d);
        }
        return (buff.IsDebuff ? -1d : 1d) * chance * Math.Max(1d, level) * Math.Min(5d, duration) * 10d;
    }

    public static double SkillBuffsForSource(BattleUnit source, BattleUnit target, IReadOnlyList<SkillBuffDefinition> buffs)
    {
        var total = 0d;
        foreach (var buff in buffs)
        {
            var recipient = BattleSkillBuffChanceResolver.Recipient(buff, source, target);
            var value = ApplyBuff(recipient, buff.Buff, buff.Level, buff.Duration,
                BattleSkillBuffChanceResolver.Resolve(buff, source, target));
            total += recipient.Team == source.Team ? value : -value;
        }
        return total;
    }

    public static double Effect(BattleUnit target, BattleEffectDefinition effect) => effect switch
    {
        ApplyBuffBattleEffectDefinition apply =>
            ApplyBuff(target, apply.Buff, apply.Level, apply.Duration, apply.Chance / 100d),
        RemoveBuffBattleEffectDefinition remove when target.TryGetBuff(remove.BuffId) is { } existing =>
            existing.Definition.IsDebuff ? 50d : -50d,
        RemoveNegativeBuffsBattleEffectDefinition => 50d * target.ActiveBuffs.Count(buff => buff.Definition.IsDebuff),
        RemovePositiveBuffsBattleEffectDefinition => -50d * target.ActiveBuffs.Count(buff => !buff.Definition.IsDebuff),
        AddHpBattleEffectDefinition hp => Math.Min(hp.Value, target.MaxHp - target.Hp),
        AddMpBattleEffectDefinition mp => Math.Min(mp.Value, target.MaxMp - target.Mp),
        AddRageBattleEffectDefinition add => 50d * Math.Min(add.Value, BattleUnit.MaxRage - target.Rage),
        SetRageBattleEffectDefinition set => 50d * (Math.Clamp(set.Value, 0, BattleUnit.MaxRage) - target.Rage),
        AddActionGaugeBattleEffectDefinition add => Math.Max(-target.ActionGauge, add.Value),
        SetActionGaugeBattleEffectDefinition set => set.Value - target.ActionGauge,
        _ => 0d
    };
}
