using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class InstanceSourceCommands(GameSession session)
{
    [ExpressionFunction("equipment_key")]
    public string EquipmentKey(string characterId, string slot)
    {
        var kind = slot switch
        {
            "weapon" => EquipmentSlotType.Weapon,
            "armor" => EquipmentSlotType.Armor,
            "accessory" => EquipmentSlotType.Accessory,
            _ => throw new ArgumentException($"未知装备部位 {slot}。"),
        };
        return session.State.Party.TryGetCharacter(characterId, out var owner)
            ? owner.GetEquipment(kind)?.Id ?? "" : "";
    }

    [StoryCommand("grant_equipment_skill")]
    public void Grant(string characterId, string equipmentId, string specialSkillId, int level = 1)
    {
        if (session.Execution.IsTerminal || !session.State.Party.TryGetCharacter(characterId, out var owner) ||
            !owner.EquippedItems.Values.Any(item => item.Id == equipmentId))
            throw new InvalidOperationException($"角色 {characterId} 未持有已装备实例 {equipmentId}。");
        var skill = session.ContentRepository.GetSpecialSkill(specialSkillId);
        owner.GrantEquippedSkill(equipmentId, skill, level);
        session.Events.Publish(new CharacterChangedEvent(characterId));
    }
}
