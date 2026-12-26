using System.Collections.Frozen;

namespace Game.Core.Definitions;

public enum CheckDisclosure { Hidden, Name, Band, Exact }
public enum PreviewPlacement { Hover, Inline, Both }
public sealed record PreviewNote(string? Phrase, string? Template);
public sealed record PreviewExchange(string Table, ButtonChoice<int> Level, int Quantity, string Actor, string Once);
public sealed record PreviewCheck(string Name, ButtonChoice<int>? Chance, string? Condition);
public sealed record OptionAction(string Result, PreviewExchange? Exchange, ButtonChoice<int> Slots,
    ButtonChoice<int> Fee, PreviewCheck? Check, ButtonChoice<int> SuccessSilver, ButtonChoice<int> FailureSilver);
public sealed record PreviewDisplay(ButtonChoice<bool> Visible, ButtonChoice<bool> Cost, ButtonChoice<bool> Time,
    ButtonChoice<bool> Requirement, ButtonChoice<CheckDisclosure> Check, ButtonChoice<bool> Risk,
    ButtonChoice<bool> Outcome, ButtonChoice<PreviewNote?> Note, PreviewPlacement Placement, int DelayMs, bool Panel)
{
    public string? Delivery { get; init; }
    public ButtonChoice<bool>? Reminders { get; init; }
}
public sealed record StoryPreview(string Button, OptionAction? Action, PreviewDisplay? Show);

// A definition applies to a button only within the declaring story package.
public sealed class StoryPreviewCatalog(IEnumerable<(string Owner, StoryPreview Preview)> entries)
{
    public static StoryPreviewCatalog Empty { get; } = new([]);
    private readonly FrozenDictionary<(string Owner, string Button), StoryPreview> _definitions =
        entries.ToFrozenDictionary(e => (e.Owner, e.Preview.Button), e => e.Preview);
    public StoryPreview? Find(string owner, string button) => _definitions.GetValueOrDefault((owner, button));
}
