using System.Collections.Frozen;

namespace Game.Core.Definitions;

// Only the package owning the continuation can publish a task stage.
public sealed record TaskReminder(string Key, string Task, string Stage, string Target, string Title,
    string? Detail, ButtonChoice<bool> Visible, ButtonChoice<int> Priority, int UrgentSlots,
    int DeliverySlots, string? Map, string? Location)
{
    public string? InspectionPackage { get; init; }
}

public sealed class TaskReminderCatalog(IEnumerable<TaskReminder> entries)
{
    public static TaskReminderCatalog Empty { get; } = new([]);
    public IReadOnlyDictionary<string, TaskReminder> Entries { get; } =
        entries.ToFrozenDictionary(e => e.Key, StringComparer.Ordinal);
}
