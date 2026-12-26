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

    public ChestTransfer Select(InventoryEntry entry, bool deposit, int quantity = 1) =>
        new(entry, entry.Revision, deposit, quantity);

    public ChestTransactionResult Confirm(ChestTransfer selection)
    {
        if (selection.Entry.Revision != selection.Revision)
            return ChestTransactionResult.Failed(_session.Display.Ui("chest.stale"));
        return selection.Deposit ? Deposit(selection.Entry, selection.Quantity) : Withdraw(selection.Entry, selection.Quantity);
    }

    public ChestTransactionResult Deposit(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);

        if (!CanStore(entry.Definition))
        {
            return ChestTransactionResult.Failed(_session.Display.Ui("chest.forbidden", _session.Display.Name(entry.Definition)));
        }

        if ((long)Chest.GetStoredItemCount() + quantity > GetCapacity())
        {
            return ChestTransactionResult.Failed(_session.Display.Ui("chest.full"));
        }

        return Transfer(State.Inventory, Chest.Inventory, entry, quantity, _session.Display.Ui("chest.deposit"));
    }

    public ChestTransactionResult Withdraw(InventoryEntry entry, int quantity = 1)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        return Transfer(Chest.Inventory, State.Inventory, entry, quantity, _session.Display.Ui("chest.withdraw"));
    }

    private ChestTransactionResult Transfer(
        Inventory source, Inventory destination, InventoryEntry entry, int quantity, string action)
    {
        if (!source.ContainsEntry(entry))
        {
            return ChestTransactionResult.Failed(_session.Display.Ui("chest.gone"));
        }

        switch (entry)
        {
            case StackInventoryEntry stack:
                if (quantity > stack.Quantity)
                {
                    return ChestTransactionResult.Failed(_session.Display.Ui("bag.insufficient", _session.Display.Name(entry.Definition)));
                }
                if (!destination.CanAddItem(stack.Definition, quantity))
                {
                    return ChestTransactionResult.Failed(_session.Display.Ui("chest.limit"));
                }
                destination.AddItem(stack.Definition, quantity);
                source.RemoveItem(stack.Definition, quantity);
                break;

            case EquipmentInstanceInventoryEntry equipment:
                if (quantity != 1)
                {
                    return ChestTransactionResult.Failed(_session.Display.Ui("chest.single", action));
                }
                try { destination.EnsureCanReceiveEquipment([equipment.Equipment]); }
                catch (Exception e) when (e is InvalidOperationException or OverflowException)
                {
                    return ChestTransactionResult.Failed(_session.Display.Ui("chest.no_room"));
                }
                destination.AddEquipmentInstance(equipment.Equipment);
                source.RemoveEquipmentInstance(equipment.Equipment.Id);
                break;

            default:
                throw new InvalidOperationException($"Unsupported inventory entry type '{entry.GetType().Name}'.");
        }

        PublishChanged();
        return ChestTransactionResult.Succeeded(_session.Display.Ui("chest.changed", action, _session.Display.Name(entry.Definition), quantity));
    }

    public static bool CanStore(ItemDefinition item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.Type != ItemType.QuestItem && item.Access?.AllowStorage != false;
    }

    public int GetCapacity() => checked(Config.ChestBaseCapacity + State.Adventure.Round * Config.ChestPerRoundCapacity);

    private void PublishChanged()
    {
        _session.Events.Publish(new InventoryChangedEvent());
        _session.Events.Publish(new ChestChangedEvent());
    }
}

public sealed record ChestTransfer(InventoryEntry Entry, long Revision, bool Deposit, int Quantity);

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
