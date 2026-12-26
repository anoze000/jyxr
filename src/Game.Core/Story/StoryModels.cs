namespace Game.Core.Story;

public sealed record StoryScript(IReadOnlyList<Segment> Segments);

public sealed record Segment(
    string Name,
    IReadOnlyList<StoryStep> Steps);

public abstract record StoryStep;

public sealed record DialogueStep(
    string Speaker,
    string Text) : StoryStep;

public sealed record CommandStep(
    ParsedCall Call) : StoryStep;

public sealed record SetVariableStep(
    string Target,
    ParsedExpression Value) : StoryStep;

public sealed record DeleteVariableStep(
    string Target) : StoryStep;

public enum StoryOutcome
{
    Completed,
    Defeated,
    GameCompleted,
    MainMenu,
    StateReplaced,
}

public readonly record struct StoryCommandResult(string? JumpTarget, StoryOutcome? Outcome = null)
{
    // A durable task boundary exits the script without marking the interrupted segments complete.
    public bool Suspended { get; init; }
    public static StoryCommandResult Suspend() => new(null) { Suspended = true };

    public static StoryCommandResult None { get; } = new(null);

    public static StoryCommandResult End(StoryOutcome outcome) => new(null, outcome);

    public static StoryCommandResult Jump(string target)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(target);
        return new StoryCommandResult(target);
    }
}

public sealed record JumpStep(
    string Target) : StoryStep;

public sealed record CallStep(
    string Target) : StoryStep;

public sealed record ReturnStep : StoryStep;

public sealed record ChoiceStep(
    ChoicePrompt Prompt,
    IReadOnlyList<ChoiceBlock> Blocks,
    ChoiceStyle Style = ChoiceStyle.Regular) : StoryStep;

public enum ChoiceStyle
{
    Regular,
    Bold,
}

public sealed record ChoicePrompt(
    string Speaker,
    string Text);

public abstract record ChoiceBlock;

public sealed record ChoiceOptionsBlock(
    IReadOnlyList<ChoiceOption> Options) : ChoiceBlock;

public sealed record ChoiceBranchBlock(
    IReadOnlyList<ChoiceBranchCase> Cases,
    IReadOnlyList<ChoiceOption>? Fallback) : ChoiceBlock;

public sealed record ChoiceBranchCase(
    ParsedExpression When,
    IReadOnlyList<ChoiceOption> Options);

public sealed record ChoiceOption(
    string Text,
    ParsedExpression? When,
    IReadOnlyList<StoryStep> Steps);

public sealed record BattleStep(
    string BattleId,
    IReadOnlyDictionary<BattleOutcome, IReadOnlyList<StoryStep>> Outcomes) : StoryStep
{
    public bool IsEntry { get; init; }
    public ParsedExpression? CountOverride { get; init; }
    public ParsedExpression? FirstEntry { get; init; }
    public string? ResultVariable { get; init; }
}

// Map actions point to story segments; inline battle blocks contain steps instead.
public sealed record BattleEncounterDefinition(string BattleId, string WinStoryId, string LoseStoryId)
{
    public BattleResultProjection Project(BattleOutcome outcome) => outcome switch
    {
        BattleOutcome.Win => new(WinStoryId, false),
        BattleOutcome.Lose => new(LoseStoryId, LoseStoryId.Length == 0),
        _ => throw new StoryRuntimeException($"Battle '{BattleId}' has no map outcome for '{outcome}'."),
    };
}

public readonly record struct BattleResultProjection(string StoryId, bool EndGame);

public sealed record BranchStep(
    IReadOnlyList<BranchCase> Cases,
    IReadOnlyList<StoryStep>? Fallback) : StoryStep;

public sealed record BranchCase(
    ParsedExpression When,
    IReadOnlyList<StoryStep> Steps);

public enum BattleOutcome
{
    Win,
    Lose,
    Timeout,
    Cancel,
    Draw,
    Surrender,
}
