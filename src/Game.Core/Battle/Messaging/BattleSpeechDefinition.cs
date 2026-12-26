using System.Text.Json.Serialization;
using Game.Core;
using Game.Core.Abstractions;
using Game.Core.Affix;

namespace Game.Core.Battle;

public enum BattleSpeechSpeaker
{
    [JsonStringEnumMemberName("owner")]
    Owner,
    [JsonStringEnumMemberName("source")]
    Source,
    [JsonStringEnumMemberName("target")]
    Target
}

public sealed record BattleSpeechDefinition
{
    public BattleSpeechSpeaker Speaker { get; init; } = BattleSpeechSpeaker.Owner;
    public required IReadOnlyList<string> Lines { get; init; }
    public double Chance { get; init; } = 1d;
}

public static class BattleSpeechRuntime
{
    public static string? TryPickLine(BattleSpeechDefinition? speech, IRandomService random) =>
        TryPickLine(speech, random, out _);

    internal static string? TryPickLine(BattleSpeechDefinition? speech, IRandomService random, out int index)
    {
        index = -1;
        ArgumentNullException.ThrowIfNull(random);
        if (speech is null || speech.Lines.Count == 0)
        {
            return null;
        }

        if (!Probability.RollChance(random, speech.Chance))
        {
            return null;
        }

        index = speech.Lines.Count == 1 ? 0 : random.NextInt(0, speech.Lines.Count);
        var line = speech.Lines[index];
        return string.IsNullOrWhiteSpace(line)
            ? null
            : line;
    }

    public static void TryEmit(
        BattleState state,
        BattleUnit? speaker,
        string? text,
        HookTiming? timing = null) => Emit(state, speaker, text, timing, null);

    internal static void Emit(BattleState state, BattleUnit? speaker, string? text, HookTiming? timing,
        BattleTextSource? source)
    {
        ArgumentNullException.ThrowIfNull(state);

        if (speaker is null || !speaker.IsAlive || string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        if (state.CurrentAction is not null &&
            !state.CurrentAction.TryRegisterSpeech(speaker.Id))
        {
            return;
        }

        state.AddMessage(new BattleCue(
            BattleCueKind.SpeechRequested,
            speaker.Id,
            timing,
            speech: new BattleSpeechCue(text)) { TextSource = source });
    }

}
