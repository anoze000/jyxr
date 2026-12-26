using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

public sealed class InventoryService
{
    private readonly GameSession _session;

    public InventoryService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;

    private Inventory Inventory => State.Inventory;

    private EquipmentInstanceFactory EquipmentInstanceFactory => State.EquipmentInstanceFactory;

    public StackInventoryEntry AddItem(string itemId, int quantity = 1) =>
        AddItem(_session.ContentRepository.GetItem(itemId), quantity);

    public StackInventoryEntry AddItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);

        var entry = Inventory.AddItem(item, quantity);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ItemAcquiredEvent(item.Id, _session.Display.Name(item), quantity));
        return entry;
    }

    public InventoryEntry AddEquipmentInstance(
        EquipmentDefinition equipment,
        IReadOnlyList<AffixDefinition>? extraAffixes = null)
    {
        ArgumentNullException.ThrowIfNull(equipment);

        var instance = EquipmentInstanceFactory.Create(equipment, extraAffixes);
        var entry = Inventory.AddEquipmentInstance(instance);
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ItemAcquiredEvent(equipment.Id, _session.Display.Name(equipment), 1));
        return entry;
    }

    public void RemoveItem(string itemId, int quantity = 1) =>
        RemoveItem(_session.ContentRepository.GetItem(itemId), quantity);

    public void RemoveItem(ItemDefinition item, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(item);

        Inventory.RemoveItem(item, quantity);
        _session.Events.Publish(new InventoryChangedEvent());
    }

    public void EquipFromStack(string characterId, EquipmentDefinition equipmentDefinition) =>
        EquipFromStack(State.Party.GetMember(characterId), equipmentDefinition);

    public void EquipFromStack(CharacterInstance character, EquipmentDefinition equipmentDefinition)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(equipmentDefinition);

        if (!Inventory.ContainsStack(equipmentDefinition))
            throw new InvalidOperationException($"背包中没有【{equipmentDefinition.Name}】。");
        var equipped = character.GetEquipment(equipmentDefinition.SlotType);
        if (equipped is { HasInstanceLevelDifferences: false } && equipped.Definition.Id == equipmentDefinition.Id)
            return;
        if (equipped is not null) Inventory.EnsureCanReceiveEquipment([equipped]);
        var incoming = EquipmentInstanceFactory.Create(equipmentDefinition);
        Inventory.RemoveItem(equipmentDefinition);
        if (equipped is not null) ReturnEquipmentToInventory(character, equipmentDefinition.SlotType);
        character.AddEquipmentInstance(incoming);
        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    public void EquipInstance(string characterId, string equipmentInstanceId) =>
        EquipInstance(State.Party.GetMember(characterId), equipmentInstanceId);

    public void EquipInstance(CharacterInstance character, string equipmentInstanceId)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentException.ThrowIfNullOrWhiteSpace(equipmentInstanceId);

        var slot = Inventory.GetEquipmentInstanceEntry(equipmentInstanceId).Equipment.Definition.SlotType;
        if (character.GetEquipment(slot) is { } equipped)
        {
            Inventory.EnsureCanReceiveEquipment([equipped]);
            ReturnEquipmentToInventory(character, slot);
        }
        var equipment = Inventory.RemoveEquipmentInstance(equipmentInstanceId);
        character.AddEquipmentInstance(equipment);
        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    public EquipmentInstance UnequipToInventory(string characterId, EquipmentSlotType slotType) =>
        UnequipToInventory(State.Party.GetMember(characterId), slotType);

    public EquipmentInstance UnequipToInventory(CharacterInstance character, EquipmentSlotType slotType)
    {
        ArgumentNullException.ThrowIfNull(character);

        var equipment = character.GetEquipment(slotType)
            ?? throw new InvalidOperationException($"Equipment slot '{slotType}' is empty.");
        ReturnEquipmentToInventory(character, slotType);
        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
        return equipment;
    }

    public void UnequipAllToInventory(CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.EquippedItems.Count == 0)
        {
            return;
        }

        Inventory.EnsureCanReceiveEquipment(character.EquippedItems.Values);
        foreach (var slotType in character.EquippedItems.Keys.ToArray())
        {
            ReturnEquipmentToInventory(character, slotType);
        }

        character.RebuildSnapshot();
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new CharacterChangedEvent(character.Id));
    }

    private void ReturnEquipmentToInventory(CharacterInstance character, EquipmentSlotType slotType)
    {
        Inventory.AddEquipmentInstance(character.EquippedItems[slotType]);
        character.RemoveEquipment(slotType);
    }
}
