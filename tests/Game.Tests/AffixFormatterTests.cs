using Game.Application.Formatters;
using Game.Application;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed class AffixFormatterTests
{
    [Fact]
    public void AffixFormatter_FormatsSingleAffixesInChinese()
    {
        var talent = new TalentDefinition
        {
            Id = "talent_001",
            Name = "观隙",
            Description = "留心敌人的步法，发现防守的空隙。",
        };
        var externalSkill = TestContentFactory.CreateExternalSkill("skill_001");
        externalSkill = externalSkill with { Name = "苇岸剑法" };
        var specialSkill = new SpecialSkillDefinition(
            "special_001",
            "掠汀步",
            "",
            SpecialSkillIntent.Support,
            "",
            0,
            SkillCostDefinition.None,
            null,
            "",
            "",
            null,
            []);
        var legendSkill = new LegendSkillDefinition(
            "legend_001",
            "一苇分潮",
            "skill_001",
            0.15d,
            [],
            []);
        var repository = TestContentFactory.CreateRepository(
            externalSkills: [externalSkill],
            specialSkills: [specialSkill],
            legendSkills: [legendSkill],
            talents: [talent]);

        Assert.Equal("攻击力 +12.5", AffixFormatter.FormatCn(
            new StatModifierAffix(StatType.Attack, ModifierValue.Add(12.5)),
            repository));
        Assert.Equal("命中率 +12.5%", AffixFormatter.FormatCn(
            new StatModifierAffix(StatType.Accuracy, ModifierValue.Add(0.125)),
            repository));
        Assert.Equal("闪避率 +8%", AffixFormatter.FormatCn(
            new StatModifierAffix(StatType.Evasion, ModifierValue.Add(0.08)),
            repository));
        Assert.Equal("集气速度 +0.125", AffixFormatter.FormatCn(
            new StatModifierAffix(StatType.Speed, ModifierValue.Add(0.125)),
            repository));
        Assert.Equal("闪避率 每级 +7%", AffixFormatter.FormatCn(
            new BuffLevelStatModifierAffix(StatType.Evasion, AddPerLevel: 0.07),
            repository));
        Assert.Equal("集气速度提高5%", AffixFormatter.FormatCn(
            new StatModifierAffix(StatType.Speed, ModifierValue.Increase(0.05)),
            repository));
        Assert.Equal("天赋「观隙」\n留心敌人的步法，发现防守的空隙。", AffixFormatter.FormatCn(
            new GrantTalentAffix("talent_001"),
            repository));
        Assert.Equal("时装「行舟客」", AffixFormatter.FormatCn(
            new GrantModelAffix("boatman", 0, "行舟客"),
            repository));
        Assert.Equal("技能「苇岸剑法」威力 +8%", AffixFormatter.FormatCn(
            new SkillBonusModifierAffix("skill_001", ModifierValue.Add(0.08)),
            repository));
        Assert.Equal("奇门系技能加成 +3%", AffixFormatter.FormatCn(
            new WeaponBonusModifierAffix(WeaponType.Qimen, ModifierValue.Add(0.03)),
            repository));
        Assert.Equal("奥义「一苇分潮」触发率提高12.5%", AffixFormatter.FormatCn(
            new LegendSkillChanceModifierAffix("legend_001", ModifierValue.Increase(0.125)),
            repository));
        Assert.Equal("技能「掠汀步」威力 +6%", AffixFormatter.FormatCn(
            new SkillBonusModifierAffix("special_001", ModifierValue.Add(0.06)),
            repository));
    }

    [Fact]
    public void AffixFormatter_FormatsSkillAffixesWithConditions()
    {
        var repository = TestContentFactory.CreateRepository(
            talents:
            [
                new TalentDefinition
                {
                    Id = "talent_001",
                    Name = "潮息诀",
                    Description = "命中时汲取对手的内力。",
                }
            ]);

        Assert.Equal(
            "天赋「潮息诀」\n命中时汲取对手的内力。",
            AffixFormatter.FormatCn(
                new SkillAffixDefinition(new GrantTalentAffix("talent_001")),
                repository));
        Assert.Equal(
            "10级解锁：攻击力 +8",
            AffixFormatter.FormatCn(
                new SkillAffixDefinition(new StatModifierAffix(StatType.Attack, ModifierValue.Add(8)), 10),
                repository));
        Assert.Equal(
            "10级解锁，装备生效：天赋「潮息诀」\n命中时汲取对手的内力。",
            AffixFormatter.FormatCn(
                new SkillAffixDefinition(new GrantTalentAffix("talent_001"), 10, true),
                repository));
    }

    [Fact]
    public void AffixFormatter_FormatsLinesInOrder()
    {
        var repository = TestContentFactory.CreateRepository(
            talents:
            [
                new TalentDefinition
                {
                    Id = "talent_001",
                    Name = "心眼通明",
                    Description = "看破破绽。",
                }
            ]);

        var lines = AffixFormatter.FormatLinesCn(
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(10)),
                new GrantTalentAffix("talent_001")
            ],
            repository);

        Assert.Equal(
            ["攻击力 +10", "天赋「心眼通明」\n看破破绽。"],
            lines);
    }

    [Fact]
    public void AffixFormatter_FormatsEquipmentLinesWithLegacyMergedPairs()
    {
        var legendSkill = new LegendSkillDefinition(
            "legend_001",
            "一苇分潮",
            "skill_001",
            0.15d,
            [],
            []);
        var repository = TestContentFactory.CreateRepository(
            legendSkills: [legendSkill]);

        var lines = AffixFormatter.FormatEquipmentLinesCn(
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(10)),
                new StatModifierAffix(StatType.CritChance, ModifierValue.Add(0.02)),
                new StatModifierAffix(StatType.Defence, ModifierValue.Add(12)),
                new StatModifierAffix(StatType.AntiCritChance, ModifierValue.Add(0.03)),
                new SkillBonusModifierAffix("legend_001", ModifierValue.Add(0.15)),
                new LegendSkillChanceModifierAffix("legend_001", ModifierValue.Add(0.05)),
            ],
            repository);

        Assert.Equal(
            [
                "攻击力 +10，暴击率 +2%",
                "防御力 +12，抗暴击率 +3%",
                "奥义「一苇分潮」威力 +15%，触发率 +5%",
            ],
            lines);
    }

    [Fact]
    public void EquipmentAffixGroupCounter_CountsLegacyMergedPairsAsSingleGroups()
    {
        var count = EquipmentAffixGroupCounter.Count(
            [
                new StatModifierAffix(StatType.Attack, ModifierValue.Add(10)),
                new StatModifierAffix(StatType.CritChance, ModifierValue.Add(0.02)),
                new StatModifierAffix(StatType.Defence, ModifierValue.Add(12)),
                new StatModifierAffix(StatType.AntiCritChance, ModifierValue.Add(0.03)),
                new SkillBonusModifierAffix("legend_001", ModifierValue.Add(0.15)),
                new LegendSkillChanceModifierAffix("legend_001", ModifierValue.Add(0.05)),
                new GrantTalentAffix("talent_001"),
            ]);

        Assert.Equal(4, count);
    }

    [Fact]
    public void AffixFormatter_UsesReadableFallbackForUnresolvedSkillIds()
    {
        var repository = TestContentFactory.CreateRepository();

        var text = AffixFormatter.FormatCn(
            new SkillBonusModifierAffix("河畔拳.破浪一击", ModifierValue.Add(0.15)),
            repository);

        Assert.Equal("技能「河畔拳.破浪一击」威力 +15%", text);
    }

    [Fact]
    public void AffixFormatter_ThrowsForUnsupportedAffixes()
    {
        var repository = TestContentFactory.CreateRepository();

        Assert.Throws<NotSupportedException>(() => AffixFormatter.FormatCn(
            new HookAffix { Timing = HookTiming.OnBattleStart },
            repository));
        Assert.Throws<NotSupportedException>(() => AffixFormatter.FormatCn(
            new TraitAffix(TraitId.Swift),
            repository));
    }
}
