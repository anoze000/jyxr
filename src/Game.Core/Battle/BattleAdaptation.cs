using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed record BattleAdaptationReceipt(long Action, string Actor, string Kind, string Source, string? Talent);

public sealed partial class BattleState
{
    private BattleAdaptation? Adaptation => RuleSettings.Instance?.Entry.Parameters.Adaptation;
    private Dictionary<BattleUnit, CharacterInstance>? _originals;
    private List<BattleAdaptationReceipt>? _adaptations;
    private Dictionary<BattleUnit, Dictionary<SkillInstance,int>>? _knownLevels;
    private Dictionary<BattleUnit, HashSet<string>>? _knownTalents;
    public IReadOnlyList<BattleAdaptationReceipt> Adaptations =>
        _adaptations?.AsReadOnly() ?? (IReadOnlyList<BattleAdaptationReceipt>)[];

    internal bool InTemporaryForm(BattleUnit unit) => _originals?.ContainsKey(unit) == true;
    internal bool MayMirror(BattleUnit unit, string skill) =>
        Adaptation is { MirrorSkill: { } id } policy && skill == id && MatchesCombatant(unit,policy.Actor) &&
        RuleSettings.DeployedMemberUnits is { } members && !members.Contains(unit.Id) && !InTemporaryForm(unit);

    internal void ApplyMirror(BattleUnit actor, GridPosition center)
    {
        var enemy = GetUnitAt(center);
        if (enemy == null || !enemy.IsAlive || !AreEnemies(actor,enemy))
            enemy = GetLivingUnits().Where(u => AreEnemies(actor,u)).MaxBy(u => u.GetStat(StatType.Attack));
        if (enemy == null) return;
        var basis = actor.Character;
        var sample = enemy.Character;
        var copy = new CharacterInstance
        {
            Id = basis.Id, Definition = basis.Definition, Name = basis.Name, Portrait = basis.Portrait,
            UsesDefinitionName = basis.UsesDefinitionName, Model = basis.Model, GrowTemplateId = basis.GrowTemplateId
        };
        copy.SetGender(basis.Gender);
        copy.SetLevel(basis.Level);
        copy.SetAiType(basis.AiType);
        foreach (var (stat,value) in basis.BaseStats) copy.BaseStats[stat] = value;
        copy.SpecialSkills.AddRange(basis.SpecialSkills.Select(s =>
            new SpecialSkillInstance(s.Definition,copy,s.IsActive){ CurrentCooldown = s.CurrentCooldown }));
        copy.UnlockedTalents.AddRange(sample.UnlockedTalents);
        foreach (var s in sample.ExternalSkills)
            copy.ExternalSkills.Add(new(s.Definition,copy,s.IsActive,s.DisabledFormSkillIds){ Level = s.Level });
        foreach (var s in sample.InternalSkills)
            copy.InternalSkills.Add(new(s.Definition,copy,s.DisabledFormSkillIds){ Level = s.Level });
        copy.EquipInternalSkill(sample.EquippedInternalSkillId);
        var factory = new EquipmentInstanceFactory();
        foreach (var worn in sample.EquippedItems.Values)
        {
            var equipment = factory.Copy(worn);
            equipment.PracticeExperience = worn.PracticeExperience;
            copy.AddEquipmentInstance(equipment);
        }
        copy.RebuildSnapshot();
        (_originals ??= []).Add(actor,basis);
        actor.BindTemporaryForm(copy);
        _knownLevels?.Remove(actor);
        _knownTalents?.Remove(actor);
        (_adaptations ??= []).Add(new(ActionSerial,actor.Id,"mirror",enemy.Id,null));
    }

    internal void RestoreForms()
    {
        if (_originals == null) return;
        foreach (var (actor,original) in _originals) actor.BindTemporaryForm(original);
        _originals = null;
    }

    private static IEnumerable<SkillInstance> Observed(BattleUnit unit) =>
        unit.Character.InternalSkills.Cast<SkillInstance>().Concat(unit.Character.ExternalSkills);

    private static HashSet<string> ActiveGrants(BattleUnit unit)
    {
        var talents = unit.Character.CandidateTalents;
        var ids = talents.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        ids.ExceptWith(talents.SelectMany(t => t.ReplaceTalentIds));
        return ids;
    }

    internal void ObserveSkillLevels()
    {
        if (Adaptation is not { Refresh: true } policy) return;
        _knownLevels = Units.Where(u => MatchesCombatant(u,policy.Actor)).ToDictionary(u => u,
            u => Observed(u).ToDictionary(s => s,s => s.Level));
        _knownTalents = _knownLevels.Keys.ToDictionary(u => u,ActiveGrants);
    }

    internal void RefreshForAction(BattleUnit unit, BattleBuffResolver buffs)
    {
        if (_knownLevels == null || Adaptation is not { } policy || !MatchesCombatant(unit,policy.Actor)) return;
        var prior = _knownLevels.GetValueOrDefault(unit);
        var active = ActiveGrants(unit);
        var previous = _knownTalents!.GetValueOrDefault(unit);
        _knownTalents![unit] = active;
        var current = Observed(unit).ToDictionary(s => s,s => s.Level);
        _knownLevels[unit] = current;
        if (prior != null)
        {
            string? trigger = null, granted = null;
            // The normal skill progression already applied its stats. Coalesce the newly eligible
            // sources in one action, without awarding experience or running battle-start hooks again.
            foreach (var skill in Observed(unit))
            {
                if (!prior.TryGetValue(skill,out int before) || before >= skill.Level) continue;
                var entries = skill is InternalSkillInstance inner
                    ? inner.Definition.Affixes : ((ExternalSkillInstance)skill).Definition.Affixes;
                foreach (var item in entries)
                {
                    if (item.MinimumLevel <= before || item.MinimumLevel > skill.Level ||
                        item.RequiresEquippedInternalSkill && skill is not InternalSkillInstance { IsEquipped: true } ||
                        item.Effect is not GrantTalentAffix grant ||
                        previous?.Contains(grant.TalentId) == true || !active.Contains(grant.TalentId)) continue;
                    trigger = skill.Id;
                    granted = grant.TalentId;
                    break;
                }
                if (trigger != null) break;
            }
            if (trigger != null)
            {
                unit.Character.RebuildSnapshot();
                unit.ClampResourcesToLimits();
                (_adaptations ??= []).Add(new(ActionSerial,unit.Id,"refresh",trigger,granted));
            }
        }
        if (policy.CleanTarget != null)
            foreach (var target in GetLivingUnits().Where(t => MatchesCombatant(t,policy.CleanTarget)).ToArray())
                buffs.Remove(this,unit,target,b => b.Definition.Id == policy.CleanBuff,HookTiming.BeforeActionStart);
        if (policy.SelfBuff != null)
            buffs.Remove(this,unit,unit,b => b.Definition.Id == policy.SelfBuff,HookTiming.BeforeActionStart);
    }
}
