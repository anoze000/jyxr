using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Application;

public sealed class ChestService
{
    private readonly GameSession _session;
    private GameConfig Config => _session.Config;

    public ChestService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private ChestState Chest => State.Chest;

    public ChestView Open()
    {
        var entries = Chest.Inventory.Entries
            .OrderBy(entry => entry.EntryNumber)
            .ToList();
        return new ChestView(entries, Chest.GetStoredItemCount(), GetCapacity());
    }

    public ChestTransactionResult Deposit(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!CanStore(entry.Definition))
        {
            return ChestTransactionResult.Failed($"【{entry.Definition.Name}】不能放入储物箱。");
        }

        if ((long)Chest.GetStoredItemCount() + quantity > GetCapacity())
        {
            return ChestTransactionResult.Failed("储物箱已经满了。");
        }

        return Transfer(State.Inventory, Chest.Inventory, entry, quantity, "存入");
    }

    public ChestTransactionResult Withdraw(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return Transfer(Chest.Inventory, State.Inventory, entry, quantity, "取出");
    }

    private ChestTransactionResult Transfer(
        Inventory source, Inventory destination, InventoryEntry entry, int quantity, string action)
    {
        if (!source.ContainsEntry(entry))
        {
            return ChestTransactionResult.Failed("物品已不在原处。");
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                if (quantity > stack.Quantity)
                {
                    return ChestTransactionResult.Failed($"【{entry.Definition.Name}】数量不足。");
                }
                if (!destination.CanAddItem(stack.Definition, quantity))
                {
                    return ChestTransactionResult.Failed("物品数量超出上限。");
                }
                destination.AddItem(stack.Definition, quantity);
                source.RemoveItem(stack.Definition, quantity);
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    return ChestTransactionResult.Failed($"独立装备一次只能{action} 1 件。");
                }
                destination.AddEquipmentInstance(equipment.Equipment);
                source.RemoveEquipmentInstance(equipment.Equipment.Id);
                break;

            default:
                throw new InvalidOperationException($"Unsupported inventory entry type '{entry.GetType().Name}'.");
        }

        PublishChanged();
        return ChestTransactionResult.Succeeded($"{action}【{entry.Definition.Name}】 x{quantity}");
    }

    public static bool CanStore(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Type != ItemType.QuestItem;
    }

    public int GetCapacity() => checked(Config.ChestBaseCapacity + State.Adventure.Round * Config.ChestPerRoundCapacity);

    private void PublishChanged()
    {
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ChestChangedEvent());
    }
}

public sealed record ChestView(
    IReadOnlyList<InventoryEntry> Entries,
    int StoredItemCount,
    int Capacity);

public sealed record ChestTransactionResult(
    bool Success,
    string Message)
{
    public static ChestTransactionResult Succeeded(string message) => new(true, message);

    public static ChestTransactionResult Failed(string message) => new(false, message);
}
