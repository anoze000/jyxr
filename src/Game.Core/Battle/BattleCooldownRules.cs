using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// The natural cadence and each unit's action credit are separate clocks.
public sealed record CooldownClock(string Id, int Interval = 50, bool IncludeInternal = true,
    long? ThroughTick = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public int Period => Interval is >= 10 and <= 100 ? Interval : BattleBuffInstance.TimelineTicksPerRound;
}

public sealed record EarlyCooldown(string Id, RuleSource Source, int Credit, string Actor = "");

public sealed record CooldownEffect(string Scope, int? Amount = null, string? Skill = null,
    string? Group = null, string[]? Names = null) : BattleEffectDefinition
{
    public bool IsValid() => Amount is not <= 0 &&
        (Names == null || Names.All(s => !string.IsNullOrWhiteSpace(s) && s.Trim() == s)) &&
        Scope switch
        {
            "selected" => Skill == null && Group == null && Names == null,
            "skill" => !string.IsNullOrWhiteSpace(Skill) && Group == null && Names == null,
            "group" => !string.IsNullOrWhiteSpace(Group) && Skill == null && Names == null,
            "external" or "externalForms" or "byParent" or "internalAndSpecial" or "all" =>
                Skill == null && Group == null,
            _ => false
        };
}

public sealed record CooldownReceipt(string Reason, IReadOnlyList<SkillCooldownChange> Skills,
    int ItemBefore, int ItemAfter, int Credit = 0, int Remainder = 0);

public sealed partial class BattleState
{
    // These belong to the battlefield, not the shared character, save or a particular life.
    private Dictionary<BattleUnit, (long Tick, int Credit)>? _early;
    private Dictionary<SkillInstance, int>? _forecastCooldowns;
    internal CooldownClock? CooldownClock { get; private set; }

    private void BindClock(BattleUnit unit)
    {
        if (unit.Character.Definition.Rules?.CooldownClock is not { } clock) return;
        if (CooldownClock != null && CooldownClock != clock)
            throw new InvalidOperationException("本场战斗有冲突的冷却时钟。");
        CooldownClock = clock;
    }

    internal void EarnEarlyCooldown(BattleUnit unit)
    {
        if (unit.Character.Definition.Rules?.EarlyCooldowns is not { Count: > 0 } sources ||
            CooldownClock?.ThroughTick is long end && Tick > end) return;
        _early ??= [];
        var (previous, remainder) = _early.GetValueOrDefault(unit);
        var elapsed = Tick - previous;
        const int standard = BattleBuffInstance.TimelineTicksPerRound;
        int available = 0;
        if (elapsed is >= 0 and < standard)
            foreach (var source in sources)
                if (source.Source.Match(unit.Character, unit) != null)
                    available = Math.Min(standard, available + source.Credit);
        int credit = (int)Math.Min(available, Math.Max(0, standard - elapsed));
        remainder += credit;
        bool earned = remainder >= standard;
        if (earned) remainder -= standard;
        _early[unit] = (Tick, remainder);
        if (credit == 0) return;

        var changes = new List<SkillCooldownChange>();
        int before = unit.ItemCooldown;
        if (earned)
        {
            foreach (var skill in CooldownSkills(unit, early: true).Distinct())
                Reduce(unit, skill, 1, changes);
            unit.RecoverItemCooldown();
        }
        ReportCooldown(unit, null, new("early", changes, before, unit.ItemCooldown, credit, remainder));
    }

    internal void RecoverOnClock(long round)
    {
        foreach (var unit in Units)
        {
            List<SkillCooldownChange>? changes = null;
            foreach (var skill in CooldownSkills(unit, early: false).Distinct())
            {
                var period = SkillBudget.For(skill)?.DecayEvery ?? 1;
                if (skill.CurrentCooldown > 0 && period > 0 && round % period == 0)
                    Reduce(unit, skill, 1, changes ??= []);
            }
            int item = unit.ItemCooldown;
            unit.RecoverItemCooldown();
            if (changes != null || item != unit.ItemCooldown)
                ReportCooldown(unit, null, new("clock", changes ?? [], item, unit.ItemCooldown));
        }
    }

