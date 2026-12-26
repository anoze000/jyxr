namespace Game.Presentation.Reading;

// One shaped document. Only a caller advancing the scene clock can reveal more text.
// Reveal times are also the origins for glyph fades on later pages.
public sealed class DialogueRhythm
{
    private readonly ReadingPositions _positions;
    private readonly int[] _pauses;
    private readonly double[] _at;
    private int _first, _next, _end;
    private double _elapsed;
    private int _lastFade = -1;

    public DialogueRhythm(ReadingPositions positions, bool punctuation)
    {
        _positions = positions;
        var chars = positions.Leading;
        _pauses = new int[chars.Length];
        _at = new double[chars.Length];
        if (!punctuation) return;

        // A group such as ……？！。” gets one delay, after its last closing mark.
        int pending = 0;
        for (int i = 0; i < chars.Length; i++)
        {
            int ms = chars[i] switch
            {
                '.' or ',' when i > 0 && i+1 < chars.Length &&
                    char.IsAsciiDigit(chars[i-1]) && char.IsAsciiDigit(chars[i+1]) => 0,
                '、' or '，' or ',' or '；' or ';' or '：' or ':' => 120,
                '。' or '.' or '？' or '?' or '！' or '!' or '…' or '\n' => 300,
                '”' or '’' or '」' or '』' or '）' or '》' or '】' or '»' or '"' => pending,
                _ => 0
            };
            if (ms == 0 && pending != 0) _pauses[i-1] = pending;
            pending = ms == 0 ? 0 : Math.Max(ms, pending);
        }
    }

    public int Visible => _positions.Reveal(0, _next);
    public bool Complete => _next == _end;
    public double Elapsed => _elapsed;
    public double RemainingFadeMs => _lastFade < 0 ? 0 :
        1000 * Math.Max(0, ReadingMotion.FadeSeconds - Age(_lastFade));

    public void Begin(int start, int end, int cps, bool typewriter, int? resume = null)
    {
        if (cps <= 0 || start < 0 || end < start || end > _positions.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        _elapsed = 0;
        _lastFade = _positions.LastFade(start, end);
        _first = _positions.Count(0, start);
        _end = _positions.Count(0, end);
        _next = typewriter ? _first : _end;
        if (typewriter && resume is int anchor)
            _next = _positions.Count(0, Math.Clamp(anchor, start, end));

        double extra = 0;
        for (int i = _first; i < _end; i++)
        {
            // Resizing or changing speed cannot restart fades on already read glyphs.
            if (resume.HasValue && i < _next) _at[i] = -1;
            else if (!typewriter) _at[i] = 0;
            else
            {
                int ordinal = i - _next + 1;
                _at[i] = extra + (ordinal == 1 && !resume.HasValue ? 0 : (double)ordinal / cps);
                extra += _pauses[i] / 1000d;
            }
        }
    }

    // A skin may change the page boundary mid-pause. Keep already scheduled glyphs
    // and their fade origins, and extend only the newly visible tail.
    public void Repage(int start, int end, int cps)
    {
        if (cps <= 0 || start < 0 || start > Visible || end < Visible || end > _positions.Length)
            throw new ArgumentOutOfRangeException(nameof(start));
        int first = _positions.Count(0, start), last = _positions.Count(0, end);
        if (first < _first) Array.Fill(_at, -1d, first, _first - first);
        for (int i = _end; i < last; i++)
            _at[i] = i == 0 ? _elapsed : _at[i - 1] + _pauses[i - 1] / 1000d +
                (i == _first + 1 && _at[_first] == 0 ? 2d : 1d) / cps;
        _first = first;
        _end = last;
        _lastFade = _positions.LastFade(start, end);
    }

    public void Advance(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds <= 0) return;
        _elapsed += seconds;
        while (_next < _end && _at[_next] <= _elapsed) _next++;
    }

    public void Finish()
    {
        _next = _end;
        Array.Fill(_at, -1d, _first, _end - _first);
    }

    public double Age(int scalar)
    {
        int index = _positions.Count(0, Math.Max(0, scalar));
        return index < _first || index >= _end ? 1 : Math.Max(0, _elapsed - _at[index]);
    }
}
