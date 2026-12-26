using System.Collections.Frozen;

namespace Game.Core.Definitions;

public enum ReadingLayout { Body, Label, Hint }
// Null delay means manual only. A disabled reference is compiled as a plain literal.
public sealed record ReadingInspection(int? DelayMs = 500, bool Panel = false);

public enum GlyphMotion { None, Fade, Tremble, Sway, Whisper }

public enum ReadingStyle { Normal, Emphasis, Positive, Warning, Muted }

// Presentation only. A font is a catalog ID, never a file path or a system family.
public sealed record ReadingShadow(string Color, int X, int Y);
public sealed record ReadingOutline(string Color, int Width);
public sealed record ReadingType(string? Font = null, int? Size = null, double? Scale = null,
    int Spacing = 0, string? Color = null, string? Gradient = null,
    ReadingOutline? Outline = null, ReadingShadow? Shadow = null);

public sealed record ReadingTerm(string Package, string Type, string Key)
{
    public override string ToString() => $"{Package}:{Type}:{Key}";
}

// Only an authored fragment can attach a term or an icon. A value is never markup.
public abstract record ReadingPart
{
    public GlyphMotion Motion { get; init; }
    public ReadingType? Typography { get; init; }
}
public sealed record ReadingLiteral(string Text, ReadingStyle Style = ReadingStyle.Normal,
    ReadingTerm? Term = null, string? Icon = null, ReadingInspection? Inspection = null,
    RuleTextBinding? Language = null) : ReadingPart;
public sealed record ReadingValue(ReadingBinding Field, string? Format, ReadingStyle Style) : ReadingPart;
public sealed record ReadingInterpolated(RuleText Template, IReadOnlyDictionary<string, ReadingBinding> Values,
    ReadingStyle Style) : ReadingPart;
public sealed record ReadingBranch(string Condition, IReadOnlyList<ReadingPart> Then,
    IReadOnlyList<ReadingPart> Else) : ReadingPart;

public sealed record ReadingTemplate(string Key, IReadOnlySet<ReadingContext> Contexts,
    IReadOnlyDictionary<string, IReadOnlyList<ReadingPart>> Lines, string Fallback,
    IReadOnlyList<ReadingBinding> Fields, ReadingTerm? Defines, string? Reveal = null,
    bool Punctuation = false);

public sealed class ReadingTextCatalog
{
    public static ReadingTextCatalog Empty { get; } = new([], []);
    public IReadOnlyDictionary<string, ReadingTemplate> Entries { get; }
    public IReadOnlyDictionary<ReadingTerm, ReadingTemplate> Terms { get; }
    private readonly FrozenSet<string> _readers;
    private readonly FrozenDictionary<ReadingContext, ReadingBinding[]> _fields;

    // The catalog can contain thousands of static lines. Snapshot only distinct dynamic reads.
    public IReadOnlyList<ReadingBinding> FieldsFor(ReadingContext context) =>
        _fields.TryGetValue(context, out var fields) ? fields : [];

    public ReadingTextCatalog(IEnumerable<ReadingTemplate> entries, IEnumerable<string> readers)
    {
        Entries = entries.ToFrozenDictionary(e => e.Key, StringComparer.Ordinal);
        Terms = Entries.Values.Where(e => e.Defines != null).ToFrozenDictionary(e => e.Defines!);
        _readers = readers.ToFrozenSet(StringComparer.Ordinal);
        _fields = Enum.GetValues<ReadingContext>().ToFrozenDictionary(context => context,
            context => Entries.Values.Where(t => t.Contexts.Contains(context)).SelectMany(t => t.Fields)
                .DistinctBy(f => (f.Source, f.Key)).ToArray());
    }

    public string? DialogueKey(string script, string text)
    {
        if (!text.StartsWith("@text(", StringComparison.Ordinal) || !_readers.Contains(script.Split('/')[0]))
            return null;
        return text.EndsWith(')') ? text[6..^1] : "";
    }
}

public sealed record ReadingRun(string Text, ReadingStyle Style = ReadingStyle.Normal,
    ReadingTerm? Term = null, string? Icon = null, ReadingInspection? Inspection = null,
    GlyphMotion Motion = GlyphMotion.None)
{
    public ReadingType? Typography { get; init; }
}
public sealed record ReadingLine(ReadingLayout Layout, IReadOnlyList<ReadingRun> Runs, string Locale,
    string? Diagnostic = null)
{
    public bool Punctuation { get; init; }
    public string PlainText => string.Concat(Runs.Select(r => r.Text));

    // A value can end inside a combining sequence. Keep the first scalar's face,
    // motion and link for the complete cluster. Images are hard boundaries.
    public static IReadOnlyList<ReadingRun> WholeClusters(IReadOnlyList<ReadingRun> runs)
    {
        if (runs.Count < 2) return runs;
        List<ReadingRun>? fixedRuns = null;
        for (int first = 0; first < runs.Count;)
        {
            if (runs[first].Icon != null)
            {
                fixedRuns?.Add(runs[first]);
                first++;
                continue;
            }
            int end = first + 1;
            while (end < runs.Count && runs[end].Icon == null) end++;
            var joined = string.Concat(runs.Skip(first).Take(end - first).Select(r => r.Text));
            int offset = 0, pos = 0;
            for (int i = first; i < end; i++)
            {
                int start = pos;
                offset += runs[i].Text.Length;
                while (pos < offset) pos += System.Globalization.StringInfo.GetNextTextElementLength(joined, pos);
                if (pos != offset || pos - start != runs[i].Text.Length)
                {
                    fixedRuns ??= [.. runs.Take(i)];
                    if (pos > start) fixedRuns.Add(runs[i] with { Text = joined[start..pos] });
                }
                else fixedRuns?.Add(runs[i]);
            }
            first = end;
        }
        return fixedRuns?.AsReadOnly() ?? runs;
    }
}

// A binding lasts for one refresh. Hosts without rich text use the plain fallback.
public interface IReadingText
{
    ReadingLine Render(ReadingLayout layout, string locale = "", Func<int, bool>? hasGlyph = null);
    ReadingLine Render(ReadingLayout layout, string locale, Func<int, bool>? hasGlyph,
        Func<string, int, bool>? fontHasGlyph) => Render(layout, locale, hasGlyph);
}
