namespace Game.Core.Story;

public abstract record StoryEvent;

public sealed record StoryEndedEvent(StoryOutcome Outcome) : StoryEvent;

public sealed record SegmentStartedEvent(
    string SegmentId) : StoryEvent;

public sealed record SegmentCompletedEvent(
    string SegmentId) : StoryEvent;

public sealed record DialogueReadyEvent(
    DialogueContext Dialogue) : StoryEvent;

public sealed record CommandExecutedEvent(
    string Name,
    IReadOnlyList<ExpressionValue> Args) : StoryEvent;

public sealed record VariableAssignedEvent(
    string Name,
    ExpressionValue Value) : StoryEvent;

public sealed record VariableDeletedEvent(
    string Name) : StoryEvent;

public sealed record ChoiceOfferedEvent(
    ChoiceContext Choice) : StoryEvent;

public sealed record ChoiceResolvedEvent(
    ChoiceContext Choice,
    int SelectedIndex) : StoryEvent;

public sealed record BattleStartedEvent(
    BattleContext Battle) : StoryEvent;

public sealed record BattleResolvedEvent(
    BattleContext Battle,
    BattleOutcome Outcome) : StoryEvent
{
    public Definitions.BattleSettlementReference? Settlement { get; init; }
}

public sealed record JumpEvent(
    string Target) : StoryEvent;

public sealed record DialogueContext(
    string Speaker,
    string Text)
{
    public Definitions.IReadingText? Reading { get; init; }
    public string? SpeakerLabel { get; init; }
    public string? LineKey { get; init; }
    public string? SubtitleLocale { get; init; }
}

public interface IStoryOptionFeedback
{
    void ShowReceipt(string text);
}

public sealed record ChoiceContext(
    string PromptSpeaker,
    string PromptText,
    IReadOnlyList<ChoiceOptionView> Options,
    ChoiceStyle Style = ChoiceStyle.Regular)
{
    public IStoryOptionPage? Page { get; init; }
    public string? SpeakerLabel { get; init; }
    public int? CancelIndex { get; init; }
}

// Index always identifies a source branch, including after filtering or renumbering.
public sealed record StoryOptionRow(int Index, string? Key, string Text, bool Enabled, bool Cancel,
    Definitions.IReadingText? Label = null, Definitions.ButtonHint? Hint = null, Definitions.IReadingText? Help = null)
{
    public long Revision { get; init; }
    public Definitions.IReadingText? Summary { get; init; }
    public bool AdjustableCheck { get; init; }
}

public interface IStoryCheckDetail
{
    Definitions.CheckDisclosure Detail { get; set; }
}

public interface IStoryOptionPage
{
    bool IsCurrent { get; }
    IReadOnlyList<StoryOptionRow> Refresh();
}

/// <param name="Index">Opaque source option index that the host must return when this option is selected.</param>
/// <param name="Text">Option text presented to the player.</param>
public sealed record ChoiceOptionView(
    int Index,
    string Text);

public sealed record BattleContext(
    string BattleId,
    IReadOnlyList<BattleOutcome> AvailableOutcomes)
{
    public string? EntryId { get; init; }
    public Definitions.BattleInstance? Instance { get; init; }
}
