namespace Game.Core.Definitions;

// Durations use scene milliseconds, never battle ticks.
public sealed record PresentationTiming(
    bool AllowBattleSkip = false,
    int MoveStepMs = 300,
    int SkillNameMs = 100,
    int ImpactMs = 800,
    int FeedbackMs = 100,
    int RestMs = 200,
    int FloatStartMs = 100,
    int FloatSpacingMs = 400,
    int SpeechMs = 2000,
    int DialogueCps = 36,
    int AutoPageMs = 0)
{
    public static PresentationTiming Default { get; } = new();

    public void Validate()
    {
        if (MoveStepMs is < 0 or > 5000 || SkillNameMs < 0 || SkillNameMs > ImpactMs ||
            ImpactMs > 10000 || FeedbackMs is < 0 or > 5000 || RestMs is < 0 or > 5000)
            throw new FormatException("移动、反馈、休息须为 0–5000 ms；技能名须不晚于命中，二者须为 0–10000 ms。");
        if (FloatStartMs is < 0 or > 5000 || FloatSpacingMs is < 1 or > 5000 || SpeechMs is < 1 or > 30000)
            throw new FormatException("浮字首延迟须为 0–5000 ms，间隔 1–5000 ms，发言 1–30000 ms。");
        if (DialogueCps is < 1 or > 500 || AutoPageMs != 0 && AutoPageMs is < 100 or > 60000)
            throw new FormatException("对白每秒 1–500 字；自动翻页须为 0（关闭）或 100–60000 ms。");
    }
}
