using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model.Skills;
using Game.Core.Persistence;

namespace Game.Core.Battle;

public sealed partial class BattleUnit
{
    // A form's identity includes its parent. Equipment and borrowed skills already carry source keys.
    private IEnumerable<(string Key, SkillInstance Skill)> SeriesSkills()
    {
        IEnumerable<SkillInstance> Skills()
        {
            foreach (var art in Character.GetExternalSkills().Concat(Character.BorrowedSkills()))
            {
                yield return art;
                foreach (var form in art.GetFormSkills()) yield return form;
            }
            foreach (var art in Character.GetInternalSkills())
            {
                yield return art;
                foreach (var form in art.GetFormSkills()) yield return form;
            }
            foreach (var move in Character.GetBattleSpecialSkills()) yield return move;
        }
        foreach (var skill in Skills().Distinct())
            yield return ($"{skill.SourceKind}:{skill.SkillKind}:{skill.SourceSkillId.Length}:{skill.SourceSkillId}:{skill.SelectionKey}", skill);
    }

    public SeriesMember CaptureSeriesMember(SeriesCarryPolicy policy, IReadOnlyDictionary<string,string> sources)
    {
        var cooldowns = new Dictionary<string,int>(StringComparer.Ordinal);
        if (policy.Cooldowns)
            foreach (var (key, skill) in SeriesSkills())
                if (skill.CurrentCooldown > 0) cooldowns.Add(key, skill.CurrentCooldown);

        return new(Character.Id, Character.Definition.Id,
            policy.Hp ? Hp : null, policy.Mp ? Mp : null, policy.Rage ? Rage : null,
            policy.Cooldowns ? ItemCooldown : 0, cooldowns,
            policy.Uses ? new(_abilityUsageCounts) : [],
            policy.Limits ? _hpLimitDelta : 0, policy.Limits ? _mpLimitDelta : 0,
            policy.Buffs ? ActiveBuffs.Where(b => sources.ContainsKey(b.SourceUnitId))
                .Select(b => new SeriesBuff(b.Definition.Id, sources[b.SourceUnitId], b.Level,
                    b.RemainingTurns, b.TicksUntilRound, b.SkipPending)).ToArray() : []);
    }

    // Seed the new units before OnBattleStart. Rehydrate existing timers without grant/merge events.
    public void SeedSeriesMember(SeriesMember saved, IReadOnlyDictionary<string,string> destinations,
        IContentRepository content)
    {
        _hpLimitDelta = saved.HpLimit;
        _mpLimitDelta = saved.MpLimit;
        foreach (var (key, value) in saved.Uses) _abilityUsageCounts.Add(key, value);
        ItemCooldown = saved.ItemCooldown;
        if (saved.Cooldowns.Count != 0)
            foreach (var (key, skill) in SeriesSkills()) skill.CurrentCooldown = saved.Cooldowns.GetValueOrDefault(key);

        long serial = -saved.Buffs.Length;
        foreach (var b in saved.Buffs)
        {
            if (!destinations.TryGetValue(b.Source, out var source)) continue;
            var buff = new BattleBuffInstance(content.GetBuff(b.Id), b.Level, b.Turns, source, serial++);
            buff.ResumeClock(b.Ticks, b.Skip);
            _buffs.Add(buff);
        }
        InvalidateLocalBattleProjection();
    }

    // Wait for all allied auras before resolving either maximum.
    public void ApplySeriesResources(SeriesMember saved)
    {
        Hp = Math.Min(saved.Hp ?? MaxHp, MaxHp);
        Mp = Math.Min(saved.Mp ?? MaxMp, MaxMp);
        Rage = saved.Rage ?? 0;
    }
}
