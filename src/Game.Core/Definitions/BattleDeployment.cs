using Game.Core.Model;

namespace Game.Core.Definitions;

// A complete deployment policy is inherited or replaced as a unit. Keys refer to party
// instances, not character templates. A binding reserves a PartyIndex, not a list offset.
public sealed record BattleDeployment(
    int? Minimum,
    int? Maximum,
    bool Duel,
    IReadOnlySet<string> Required,
    IReadOnlySet<string> Forbidden,
    IReadOnlyDictionary<string, int> Bindings,
    IReadOnlySet<GridPosition> ExcludedPositions,
    IReadOnlyList<BattlePlacement> Placements)
{
    public const int Width = 11;
    public const int Height = 4;
    public static bool OnBoard(GridPosition position) =>
        position.X is >= 0 and < Width && position.Y is >= 0 and < Height;

    // Check final positions after all overrides, so a swap never sees a transient collision.
    public BattleDefinition Arrange(BattleDefinition battle)
    {
        var participants = battle.Participants.ToArray();
        foreach (var change in Placements)
        {
            if ((uint)change.Participant >= (uint)participants.Length)
                throw new InvalidOperationException($"找不到参战项 {change.Participant}。");
            var original = participants[change.Participant];
            participants[change.Participant] = original with
            {
                Team = change.Team ?? original.Team,
                Position = change.Position ?? original.Position,
                Facing = change.Facing ?? original.Facing
            };
        }

        var occupied = new HashSet<GridPosition>();
        void Reserve(GridPosition position, bool fixedUnit)
        {
            if (!OnBoard(position) || !occupied.Add(position))
                throw new InvalidOperationException($"站位 ({position.X},{position.Y}) 越界或重复占格。");
            if (fixedUnit && ExcludedPositions.Contains(position))
                throw new InvalidOperationException($"固定或随机参战项占用禁格 ({position.X},{position.Y})。");
        }
        var slots = new HashSet<int>();
        foreach (var participant in participants)
        {
            if (participant.Team is not (1 or 2))
                throw new InvalidOperationException($"阵营 {participant.Team} 无效。");
            var named = !string.IsNullOrWhiteSpace(participant.CharacterId);
            if (named == participant.PartyIndex.HasValue)
                throw new InvalidOperationException("参战项应且仅应指定具名人物或出战位。");
            if (participant.PartyIndex is int slot && (slot < 0 || !slots.Add(slot)))
                throw new InvalidOperationException($"出战位 {slot} 为负或重复。");
            Reserve(participant.Position, named);
        }
        foreach (var random in battle.RandomParticipants) Reserve(random.Position, true);
        foreach (var (id, slot) in Bindings)
            if (!slots.Contains(slot)) throw new InvalidOperationException($"{id} 绑定的出战位 {slot} 不存在。");
        return battle with { Participants = Array.AsReadOnly(participants) };
    }
}

public sealed record BattlePlacement(int Participant, int? Team = null, GridPosition? Position = null, int? Facing = null);
