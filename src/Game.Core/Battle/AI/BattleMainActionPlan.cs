using Game.Core.Model;

namespace Game.Core.Battle;

public enum BattleMainActionKind
{
    CastSkill,
    Rest,
    UseItem,
    End,
}

public sealed record BattleMainActionPlan(
    BattleMainActionKind Kind,
    string? SkillId = null,
    GridPosition? TargetPosition = null)
{
    public long? EntryNumber { get; init; }

    public static BattleMainActionPlan UseItem(long entry, GridPosition center) =>
        new(BattleMainActionKind.UseItem, TargetPosition: center) { EntryNumber = entry };

    public static BattleMainActionPlan CastSkill(string skillId, GridPosition targetPosition)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        return new BattleMainActionPlan(BattleMainActionKind.CastSkill, skillId, targetPosition);
    }

    public static BattleMainActionPlan Rest() => new(BattleMainActionKind.Rest);
}
