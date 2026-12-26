using System.Globalization;
using System.Text;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Application.Formatters;

public static class SkillDescriptionFormatter
{
    public static string FormatBbCodeCn(
        SkillInstance skill,
        IContentRepository contentRepository,
        SkillMaxLevelPolicy? skillMaxLevelPolicy = null, DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentNullException.ThrowIfNull(contentRepository);
        skillMaxLevelPolicy ??= new SkillMaxLevelPolicy();

        return skill switch
        {
            ExternalSkillInstance externalSkill => FormatExternalSkillBbCodeCn(
                externalSkill,
                contentRepository,
                skillMaxLevelPolicy.GetMaxLevel(externalSkill), display),
            InternalSkillInstance internalSkill => FormatInternalSkillBbCodeCn(
                internalSkill,
                contentRepository,
                skillMaxLevelPolicy.GetMaxLevel(internalSkill), display),
            FormSkillInstance formSkill => FormatFormSkillBbCodeCn(formSkill, display),
            LegendSkillInstance legendSkill => FormatLegendSkillBbCodeCn(legendSkill, contentRepository, display),
            SpecialSkillInstance specialSkill => FormatSpecialSkillBbCodeCn(specialSkill, display),
            _ => throw new NotSupportedException($"Unsupported skill type '{skill.GetType().Name}'.")
        };
    }

