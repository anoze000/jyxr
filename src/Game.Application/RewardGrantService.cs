using Game.Core.Definitions;

namespace Game.Application;

public sealed class RewardGrantService(GameSession session)
{
    public RewardGrant Resolve(RewardDefinition definition, int multiplier = 1)
    {
        ArgumentNullException.ThrowIfNull(definition);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(multiplier);

        return definition switch
        {
            ItemRewardDefinition item => new StackItemRewardGrant(
                session.ContentRepository.GetItem(item.ItemId),
                checked(item.Quantity * multiplier)),
            YuanbaoRewardDefinition yuanbao => new YuanbaoRewardGrant(
                checked(yuanbao.Quantity * multiplier)),
            SkillMaxLevelRewardDefinition fragment => new SkillMaxLevelRewardGrant(
                fragment.SkillKind,
                fragment.SkillId,
                session.Display.Ui("narrative.fragment", ResolveSkillName(fragment.SkillKind, fragment.SkillId)),
                checked(fragment.Quantity * multiplier)),
            _ => throw new NotSupportedException($"Unsupported reward definition '{definition.GetType().Name}'."),
        };
    }

    public int GetRemainingSkillMaxLevelBonus(SkillFragmentKind kind, string skillId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        var currentMaxLevel = kind switch
        {
            SkillFragmentKind.External => session.SkillMaxLevelPolicy.GetExternalSkillMaxLevelWithoutRoundBonus(skillId),
            SkillFragmentKind.Internal => session.SkillMaxLevelPolicy.GetInternalSkillMaxLevelWithoutRoundBonus(skillId),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
        return Math.Max(0, session.Config.AbsoluteSkillMaxLevel - currentMaxLevel);
    }

    public void Apply(RewardGrant reward)
    {
        ArgumentNullException.ThrowIfNull(reward);

        long generation = session.Generation;
        void Remember(string name, int expected, int actual)
        {
            if (generation == session.Generation && session.History.Enabled)
                session.History.Add(new(session.Display.Ui("narrative.reward"), session.Display.Ui("narrative.grant", name, expected, actual)));
        }

        switch (reward)
        {
            case StackItemRewardGrant stack:
                session.InventoryService.AddItem(stack.Item, stack.Quantity);
                Remember(session.Display.Name(stack.Item), stack.Quantity, stack.Quantity);
                return;
            case EquipmentRewardGrant equipment:
                session.InventoryService.AddEquipmentInstance(
                    equipment.Equipment,
                    equipment.Rolls.SelectMany(static roll => roll.Affixes).ToArray());
                Remember(session.Display.Name(equipment.Equipment), 1, 1);
                return;
            case YuanbaoRewardGrant yuanbao:
                session.ProfileService.AddYuanbao(yuanbao.Quantity);
                Remember(session.Display.Ui("narrative.gold"), yuanbao.Quantity, yuanbao.Quantity);
                return;
            case SkillMaxLevelRewardGrant fragment:
                var appliedLevels = Math.Min(
                    fragment.Quantity,
                    GetRemainingSkillMaxLevelBonus(fragment.Kind, fragment.SkillId));
                if (appliedLevels > 0) session.ProfileService.AddSkillMaxLevelBonus(fragment.SkillId, appliedLevels);
                if (session.History.Enabled && generation == session.Generation)
                    Remember(session.Display.Ui("narrative.fragment", ResolveSkillName(fragment.Kind, fragment.SkillId)), fragment.Quantity, appliedLevels);
                return;
            default:
                throw new NotSupportedException($"Unsupported reward grant '{reward.GetType().Name}'.");
        }
    }

    public string GetDisplayName(RewardDefinition definition) =>
        definition switch
        {
            ItemRewardDefinition item => session.Display.Name(session.ContentRepository.GetItem(item.ItemId)),
            YuanbaoRewardDefinition => session.Display.Ui("narrative.gold"),
            SkillMaxLevelRewardDefinition fragment =>
                session.Display.Ui("narrative.fragment", ResolveSkillName(fragment.SkillKind, fragment.SkillId)),
            _ => throw new NotSupportedException($"Unsupported reward definition '{definition.GetType().Name}'."),
        };

    private string ResolveSkillName(SkillFragmentKind kind, string skillId) =>
        kind switch
        {
            SkillFragmentKind.External => session.Display.Name(session.ContentRepository.GetExternalSkill(skillId)),
            SkillFragmentKind.Internal => session.Display.Name(session.ContentRepository.GetInternalSkill(skillId)),
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };
}
