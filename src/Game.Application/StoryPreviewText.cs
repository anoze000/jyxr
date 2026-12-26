using Game.Core.Definitions;

namespace Game.Application;

// These strings contain only disclosed facts. Never store an action, a frame or an RNG in a history snapshot.
internal sealed record PublicPreview(string? Cost, string? Time, string? Requirement, string? Check,
    string? Risk, string? Outcome, string? Failure, CheckDisclosure Detail, PreviewNote? Note)
{
    internal TaskForecast? Forecast { get; init; }
    internal bool CanAdjust { get; init; }
    internal static readonly PublicPreview Empty = new(null, null, null, null, null, null, null,
        CheckDisclosure.Hidden, null);

    internal static PublicPreview Project(PreviewDisplay? show, ReadingConditionFrame frame,
        StoryPreviewAction? action, CheckDisclosure preference, DataText display = default)
    {
        if (show == null || !show.Visible.Select(frame.Evaluate)) return Empty;
        var note = show.Note.Select(frame.Evaluate);
        if (action == null) return Empty with { Note = note };
        var order = action.Order;
        var costs = new List<string>();
        var gains = new List<string>();
        bool Reveal(ButtonChoice<bool> flag) => flag.Select(frame.Evaluate);
        if (Reveal(show.Cost))
        {
            int silver = order is { Payable: true } ? order.Row.Silver : action.Fee;
            if (silver > 0) costs.Add(display.Ui("choice.pay", silver));
            if (order is { Payable: true, Row.Cost: > 0 }) costs.Add(display.Ui("choice.consume", display.Name(order.Material!), order.Row.Cost));
        }
        string? time = Reveal(show.Time) && action.Slots > 0 ? display.Ui("choice.hours", action.Slots) : null;
        string? requirement = Reveal(show.Requirement) ? action.Blocked switch
        {
            "funds" => display.Ui("choice.funds"), "material" => display.Ui("choice.material"), "full" => display.Ui("choice.full"),
            "replayed" => display.Ui("choice.replayed"), "limit" => display.Ui("choice.limit_reached"), "clock" => display.Ui("choice.clock"),
            "requirement" => null, null => null, _ => display.Ui("choice.blocked")
        } : null;
        var cap = action.Rule.Check == null ? CheckDisclosure.Hidden : show.Check.Select(frame.Evaluate);
        var detail = (CheckDisclosure)Math.Min((int)cap, Math.Clamp((int)preference, 0, 3));
        string? check = null;
        if (detail != CheckDisclosure.Hidden && action.Rule.Check is { } test)
        {
            check = test.Name;
            if (detail >= CheckDisclosure.Band)
            {
                if (action.Chance is int n)
                    check += " · " + (detail == CheckDisclosure.Exact ? display.Ui("choice.chance", n) :
                        display.Ui(n switch { 0 => "choice.lose", < 35 => "choice.low", < 70 => "choice.medium",
                            < 100 => "choice.high", _ => "choice.win" }));
                else check += " · " + display.Ui(action.Met == true ? "choice.met" : "choice.unmet");
            }
        }
        if (Reveal(show.Outcome))
        {
            if (order is { Payable: true })
            {
                var r = order.Row;
                if (r.Count < r.Requested) gains.Add(display.Ui("choice.count", r.Count, r.Requested));
                if (r.Yield > 0) gains.Add(display.Ui("choice.item", display.Name(order.Product!), r.Yield));
                if (r.Hp > 0) gains.Add(display.Ui("choice.hp", r.Hp));
                if (r.Mp > 0) gains.Add(display.Ui("choice.mp", r.Mp));
            }
            else if (action.Success > 0 && action.Chance != 0) gains.Add(display.Ui("choice.silver", action.Success));
        }
        string? failure = null;
        if (Reveal(show.Risk) && action.Chance is < 100)
            failure = action.Failure > 0 ? display.Ui("choice.silver", action.Failure) : display.Ui("choice.empty");
        return new PublicPreview(Join(costs), time, requirement, check, failure == null ? null : display.Ui("choice.failure", failure),
            Join(gains), failure, detail, note) { CanAdjust = cap != CheckDisclosure.Hidden };
    }

    private static string? Join(List<string> parts) => parts.Count == 0 ? null : string.Join("，", parts);

    internal string? Receipt(bool passed, DataText display)
    {
        var parts = new[] { Cost, Time, passed ? Outcome : Failure }.OfType<string>();
        var text = string.Join("，", parts);
        return text.Length == 0 ? null : display.Ui("choice.actual", text);
    }

    internal StoryPreviewText? Bind(ReadingConditionFrame frame, bool uncertain, DataText display)
    {
        var runs = new List<ReadingRun>();
        void Line(string? text, ReadingStyle style)
        {
            if (text == null) return;
            if (runs.Count != 0) runs.Add(new("\n"));
            runs.Add(new(text, style));
        }
        Line(Requirement, ReadingStyle.Warning);
        Line(Cost, ReadingStyle.Emphasis);
        Line(Time, ReadingStyle.Normal);
        Line(Forecast?.Text, Forecast?.Late == true ? ReadingStyle.Warning : ReadingStyle.Emphasis);
        Line(Check, ReadingStyle.Emphasis);
        Line(Risk, ReadingStyle.Warning);
        if (Outcome != null) Line(display.Ui(uncertain ? "choice.success" : "choice.estimate", Outcome), ReadingStyle.Positive);
        Line(Note?.Phrase, ReadingStyle.Normal);
        var template = Note?.Template is { } key ? frame.BindText(key) as IInspectableText : null;
        return runs.Count == 0 && template == null ? null : new(runs, template, display.Locale);
    }
}

internal sealed class StoryPreviewText(IReadOnlyList<ReadingRun> facts, IInspectableText? note, string language) : IInspectableText
{
    public bool IsCurrent => note?.IsCurrent ?? true;
    public ReadingLine? Describe(ReadingTerm term, string locale = "", Func<int, bool>? hasGlyph = null) =>
        Describe(term, locale, hasGlyph, null);
    public ReadingLine? Describe(ReadingTerm term, string locale, Func<int, bool>? hasGlyph,
        Func<string, int, bool>? fontHasGlyph) =>
        note?.Describe(term, locale.Length == 0 ? language : locale, hasGlyph, fontHasGlyph);

    public ReadingLine Render(ReadingLayout layout, string locale = "", Func<int, bool>? hasGlyph = null) =>
        Render(layout, locale, hasGlyph, null);
    public ReadingLine Render(ReadingLayout layout, string locale, Func<int, bool>? hasGlyph,
        Func<string, int, bool>? fontHasGlyph)
    {
        if (locale.Length == 0) locale = language;
        var runs = facts.ToList();
        if (note?.Render(ReadingLayout.Hint, locale, hasGlyph, fontHasGlyph) is { } extra)
        {
            if (runs.Count != 0) runs.Add(new("\n"));
            runs.AddRange(extra.Runs);
        }
        return new(layout, runs, locale);
    }
}
