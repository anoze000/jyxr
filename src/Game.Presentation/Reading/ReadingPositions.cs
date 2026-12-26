using System.Globalization;
using Game.Core.Definitions;

namespace Game.Presentation.Reading;

// Godot indexes shaped text in Unicode scalars, .NET strings use UTF-16, the player
// sees grapheme clusters. Preserve one global coordinate across page/format changes.
public sealed class ReadingPositions
{
    private readonly int[] _ends;
    private readonly char[] _leading;
    private readonly List<(int Start, int End)> _fades = [];

    // Keep ambiguous Chinese quotes on the inside of the line. Joiners are only
    // introduced in the shaped copy; the story and recorded text stay verbatim.
    public static string ForDisplay(string text) => text
        .Replace("“", "“\u2060").Replace("‘", "‘\u2060")
        .Replace("”", "\u2060”").Replace("’", "\u2060’");

    // Plain BBCode has already been parsed by the host. Do not introduce
    // additional quote joiners or interpret the resulting text again.
    public static ReadingPositions FromParsed(string text) =>
        new(new ReadingLine(ReadingLayout.Body, [new(text)], ""), true);

    public ReadingPositions(ReadingLine line) : this(line, false) { }

    private ReadingPositions(ReadingLine line, bool parsed)
    {
        var fragments = new System.Text.StringBuilder();
        int offset = 0;
        foreach (var run in line.Runs)
        {
            string shaped = parsed ? run.Text : run.Icon == null ? ForDisplay(run.Text) : "\uFFFC";
            int end = offset + shaped.EnumerateRunes().Count();
            if (run.Motion == GlyphMotion.Fade && end > offset) _fades.Add((offset, end));
            fragments.Append(shaped);
            offset = end;
        }
        var text = fragments.ToString();
        var ends = new List<int> { 0 };
        var leading = new List<char>();
        int scalars = 0;
        for (int i = 0; i < text.Length;)
        {
            int width = StringInfo.GetNextTextElementLength(text, i);
            foreach (var _ in text.AsSpan(i, width).EnumerateRunes()) scalars++;
            if (text[i] == '\u2060' && ends.Count > 1) ends[^1] = scalars;
            else
            {
                ends.Add(scalars);
                leading.Add(text[i]);
            }
            i += width;
        }
        _ends = ends.ToArray();
        _leading = leading.ToArray();
    }

    // Convert the shaped prefix back to original text. Images occupy one scalar on screen.
    public static string ReadPrefix(ReadingLine line, int visible)
    {
        var result = new System.Text.StringBuilder();
        foreach (var run in line.Runs)
        {
            if (visible <= 0) break;
            if (run.Icon != null)
            {
                result.Append(run.Text);
                visible--;
                continue;
            }
            foreach (var rune in run.Text.EnumerateRunes())
            {
                int width = rune.Value is '“' or '”' or '‘' or '’' ? 2 : 1;
                if (visible < width) return result.ToString();
                result.Append(rune.ToString());
                visible -= width;
            }
        }
        return result.ToString();
    }

    internal ReadOnlySpan<char> Leading => _leading;
    public int Length => _ends[^1];

    // Gradient and motion sample the same cluster, even for surrogate pairs and combining marks.
    public float Progress(int scalar)
    {
        if (_ends.Length <= 2) return 0;
        return Math.Clamp(Index(scalar) / (float)(_ends.Length - 2), 0, 1);
    }

    public static int PointSize(ReadingType? type, int inherited) => type?.Size ??
        (type?.Scale is { } scale ? Math.Clamp((int)Math.Round(inherited * scale, MidpointRounding.AwayFromZero), 12, 96) : inherited);

    internal int LastFade(int start, int end)
    {
        for (int i = _fades.Count - 1; i >= 0; i--)
        {
            var range = _fades[i];
            if (range.End <= start) break;
            if (range.Start < end) return Math.Min(end, range.End) - 1;
        }
        return -1;
    }

    private int Index(int position)
    {
        int found = Array.BinarySearch(_ends, position);
        return found < 0 ? ~found - 1 : found;
    }

    public int Boundary(int position) => _ends[Math.Max(0, Index(position))];
    public int Count(int start, int end) => Index(end) - Index(start);
    public int Reveal(int start, int count) => _ends[Math.Clamp(Index(start) + count, 0, _ends.Length - 1)];
}
