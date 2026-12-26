using Game.Core.Definitions;
using Game.Core.Story;

namespace Game.Presentation.Reading;

// Focus, shortcuts and pending gestures refer to the original index, never the row position.
public sealed class StoryOptionCursor
{
    private int[] _enabled = [];
    private int? _down;
    public IReadOnlyList<StoryOptionRow> Rows { get; private set; } = [];
    public int Focus { get; private set; } = -1;
    public bool Submitted { get; private set; }

    public bool Refresh(IReadOnlyList<StoryOptionRow> next)
    {
        if (Submitted) return false;
        var changed = Rows.Count != next.Count || !Rows.Zip(next).All(pair => Same(pair.First, pair.Second));
        Rows = next;
        if (!changed) return false;
        CancelPress();
        _enabled = next.Where(r => r.Enabled).Select(r => r.Index).ToArray();
        if (!_enabled.Contains(Focus))
            Focus = _enabled.FirstOrDefault(i => i >= Focus, _enabled.LastOrDefault(-1));
        return true;
    }

    private static bool Same(StoryOptionRow a, StoryOptionRow b) =>
        a.Index == b.Index && a.Enabled == b.Enabled && a.Key == b.Key && a.Cancel == b.Cancel &&
        a.Text == b.Text && a.Hint == b.Hint && a.Revision == b.Revision &&
        (a.Label == null ? b.Label == null : b.Label != null &&
            a.Label.Render(ReadingLayout.Label).Runs.SequenceEqual(
                b.Label.Render(ReadingLayout.Label).Runs));

    public int? Shortcut(int digit) => digit is >= 1 and <= 9
        ? Rows.Where(r => r.Enabled && !r.Cancel).ElementAtOrDefault(digit - 1)?.Index : null;

    public void Move(int distance)
    {
        if (Submitted || _enabled.Length == 0) return;
        var position = Math.Clamp(Array.IndexOf(_enabled, Focus) + distance, 0, _enabled.Length - 1);
        FocusOn(_enabled[position]);
    }

    public void FocusOn(int index)
    {
        if (Submitted || !_enabled.Contains(index) || Focus == index) return;
        CancelPress();
        Focus = index;
    }

    public void CancelPress() => _down = null;

    public bool Press(int index)
    {
        if (Submitted || _down.HasValue || !_enabled.Contains(index)) return false;
        FocusOn(index);
        _down = index;
        return true;
    }

    public int? Release(int index)
    {
        bool valid = !Submitted && _down == index && Focus == index;
        CancelPress();
        if (!valid) return null;
        Submitted = true;
        return index;
    }
}
