using System.Globalization;
using Game.Core.Definitions;

namespace Game.Application;

// Value copies only. No story bindings, live entities, actions or private quotes.
public sealed record ReadingEntry(string Heading, string Text, string? Quote = null, string? Receipt = null);

public sealed class ReadingHistory
{
    public const int Capacity = 160;
    private readonly Queue<ReadingEntry> _entries = new();
    private readonly Queue<ReadingEntry> _pending = new();
    private long _generation;
    public bool Enabled { get; private set; }

    private readonly GameSession _session;

    internal ReadingHistory(GameSession session, bool enabled)
    {
        _session = session;
        Enabled = enabled;
    }

    internal void Reset(long generation, bool retired)
    {
        _entries.Clear();
        _pending.Clear();
        _generation = generation;
        if (retired) Enabled = false;
    }

    public IReadOnlyList<ReadingEntry> Snapshot() => _entries.ToArray();

    // Cut only at complete text elements, including when a mod supplies unusually long text.
    private static string Limit(string text, int limit = 4096)
    {
        if (text.Length <= limit) return text;
        int index = 0;
        while (index < limit)
        {
            int next = index + StringInfo.GetNextTextElementLength(text, index);
            if (next >= limit) break;
            index = next;
        }
        return text[..index] + "…";
    }

    public void RecordDialogue(long generation, string speaker, string visible)
    {
        if (_generation != generation || string.IsNullOrWhiteSpace(visible)) return;
        Add(new(string.IsNullOrWhiteSpace(speaker) ? _session.Display.Ui("narrative.narrator") : speaker, visible));
    }

    // Publish challenge and profile receipts only after the paired save succeeds.
    internal void FinishReceipts(bool committed)
    {
        while (_pending.TryDequeue(out var receipt))
            if (committed) Add(receipt);
    }

    internal void Add(ReadingEntry entry, bool pending = false)
    {
        if (!Enabled) return;
        var queue = pending ? _pending : _entries;
        if (queue.Count == Capacity) queue.Dequeue();
        queue.Enqueue(new(Limit(entry.Heading, 128), Limit(entry.Text),
            entry.Quote == null ? null : Limit(entry.Quote), entry.Receipt == null ? null : Limit(entry.Receipt)));
    }

    internal static string Difference(DataText display, string name, int before, int after, int? expected = null)
    {
        long delta = (long)after - before;
        string forecast = expected is int n && delta != n ? display.Ui("narrative.expected", $"{n:+0;-0;0}") : "";
        return display.Ui("narrative.delta", name, before, after, forecast, $"{delta:+0;-0;0}");
    }

    internal void Change(string name, int before, int after, int? expected = null)
    {
        if (Enabled) Add(new(_session.Display.Ui("narrative.changes"), Difference(_session.Display, name, before, after, expected)));
    }
}