    private IEnumerable<SkillInstance> CooldownSkills(BattleUnit unit, bool early)
    {
        var character = unit.Character;
        foreach (var art in character.GetExternalSkills().Concat(character.CachedLoans))
        {
            if (early && art.Loan != null && !art.IsActive) continue;
            yield return art;
            foreach (var form in art.GetFormSkills()) yield return form;
        }
        foreach (var art in character.GetInternalSkills())
        {
            if (early && !art.IsEquipped) continue;
            if (!early && CooldownClock?.IncludeInternal == true) yield return art;
            foreach (var form in art.GetFormSkills()) yield return form;
        }
        if (!early)
            foreach (var art in character.GetBattleSpecialSkills()) yield return art;
    }

    internal int ApplyCooldownEffect(BattleHookContext context, CooldownEffect effect)
    {
        var unit = context.Unit;
        if (!unit.IsAlive || !effect.IsValid() ||
            context.Timing == HookTiming.OnKillConfirmed && (context.Target == null ||
                context.Target.IsAlive || !AreEnemies(unit, context.Target))) return 0;
        bool Named(SkillInstance skill) => effect.Names == null || effect.Names.Contains(skill.Name, StringComparer.Ordinal);
        bool Matches(SkillInstance skill) => effect.Scope switch
        {
            "selected" => unit == _caster && IsCastSourceCurrent() &&
                ReferenceEquals(skill, _castSkill) && context.Skill != null &&
                context.Skill.Id == CastSource?.ResolvedSkill,
            "skill" => skill.Id == effect.Skill && skill.Loan == null &&
                skill is not SpecialSkillInstance { SourceEquipmentId: not null } and not SpecialSkillInstance { DerivedKey: not null },
            "group" => SkillBudget.For(skill)?.Group == effect.Group,
            "external" => skill is ExternalSkillInstance && Named(skill),
            "externalForms" => skill is FormSkillInstance { Parent: ExternalSkillInstance } && Named(skill),
            "byParent" => skill is FormSkillInstance { Parent: ExternalSkillInstance parent } && Named(parent),
            "internalAndSpecial" => skill is FormSkillInstance { Parent: InternalSkillInstance } ||
                skill is SpecialSkillInstance && Named(skill),
            "all" => skill is FormSkillInstance || Named(skill),
            _ => false
        };

        var changes = new List<SkillCooldownChange>();
        foreach (var skill in CooldownSkills(unit, early: false).Distinct())
        {
            if (skill is InternalSkillInstance || skill.Loan is { IsActive: false } || !Matches(skill)) continue;
            Reduce(unit, skill, effect.Amount ?? int.MaxValue, changes);
        }
        if (changes.Count > 0)
            ReportCooldown(unit, context.Timing, new(effect.Scope, changes, unit.ItemCooldown, unit.ItemCooldown));
        return changes.Count;
    }

    private void Reduce(BattleUnit unit, SkillInstance skill, int amount, List<SkillCooldownChange> changes)
    {
        int before = ReadCooldown(unit, skill);
        if (before <= 0) return;
        var after = Math.Max(0, before - amount);
        changes.Add(new(skill.SelectionKey, before, after));
        if (IsForecast)
        {
            (_forecastCooldowns ??= [])[skill] = after;
            if (unit == _caster && ReferenceEquals(skill, _castSkill)) ProjectedCooldown = after;
        }
        else skill.CurrentCooldown = after;
    }

    internal int ReadCooldown(BattleUnit unit, SkillInstance skill) =>
        IsForecast && unit == _caster && ReferenceEquals(skill, _castSkill) ? ProjectedCooldown :
            _forecastCooldowns?.GetValueOrDefault(skill, skill.CurrentCooldown) ?? skill.CurrentCooldown;

    internal void ProjectPeerCooldown(SkillInstance skill, int value) =>
        (_forecastCooldowns ??= [])[skill] = value;

    private void ReportCooldown(BattleUnit unit, HookTiming? timing, CooldownReceipt receipt) =>
        AddMessage(new BattleTrace(BattleTraceKind.Cooldown, unit.Id, timing, executionScope: CurrentExecutionScope)
        {
            Cooldown = receipt
        });
}
