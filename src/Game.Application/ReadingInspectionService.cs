using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Application;

// Only author-declared references become links. Lookups never use display text or search by name.
public interface IInspectableText : IReadingText
{
    bool IsCurrent { get; }
    ReadingLine? Describe(ReadingTerm term, string locale = "", Func<int, bool>? hasGlyph = null);
    ReadingLine? Describe(ReadingTerm term, string locale, Func<int, bool>? hasGlyph,
        Func<string, int, bool>? fontHasGlyph) => Describe(term, locale, hasGlyph);
}

public sealed partial class ReadingConditionFrame
{
    private bool CanReveal(ReadingTemplate target) => IsCurrent && target.Contexts.Contains(Context) &&
        (target.Reveal == null || TryEvaluate(target.Reveal, out var allowed, out _) && allowed);

    private bool CanReveal(ReadingTerm term) =>
        _session.ContentRepository.ReadingTexts.Terms.TryGetValue(term, out var target) && CanReveal(target);

    // A dialogue retains its public local arguments. Live state is recaptured for
    // descriptions; history must never fill a missing argument from the current game.
    private ReadingLine? Describe(ReadingTerm term, string locale, Func<int, bool>? hasGlyph,
        Func<string, int, bool>? fontHasGlyph)
    {
        if (!IsCurrent) return null;
        if (_publicPage || Context == ReadingContext.History) return Inspect(term, locale, hasGlyph, fontHasGlyph);
        var inputs = _values.Where(e => e.Key.Item1 == ReadingSource.Input && e.Value.HasValue)
            .ToDictionary(e => e.Key.Item2, e => e.Value!.Value, StringComparer.Ordinal);
        return _session.Conditions.Capture(Context, inputs).Inspect(term, locale, hasGlyph, fontHasGlyph);
    }

    public ReadingLine? Inspect(ReadingTerm term, string locale = "", Func<int, bool>? hasGlyph = null,
        Func<string, int, bool>? fontHasGlyph = null)
    {
        if (!_session.ContentRepository.ReadingTexts.Terms.TryGetValue(term, out var target) || !CanReveal(target))
            return null;
        var line = BindText(target.Key).Render(ReadingLayout.Hint, locale, hasGlyph, fontHasGlyph);
        return line.Diagnostic == null ? line : null;
    }

    // A replacement with the same buff ID is a new source. Only the published
    // F55 meter may supply text; never expose raw values when its tooltip is off.
    public ReadingLine? InspectMeter(BattleFeedbackFormatter feedback, BattleState battle,
        BattleUnit unit, BattleBuffInstance buff)
    {
        if (!IsCurrent || Context != ReadingContext.Game ||
            !ReferenceEquals(battle.TryGetUnit(unit.Id), unit) ||
            !ReferenceEquals(unit.TryGetBuff(buff.Definition.Id), buff) ||
            feedback.PublicBuffMeter(unit, buff.Definition.Id) is not { } text) return null;
        return new(ReadingLayout.Hint, [new(text)], "");
    }

    // F54 rows already incorporate F53's formatting and the source item's current ownership.
    public ReadingLine? InspectRow(InfoIdentity identity, Func<IReadOnlyList<InfoRow>> currentRows)
    {
        if (!IsCurrent || Context != ReadingContext.Game) return null;
        var matches = currentRows().Where(r => r.Identity == identity).Take(2).ToArray();
        return matches is [var row] && IsCurrent
            ? new(ReadingLayout.Hint, [new(row.Detail)], "") : null;
    }
}
