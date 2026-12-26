using Game.Core.Model;

namespace Game.Application;

public interface IStoryNameHost
{
    ValueTask<(string Value, bool Edited)> AskNameAsync(string characterId, string initial, CancellationToken token);
}

public enum EquipmentSelectionPurpose { Refinement, Augmentation }

public interface IApplicationRuntimeHost
{
    ValueTask<InventoryEntry?> SelectEquipmentAsync(
        IReadOnlyList<InventoryEntry> entries, EquipmentSelectionPurpose purpose,
        CancellationToken cancellationToken);
}
