using Game.Core.Battle;
using Game.Core.Model.Skills;

namespace Game.Core.Definitions;

public enum BattlePose { Idle, Move, Attack, Hit }
public enum VisualMoment { Cast, Impact, Finish }
public enum VisualAnchor { Caster, Cells, Board }
public enum VisualDirection { Facing, Left, Right }

// A frame reference is separate from the character model and never changes the game state.
public sealed record VisualClip(string Key, string Action, VisualDirection Direction, bool Mirror,
    int X, int Y, int Layer)
{
    public IEnumerable<(string Direction, bool Flip)> Candidates(BattleFacing facing)
    {
        bool left = Direction == VisualDirection.Left ||
            Direction == VisualDirection.Facing && facing == BattleFacing.Left;
        yield return (left ? "left" : "right", false);
        if (Mirror) yield return (left ? "right" : "left", true);
    }
}

public sealed record PoseBinding(string Actor, BattlePose Pose, string? Buff, int Priority, VisualClip Clip);
public sealed record CastVisual(SkillKind Kind, string Skill, VisualMoment Moment, VisualAnchor Anchor, VisualClip Clip);

public sealed class BattleVisualCatalog
{
    public static BattleVisualCatalog Empty { get; } = new([], []);
    private readonly Dictionary<string, PoseBinding[]> _actors;
    private readonly Dictionary<(SkillKind, string), IReadOnlyList<CastVisual>> _skills;
    public bool Enabled => _actors.Count != 0 || _skills.Count != 0;

    public BattleVisualCatalog(IEnumerable<PoseBinding> actors, IEnumerable<CastVisual> skills)
    {
        _actors = actors.GroupBy(x => x.Actor).ToDictionary(g => g.Key, g => g
            .OrderByDescending(x => x.Buff != null).ThenByDescending(x => x.Priority)
            .ThenBy(x => x.Buff, StringComparer.Ordinal).ToArray());
        _skills = skills.GroupBy(x => (x.Kind, x.Skill)).ToDictionary(g => g.Key,
            g => (IReadOnlyList<CastVisual>)Array.AsReadOnly(g.OrderBy(x => x.Clip.Layer).ToArray()));
    }

    public ActorVisual? Resolve(BattleUnit unit)
    {
        if (!_actors.TryGetValue(unit.Character.Definition.Id, out var rows)) return null;
        // A temporary form with only idle artwork must not briefly show the base
        // character when it moves or takes damage.
        var form = rows.FirstOrDefault(x => x.Buff != null && unit.HasBuff(x.Buff))?.Buff;
        VisualClip? Find(BattlePose pose) => rows.FirstOrDefault(x => x.Buff == form && x.Pose == pose)?.Clip;
        return new(form, Find(BattlePose.Idle), Find(BattlePose.Move), Find(BattlePose.Attack), Find(BattlePose.Hit));
    }

    public IReadOnlyList<CastVisual> Resolve(BattleSkillCastInfo cast) =>
        _skills.GetValueOrDefault((cast.ResolvedSkillKind, cast.ResolvedSkillId)) ?? [];
}

public sealed record ActorVisual(string? Form, VisualClip? Idle, VisualClip? Move,
    VisualClip? Attack, VisualClip? Hit)
{
    public VisualClip? For(BattlePose action) => action switch
    {
        BattlePose.Move => Move, BattlePose.Attack => Attack, BattlePose.Hit => Hit, _ => Idle
    };
}
