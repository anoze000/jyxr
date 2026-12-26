using Game.Core.Battle;
using System.Collections.Frozen;
using Game.Core.Model.Skills;

namespace Game.Core.Definitions;

public enum SoundChannel { Music, Sfx, Voice }
public enum SoundEvent
{
    Menu, Map, Shop, Battle, Dialogue, Speech,
    Cast, Impact, Finish, Damaged, Healed, DamageAbsorbed, HpIntervened, UnitDefeated, UnitRevived,
    BuffApplied, BuffRemoved, BuffResisted, ItemUsed, Rested
}

public readonly record struct SoundContext(SoundEvent Event, string? Actor = null, string? Detail = null,
    SkillKind? Kind = null, string? Line = null)
{
    public static SoundContext? FromFact(BattleFact fact, string? actor) => fact.Kind switch
    {
        BattleFactKind.SkillCast when fact.SkillCast is { } cast =>
            new(SoundEvent.Cast, actor, cast.ResolvedSkillId, cast.ResolvedSkillKind),
        BattleFactKind.BuffApplied => new(SoundEvent.BuffApplied, actor, fact.Detail),
        BattleFactKind.BuffRemoved => new(SoundEvent.BuffRemoved, actor, fact.Detail),
        BattleFactKind.BuffResisted => new(SoundEvent.BuffResisted, actor, fact.Detail),
        BattleFactKind.Damaged => new(SoundEvent.Damaged, actor),
        BattleFactKind.Healed => new(SoundEvent.Healed, actor),
        BattleFactKind.DamageAbsorbed => new(SoundEvent.DamageAbsorbed, actor),
        BattleFactKind.HpIntervened => new(SoundEvent.HpIntervened, actor),
        BattleFactKind.UnitDefeated => new(SoundEvent.UnitDefeated, actor),
        BattleFactKind.UnitRevived => new(SoundEvent.UnitRevived, actor),
        BattleFactKind.Rested => new(SoundEvent.Rested, actor),
        BattleFactKind.ItemUsed => new(SoundEvent.ItemUsed, actor),
        _ => null
    };
}

public sealed record SoundBinding(SoundContext Match, SoundChannel Channel, IReadOnlyList<string> Tracks,
    int Plays, int DelayMs, bool Restart);

public sealed class SoundCatalog
{
    public static SoundCatalog Empty { get; } = new([]);
    private readonly Dictionary<(SoundContext, SoundChannel), SoundBinding> _rows;
    public bool Enabled => _rows.Count != 0;
    public IReadOnlySet<string> VoiceKeys { get; }

    public SoundCatalog(IEnumerable<SoundBinding> bindings)
    {
        _rows = bindings.ToDictionary(row => (row.Match, row.Channel));
        VoiceKeys = _rows.Values.Where(row => row.Channel == SoundChannel.Voice)
            .Select(row => row.Tracks[0]).ToFrozenSet(StringComparer.Ordinal);
    }

    // A named skill/status wins over an actor-wide rule. Channels match independently.
    public SoundBinding? Resolve(SoundContext context, SoundChannel channel)
    {
        if (!Enabled) return null;
        if (_rows.TryGetValue((context, channel), out var hit)) return hit;
        if (context.Line != null)
        {
            if (_rows.TryGetValue((context with { Detail = null }, channel), out hit)) return hit;
            context = context with { Line = null };
            if (_rows.TryGetValue((context, channel), out hit)) return hit;
        }
        if (context.Detail != null)
        {
            if (_rows.TryGetValue((context with { Actor = null }, channel), out hit)) return hit;
            if (_rows.TryGetValue((new(context.Event, context.Actor), channel), out hit)) return hit;
        }
        return _rows.GetValueOrDefault((new(context.Event), channel));
    }
}