    private static string FormatExternalSkillBbCodeCn(
        ExternalSkillInstance skill,
        IContentRepository contentRepository,
        int maxLevel, DataText display)
    {
        var builder = new StringBuilder();
        AppendDescription(builder, display.Description(skill));
        AppendLine(builder, display.Ui("skill.level", skill.Level, FormatMaxLevel(maxLevel)));
        AppendLine(builder, display.Ui("skill.exp", skill.Exp, skill.LevelUpExp));
        AppendBaseCombatLines(builder, skill, display);
        AppendLine(builder, FormatAffinityBbCodeCn(skill.IsHarmony, skill.Affinity, display));
        AppendBuffLines(builder, skill.Buffs, display);
        AppendPassiveAffixLines(builder, skill.Definition.Affixes, skill.Level, maxLevel, contentRepository, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static string FormatInternalSkillBbCodeCn(
        InternalSkillInstance skill,
        IContentRepository contentRepository,
        int maxLevel, DataText display)
    {
        var builder = new StringBuilder();
        AppendDescription(builder, display.Description(skill));
        AppendLine(builder, display.Ui("skill.level", skill.Level, FormatMaxLevel(maxLevel)));
        AppendLine(builder, display.Ui("skill.exp", skill.Exp, skill.LevelUpExp));
        AppendRedLine(builder, display.Ui("skill.attack", FormatPercent(skill.AttackRatio)));
        AppendGreenLine(builder, display.Ui("skill.defence", FormatPercent(skill.DefenceRatio)));
        AppendYellowLine(builder, display.Ui("skill.critical", FormatPercent(skill.CriticalRatio)));
        AppendCyanLine(builder, display.Ui("skill.yin", skill.Yin));
        AppendYellowLine(builder, display.Ui("skill.yang", skill.Yang));
        AppendPassiveAffixLines(builder, skill.Definition.Affixes, skill.Level, maxLevel, contentRepository, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static string FormatFormSkillBbCodeCn(FormSkillInstance skill, DataText display)
    {
        var builder = new StringBuilder();
        AppendLine(builder, $"{Colorize("white", display.Ui("skill.parent"))} {Colorize("red", display.Name(skill.Parent))}");
        AppendLine(builder, $"{Colorize("white", display.Ui("skill.form_unlock"))} {Colorize("red", skill.Definition.UnlockLevel.ToString(CultureInfo.InvariantCulture))}");

        if (!string.IsNullOrWhiteSpace(display.Description(skill)))
        {
            builder.Append('\n');
            AppendLine(builder, display.Description(skill));
        }

        AppendBaseCombatLines(builder, skill, display);
        AppendBuffLines(builder, skill.Buffs, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static string FormatLegendSkillBbCodeCn(
        LegendSkillInstance skill,
        IContentRepository contentRepository, DataText display = default)
    {
        var builder = new StringBuilder();
        AppendLine(builder, $"{Colorize("white", display.Ui("skill.parent"))} {Colorize("red", display.Name(skill.Parent))}");
        AppendLine(builder, $"{Colorize("white", display.Ui("skill.legend_unlock"))} {Colorize("red", skill.Definition.RequiredLevel.ToString(CultureInfo.InvariantCulture))}");

        if (!string.IsNullOrWhiteSpace(display.Description(skill)))
        {
            builder.Append('\n');
            AppendLine(builder, display.Description(skill));
        }

        AppendRedLine(builder, display.Ui("skill.probability", FormatPercent(skill.Definition.Probability)));
        AppendBaseCombatLines(builder, skill, display);
        AppendLegendConditionLines(builder, skill.Definition.Conditions, contentRepository, display);
        AppendBuffLines(builder, skill.Buffs, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static string FormatSpecialSkillBbCodeCn(SpecialSkillInstance skill, DataText display)
    {
        var builder = new StringBuilder();
        AppendDescription(builder, display.Description(skill));
        AppendBaseCombatLines(builder, skill, display);
        AppendBuffLines(builder, skill.Buffs, display);
        AppendSpecialSkillEffectLines(builder, skill.Definition.Effects, display);
        return builder.ToString().TrimEnd('\n');
    }

    private static void AppendBaseCombatLines(StringBuilder builder, SkillInstance skill, DataText display)
    {
        if (skill.Power > 0)
        {
            AppendRedLine(builder, display.Ui("skill.power", FormatNumber(skill.Power)));
        }

        AppendLine(builder, display.Ui("skill.shape", FormatImpactTypeCn(skill.ImpactType, display)));
        AppendLine(builder, display.Ui("skill.area", SkillTargetingResolver.ResolveImpactSize(skill)));
        AppendLine(builder, display.Ui("skill.range", SkillTargetingResolver.ResolveCastSize(skill)));

        if (skill.MpCost > 0)
        {
            AppendCyanLine(builder, display.Ui("skill.mp", skill.MpCost));
        }

        if (skill.RageCost > 0)
        {
            AppendYellowLine(builder, display.Ui("skill.rage", skill.RageCost));
        }

        if (skill.Cooldown > 0 || skill.CurrentCooldown > 0)
        {
            var color = skill.CurrentCooldown == 0 ? "green" : "red";
            AppendLine(builder, Colorize(color, display.Ui("skill.cd", skill.CurrentCooldown, skill.Cooldown)));
        }
    }

    private static void AppendDescription(StringBuilder builder, string description)
    {
        if (string.IsNullOrWhiteSpace(description))
        {
            return;
        }

        AppendLine(builder, description);
    }

    private static void AppendBuffLines(StringBuilder builder, IReadOnlyList<SkillBuffDefinition> buffs, DataText display)
    {
        foreach (var buff in buffs)
        {
            AppendLine(builder, FormatBuffBbCode(buff, display));
        }
    }

    private static void AppendSpecialSkillEffectLines(
        StringBuilder builder,
        IReadOnlyList<BattleEffectDefinition>? effects, DataText display)
    {
        foreach (var effect in effects ?? [])
        {
            if (effect is CustomBattleEffectDefinition or CustomAbilityBattleEffectDefinition)
            {
                continue;
            }

            AppendLine(builder, effect switch
            {
                RemoveBuffBattleEffectDefinition removeBuff =>
                    FormatTargetedEffectCn(display.Ui("skill.remove", display.Name(removeBuff.Buff)), removeBuff.Target, display),
                RemoveNegativeBuffsBattleEffectDefinition removeNegativeBuffs =>
                    FormatTargetedEffectCn(display.Ui("skill.cleanse"), removeNegativeBuffs.Target, display),
                RemovePositiveBuffsBattleEffectDefinition removePositiveBuffs =>
                    FormatTargetedEffectCn(display.Ui("skill.purge"), removePositiveBuffs.Target, display),
                AddRageBattleEffectDefinition addRage =>
                    FormatTargetedEffectCn(display.Ui("effect.rage", addRage.Value), addRage.Target, display),
                SetRageBattleEffectDefinition setRage =>
                    FormatTargetedEffectCn(display.Ui("skill.set_rage", setRage.Value), setRage.Target, display),
                SetActionGaugeBattleEffectDefinition setActionGauge =>
                    FormatTargetedEffectCn(display.Ui("skill.set_gauge", setActionGauge.Value), setActionGauge.Target, display),
                AddHpBattleEffectDefinition addHp =>
                    FormatTargetedEffectCn(display.Ui("effect.hp", addHp.Value), addHp.Target, display),
                AddMpBattleEffectDefinition addMp =>
                    FormatTargetedEffectCn(display.Ui("effect.mp", addMp.Value), addMp.Target, display),
                ApplyBuffBattleEffectDefinition addBuff =>
                    FormatTargetedEffectCn(display.Ui("effect.buff", display.Name(addBuff.Buff)), addBuff.Target, display) +
                    display.Ui("skill.duration", addBuff.Level, addBuff.Duration),
                _ => throw new NotSupportedException($"Unsupported special skill effect '{effect.GetType().Name}'.")
            });
        }
    }

    private static string FormatTargetedEffectCn(string text, BattleUnitSelectorDefinition target, DataText display) =>
        target switch
        {
            FilteredBattleUnitSelectorDefinition filter =>
                FormatFilteredEffectCn(text, filter, display),
            SelfBattleUnitSelectorDefinition => display.Ui("skill.self", text),
            SourceBattleUnitSelectorDefinition => display.Ui("skill.caster", text),
            TargetBattleUnitSelectorDefinition => display.Ui("skill.target", text),
            AllAlliesBattleUnitSelectorDefinition => display.Ui("skill.allies", text),
            AllEnemiesBattleUnitSelectorDefinition => display.Ui("skill.enemies", text),
            NearbyAlliesBattleUnitSelectorDefinition nearbyAllies =>
                display.Ui("skill.nearby", nearbyAllies.Radius, text),
            _ => text
        };

    private static string FormatFilteredEffectCn(string text, FilteredBattleUnitSelectorDefinition filter, DataText display)
    {
        var pool = filter.From switch
        {
            SelfBattleUnitSelectorDefinition => display.Ui("skill.self_name"),
            SourceBattleUnitSelectorDefinition => display.Ui("skill.caster_name"),
            TargetBattleUnitSelectorDefinition => display.Ui("skill.hit_name"),
            AllAlliesBattleUnitSelectorDefinition allies => allies.IncludeSelf ? display.Ui("skill.ally") : display.Ui("skill.other_ally"),
            AllEnemiesBattleUnitSelectorDefinition => display.Ui("skill.enemy"),
            NearbyAlliesBattleUnitSelectorDefinition allies =>
                display.Ui("skill.allies_within", allies.Radius, (allies.IncludeSelf ? display.Ui("skill.ally") : display.Ui("skill.other_ally"))),
            NearbyEnemiesBattleUnitSelectorDefinition enemies => display.Ui("skill.enemies_within", enemies.Radius),
            _ => display.Ui("skill.unit"),
        };
        var order = filter.Order switch
        {
            "lowest_hp" => display.Ui("skill.lowest_hp"),
            "lowest_mp" => display.Ui("skill.lowest_mp"),
            _ => "",
        };
        var limit = filter.Limit is int n ? display.Ui("skill.limit", n) : "";
        return display.Ui("skill.filtered", order, limit, pool, text);
    }

    private static void AppendPassiveAffixLines(
        StringBuilder builder,
        IReadOnlyList<SkillAffixDefinition> affixes,
        int level,
        int? maxLevel,
        IContentRepository contentRepository, DataText display = default)
    {
        if (affixes.Count == 0)
        {
            return;
        }

        builder.Append('\n');
        builder.Append(display.Ui("skill.passive"));

        for (var index = 0; index < affixes.Count; index++)
        {
            if (TryFormatMergedPassiveAffixBbCode(
                    affixes,
                    index,
                    level,
                    maxLevel,
                    contentRepository,
                    out var mergedLine,
                    out var consumedCount, display))
            {
                AppendLine(builder, mergedLine);
                index += consumedCount - 1;
                continue;
            }

            AppendLine(builder, FormatPassiveAffixBbCode(affixes[index], level, maxLevel, contentRepository, display));
        }
    }

    private static void AppendLegendConditionLines(
        StringBuilder builder,
        IReadOnlyList<LegendSkillConditionDefinition> conditions,
        IContentRepository contentRepository, DataText display = default)
    {
        if (conditions.Count == 0)
        {
            return;
        }

        builder.Append('\n');
        builder.Append(display.Ui("skill.trigger"));

        foreach (var condition in conditions)
        {
            AppendBlackLine(builder, FormatLegendConditionCn(condition, contentRepository, display));
        }
    }

    private static string FormatPassiveAffixBbCode(
        SkillAffixDefinition affix,
        int level,
        int? maxLevel,
        IContentRepository contentRepository, DataText display = default)
    {
        if (level >= affix.MinimumLevel)
        {
            return Colorize("green", display.Ui("skill.active", affix.MinimumLevel, FormatPassiveAffixBody(affix, contentRepository, display)));
        }

        if (maxLevel is not null && maxLevel.Value < affix.MinimumLevel)
        {
            return Colorize("red", display.Ui("skill.hidden", affix.MinimumLevel));
        }

        return Colorize("red", display.Ui("skill.locked", affix.MinimumLevel, FormatPassiveAffixBody(affix, contentRepository, display)));
    }

    private static bool TryFormatMergedPassiveAffixBbCode(
        IReadOnlyList<SkillAffixDefinition> affixes,
        int index,
        int level,
        int? maxLevel,
        IContentRepository contentRepository,
        out string line,
        out int consumedCount, DataText display)
    {
        line = string.Empty;
        consumedCount = 0;

        if (index + 1 >= affixes.Count)
        {
            return false;
        }

        var first = affixes[index];
        var second = affixes[index + 1];
        if (first.MinimumLevel != second.MinimumLevel
            || first.RequiresEquippedInternalSkill != second.RequiresEquippedInternalSkill)
        {
            return false;
        }

        if (!AffixFormatter.TryFormatMergedLineCn(
                [first.Effect, second.Effect],
                0,
                contentRepository,
                out var body,
                out consumedCount, display))
        {
            return false;
        }

        line = FormatPassiveAffixBbCode(
            first.MinimumLevel,
            first.RequiresEquippedInternalSkill,
            body,
            level,
            maxLevel, display);
        return true;
    }

    private static string FormatPassiveAffixBbCode(
        int minimumLevel,
        bool requiresEquippedInternalSkill,
        string body,
        int level,
        int? maxLevel, DataText display)
    {
        if (level >= minimumLevel)
        {
            return Colorize("green", display.Ui("skill.active", minimumLevel, FormatPassiveAffixBody(requiresEquippedInternalSkill, body, display)));
        }

        if (maxLevel is not null && maxLevel.Value < minimumLevel)
        {
            return Colorize("red", display.Ui("skill.hidden", minimumLevel));
        }

        return Colorize("red", display.Ui("skill.locked", minimumLevel, FormatPassiveAffixBody(requiresEquippedInternalSkill, body, display)));
    }

    private static string FormatPassiveAffixBody(SkillAffixDefinition affix, IContentRepository contentRepository, DataText display = default)
    {
        var effectText = AffixFormatter.FormatCn(affix.Effect, contentRepository, display);
        return FormatPassiveAffixBody(affix.RequiresEquippedInternalSkill, effectText, display);
    }

    private static string FormatPassiveAffixBody(bool requiresEquippedInternalSkill, string effectText, DataText display) =>
        requiresEquippedInternalSkill
            ? display.Ui("skill.equipped", effectText)
            : effectText;

    private static string FormatBuffBbCode(SkillBuffDefinition buff, DataText display)
    {
        var parts = new List<string>
        {
            Colorize("yellow", display.Ui("skill.effect", ResolveBuffName(buff, display), buff.Level))
        };

        if (buff.Duration > 0)
        {
            parts.Add(Colorize("yellow", display.Ui("skill.rounds", buff.Duration)));
        }

        if (buff.Chance is null)
        {
            parts.Add(Colorize("cyan", display.Ui("skill.chance")));
        }
        else if (buff.Chance >= 100)
        {
            parts.Add(Colorize("red", display.Ui("skill.certain")));
        }
        else if (buff.Chance > 0)
        {
            parts.Add(Colorize("yellow", display.Ui("skill.percent", buff.Chance)));
        }

        return string.Join(' ', parts);
    }

    private static string ResolveBuffName(SkillBuffDefinition buff, DataText display) =>
        buff.Buff == null ? buff.Id : display.Name(buff.Buff);

    private static string FormatLegendConditionCn(
        LegendSkillConditionDefinition condition,
        IContentRepository contentRepository, DataText display = default) =>
        condition switch
        {
            RequiredExternalSkillLevelLegendConditionDefinition externalSkill =>
                display.Ui("skill.external", ResolveExternalSkillName(externalSkill.TargetId, contentRepository, display), externalSkill.Level),
            RequiredInternalSkillLevelLegendConditionDefinition internalSkill =>
                display.Ui("skill.internal", ResolveInternalSkillName(internalSkill.TargetId, contentRepository, display), internalSkill.Level),
            RequiredSpecialSkillLegendConditionDefinition specialSkill =>
                display.Ui("skill.special", ResolveSpecialSkillName(specialSkill.TargetId, contentRepository, display)),
            RequiredTalentLegendConditionDefinition talent =>
                display.Ui("require.talent", ResolveTalentName(talent.TargetId, contentRepository, display)),
            _ => throw new NotSupportedException($"Unsupported legend condition type '{condition.GetType().Name}'.")
        };

    private static string ResolveExternalSkillName(string id, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetExternalSkill(id, out var skill)
            ? display.Name(skill)
            : id;

    private static string ResolveInternalSkillName(string id, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetInternalSkill(id, out var skill)
            ? display.Name(skill)
            : id;

    private static string ResolveSpecialSkillName(string id, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetSpecialSkill(id, out var skill)
            ? display.Name(skill)
            : id;

    private static string ResolveTalentName(string id, IContentRepository contentRepository, DataText display = default)
        => contentRepository.TryGetTalent(id, out var talent)
            ? display.Name(talent)
            : id;

    private static string FormatImpactTypeCn(SkillImpactType impactType, DataText display) =>
        impactType switch
        {
            SkillImpactType.SingleTarget => display.Ui("skill.point"),
            SkillImpactType.Plus => display.Ui("skill.plus"),
            SkillImpactType.Star => display.Ui("skill.star"),
            SkillImpactType.Line => display.Ui("skill.line"),
            SkillImpactType.Square => display.Ui("skill.square"),
            SkillImpactType.Fan => display.Ui("skill.fan"),
            SkillImpactType.Ring => display.Ui("skill.ring"),
            SkillImpactType.X => display.Ui("skill.diagonal"),
            SkillImpactType.Cleave => display.Ui("skill.cleave"),
            _ => throw new ArgumentOutOfRangeException(nameof(impactType), impactType, null),
        };

    private static string FormatAffinityBbCodeCn(bool isHarmony, double affinity, DataText display)
    {
        if (isHarmony)
        {
            return Colorize("green", display.Ui("skill.harmony"));
        }

        if (Math.Abs(affinity) <= double.Epsilon)
        {
            return Colorize("black", display.Ui("skill.none"));
        }

        if (affinity > 0)
        {
            return Colorize("yellow", display.Ui("skill.positive", FormatUnsignedPercent(affinity)));
        }

        return Colorize("cyan", display.Ui("skill.negative", FormatUnsignedPercent(Math.Abs(affinity))));
    }

    private static string FormatPercent(double value) =>
        $"{FormatUnsignedPercent(value)}";

    private static string FormatUnsignedPercent(double value) =>
        $"{FormatNumber(value * 100d)}%";

    private static string FormatNumber(double value) =>
        Math.Round(value, 6, MidpointRounding.AwayFromZero).ToString("0.######", CultureInfo.InvariantCulture);

    private static string FormatMaxLevel(int? maxLevel) =>
        maxLevel is null ? string.Empty : $"/{maxLevel.Value}";

    private static void AppendBlackLine(StringBuilder builder, string text) =>
        AppendLine(builder, Colorize("black", text));

    private static void AppendRedLine(StringBuilder builder, string text) =>
        AppendLine(builder, Colorize("red", text));

    private static void AppendGreenLine(StringBuilder builder, string text) =>
        AppendLine(builder, Colorize("green", text));

    private static void AppendYellowLine(StringBuilder builder, string text) =>
        AppendLine(builder, Colorize("yellow", text));

    private static void AppendCyanLine(StringBuilder builder, string text) =>
        AppendLine(builder, Colorize("cyan", text));

    private static void AppendLine(StringBuilder builder, string text)
    {
        builder.Append(text);
        builder.Append('\n');
    }

    private static string Colorize(string color, string text) =>
        $"[color={color}]{text}[/color]";
}
