namespace Game.Presentation.Collections;

/// <summary>Keys belong to one live owner. No row/slot number is a stable selection.</summary>
public sealed class PageCursor
{
    private long[] _keys = [];
    public int Capacity { get; private set; } = 1;
    public int Index { get; private set; } = -1;
    public int Page => Index < 0 ? 0 : Index / Capacity;
    public int Count => _keys.Length;
    public int Pages => Count == 0 ? 0 : 1 + (Count - 1) / Capacity;
    public long? Selected => Index >= 0 ? _keys[Index] : null;
    public int Start => Page * Capacity;
    public int Visible => Math.Min(Capacity, Count - Start);
    public long Revision { get; private set; }

    public void Bind(IEnumerable<long> keys, int capacity, bool newOwner = false)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(capacity, 1);
        long[] next = keys.ToArray();
        if (next.Distinct().Count() != next.Length) throw new ArgumentException("实例标识重复。", nameof(keys));
        int found = !newOwner && Selected is long key ? Array.IndexOf(next, key) : -1;
        Index = next.Length == 0 ? -1 : found >= 0 ? found :
            newOwner ? 0 : Math.Clamp(Index, 0, next.Length - 1);
        Capacity = capacity;
        _keys = next;
        Revision++;
    }

    public bool Select(int slot, long expectedKey, long revision)
    {
        if (revision != Revision || (uint)slot >= Visible || _keys[Start + slot] != expectedKey) return false;
        Index = Start + slot;
        return true;
    }

    public bool Turn(int step)
    {
        if (step is not (-1 or 1) || (uint)(Page + step) >= Pages) return false;
        Index = (int)Math.Min(Count - 1L, Index + (long)step * Capacity);
        Revision++;
        return true;
    }
}
