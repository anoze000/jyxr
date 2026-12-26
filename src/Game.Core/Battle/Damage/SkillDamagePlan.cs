using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// One plan belongs to the selected skill. A legend supplies the resolved stats, not a second plan.
public sealed record SkillDamagePlan(string Id, IReadOnlyList<DamageStage> Hits)
{
    public static SkillDamagePlan? For(SkillInstance skill) =>
        skill.Owner.Definition.Rules?.DamagePlans.GetValueOrDefault(skill.Id);
}

public sealed record DamageStage(DamageFormula Formula, BattleDamageSpec Spec, bool Refresh = false,
    int? Cap = null, double BlockChance = 0, double BlockFactor = 0.5, bool StopOnMiss = false,
    bool ApplyBuffs = true, bool Move = true, bool Confirm = true, bool Observe = true, DamageFormula? Energy = null,
    HitDefence? Defence = null)
{
    internal int Resolve(int amount, bool blocked)
    {
        if (blocked) amount = (int)Math.Round(amount * BlockFactor, MidpointRounding.AwayFromZero);
        return Math.Min(amount, Cap ?? int.MaxValue);
    }
}

public sealed record DamageOperation(string Op, double? Value = null, string? Input = null);

// Pure, bounded operations. No state handles, callbacks, expressions with side effects or extra rolls.
public sealed record DamageFormula(string Start, IReadOnlyList<DamageOperation> Steps)
{
    private static bool Rolled(string? key) => key is "damage" or "attack" or "criticalFactor";
    internal bool NeedsRoll => Rolled(Start) || Steps.Any(s => Rolled(s.Input));

    public bool IsValid(bool trueDamage, bool allowDistance = false)
    {
        bool Known(string? key) => key is "power" or "level" or "defence" or "attackLow" or "attackHigh" or
            "sourceHp" or "sourceMaxHp" or "sourceMp" or "targetHp" or "targetMaxHp" or "targetMp" or
            "index" or "previous" or "zero" || allowDistance && key == "distance" || !trueDamage && Rolled(key);
        if (!Known(Start) || Steps == null || Steps.Count > 32) return false;
        foreach (var s in Steps)
        {
            if (s == null || s.Value is double n && !double.IsFinite(n)) return false;
            if (s.Op is "floor" or "ceil" or "round" or "trunc")
            {
                if (s.Input != null || s.Value != null) return false;
            }
            else if (s.Op is not ("add" or "sub" or "mul" or "div" or "min" or "max") ||
                (s.Input != null) == (s.Value != null) || s.Input != null && !Known(s.Input) ||
                s.Op == "div" && (s.Value == null || s.Value == 0)) return false;
        }
        return true;
    }

    internal int Evaluate(DamageSnapshot snapshot, int index, int previous, double multiplier)
    {
        double Read(string key) => key switch
        {
            "damage" => snapshot.Damage, "power" => snapshot.Power, "level" => snapshot.Level,
            "attack" => snapshot.Attack, "attackLow" => snapshot.Low, "attackHigh" => snapshot.High,
            "defence" => snapshot.Defence, "criticalFactor" => snapshot.CriticalFactor,
            "sourceHp" => snapshot.SourceHp, "sourceMaxHp" => snapshot.SourceMaxHp, "sourceMp" => snapshot.SourceMp,
            "targetHp" => snapshot.TargetHp, "targetMaxHp" => snapshot.TargetMaxHp, "targetMp" => snapshot.TargetMp,
            "distance" => snapshot.Distance, "index" => index, "previous" => previous, "zero" => 0,
            _ => throw new InvalidOperationException($"Unknown damage input: {key}")
        };
        double value = Read(Start);
        foreach (var step in Steps)
        {
            var operand = step.Input == null ? step.Value ?? 0 : Read(step.Input);
            value = RuleFormula.Apply(step.Op, value, operand, static why => new InvalidOperationException(why));
            if (!double.IsFinite(value)) throw new InvalidOperationException($"伤害第 {index} 段 {step.Op} 结果非有限。");
        }
        return (int)Math.Clamp(Math.Floor(value * multiplier), 0, int.MaxValue);
    }
}

public sealed record DamageSnapshot(int CapturedAt, double Power, int Level, double Low, double High,
    double Defence, double Attack, double CriticalFactor, bool Critical, int Damage, double Lifesteal,
    int SourceHp, int SourceMaxHp, int SourceMp, int TargetHp, int TargetMaxHp, int TargetMp, int Distance = 0)
{
    internal static DamageSnapshot Capture(BattleDamageCalculationContext context, int index, int? projectedHp = null)
    {
        double attack = context.Evaluate(BattleDamageContextField.SourceAttack, context.AttackLow);
        var low = context.Evaluate(BattleDamageContextField.SourceAttackLow, attack);
        attack = context.Evaluate(BattleDamageContextField.SourceAttack, context.AttackHigh);
        var high = context.Evaluate(BattleDamageContextField.SourceAttackHigh, attack);
        var defence = context.Evaluate(BattleDamageContextField.TargetDefence, context.Defence);
        return new(index, context.Skill.Power, context.Skill.Level, Math.Min(low, high), Math.Max(low, high),
            Math.Max(0, defence), 0, 1, false,
            0, context.AdditionalLifestealRate, context.Source.Hp, context.Source.MaxHp,
            context.Source.Mp, projectedHp ?? context.Target.Hp, context.Target.MaxHp, context.Target.Mp,
            context.Source.Position.ManhattanDistanceTo(context.Target.Position));
    }
}

// A skipped or missed segment cannot consume a critical or attack draw intended for a later one.
internal sealed class DamageSample(BattleDamageCalculationContext context, int index, int? projectedHp = null)
{
    private DamageSnapshot _values = DamageSnapshot.Capture(context, index, projectedHp);
    private bool _rolled;

    internal DamageSnapshot Read(DamageFormula formula, IBattleDamageCalculator calculator, bool preview)
    {
        if (!_rolled && formula.NeedsRoll)
        {
            var result = preview ? calculator.EstimateSkillDamage(context) : calculator.CalculateSkillDamage(context);
            _values = _values with
            {
                Attack = context.AttackRoll, CriticalFactor = context.CriticalFactor,
                Critical = result.IsCritical, Damage = result.Amount
            };
            _rolled = true;
        }
        return _values;
    }
}

public sealed record DamageStageResult(string Plan, int Index, BattleMitigation Channel, bool Hit, bool Blocked,
    int Requested, int Incoming, int Actual, DamageSnapshot? Snapshot, int Energy = 0, bool Parried = false);
public sealed record BattleHpIntervention(int HpBefore, int DamageBefore, int HpSet, int DamageSet, bool ClearDebuffs);
public sealed record BattleFormNotice(string FormId, string Name, int HitCount, int Cooldown);
