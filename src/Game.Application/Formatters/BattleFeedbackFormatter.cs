using System.Globalization;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Application.Formatters;

public sealed record BattleMeter(int Value, int Maximum, string Text, bool Tooltip)
{
    public double Ratio => Math.Min(1d, (double)Value / Maximum);
}

public sealed record BattleFeedback(string? Log, string? Float, BattleFloatTextStyle Style);

public sealed class BattleFeedbackFormatter(IContentRepository content, RuleTextFormatter text,
    BattleFeedbackCatalog? catalog = null)
{
    private readonly BattleFeedbackCatalog _book = catalog ?? content.Feedback;

    internal string? PublicBuffMeter(BattleUnit unit, string buffId) =>
        _book.Find(FeedbackSlot.Meter, match: unit.Character.Definition.Id) is
            { Tooltip: true, Source: MeterSource.BuffLevel or MeterSource.BuffTurns } row && row.Key == buffId
            ? Meter(unit)?.Text : null;

    public BattleMeter? Meter(BattleUnit unit, IBattleEventWindows? window = null)
    {
        if (!unit.IsAlive || _book.Find(FeedbackSlot.Meter, match: unit.Character.Definition.Id) is not { } row)
            return null;
        var buff = row.Source is MeterSource.BuffLevel or MeterSource.BuffTurns ? unit.TryGetBuff(row.Key!) : null;
        int raw = row.Source switch
        {
            MeterSource.Hp => unit.Hp,
            MeterSource.Mp => unit.Mp,
            MeterSource.Rage => unit.Rage,
            MeterSource.Gauge => (int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero),
            MeterSource.BuffLevel => buff?.Level ?? 0,
            MeterSource.BuffTurns => buff?.RemainingTurns ?? 0,
            MeterSource.State when window is { IsCurrent: true } && window.TryRead(row.Key!, false, out var v) =>
                (int)v.Number,
            _ => 0
        };
        if (raw <= 0) return null;
        int max = row.Maximum ?? (row.Source switch
        {
            MeterSource.Mp => unit.MaxMp, MeterSource.Rage => BattleUnit.MaxRage,
            MeterSource.Gauge => 100, _ => unit.MaxHp
        });
        if (max <= 0) return null;
        string? label = text.Line(row.Text, key => key switch
        {
            "name" => content.DataTexts.For(text.Locale).Name(unit.Character), "value" => raw, "max" => max,
            "percent" => $"{Math.Min(100, 100L * raw / max)}%", _ => null
        });
        return new(raw, max, string.IsNullOrWhiteSpace(label) ? raw.ToString(CultureInfo.InvariantCulture) : label,
            row.Tooltip);
    }

    // Consume the same center and impact sets that the board paints. Occupancy is not a hit prediction.
    public string? Range(BattleState field, BattleUnit actor, GridPosition? hover,
        IReadOnlySet<GridPosition> centers, IReadOnlySet<GridPosition> cells)
    {
        if (_book.Find(FeedbackSlot.Range) is not { } row || hover is not { } center ||
            !field.AcceptsCommands || !actor.IsAlive || field.CurrentAction?.ActingUnitId != actor.Id ||
            !ReferenceEquals(field.TryGetUnit(actor.Id), actor) || !centers.Contains(center)) return null;
        int allies = 0, enemies = 0;
        foreach (var unit in field.Units)
            if (unit.IsAlive && cells.Contains(unit.Position))
            {
                if (unit.Team == actor.Team) allies++; else enemies++;
            }
        var line = text.Line(row.Text, key => key switch
        {
            "x" => center.X, "y" => center.Y, "centers" => centers.Count, "cells" => cells.Count,
            "allies" => allies, "enemies" => enemies, "target" => field.GetUnitAt(center) is { } target ? content.DataTexts.For(text.Locale).Name(target.Character) : null,
            _ => null
        });
        return string.IsNullOrWhiteSpace(line) ? null : content.DataTexts.For(text.Locale).Ui("battle.range_preview", line);
    }

    public BattleFeedback? Committed(BattleFact fact, string name)
    {
        string? match = FeedbackFields.IsBuff(fact.Kind) ? fact.BuffReduction?.BuffId ?? fact.Detail : null;
        var log = _book.Find(FeedbackSlot.Log, fact.Kind, match);
        var floating = _book.Find(FeedbackSlot.Float, fact.Kind, match);
        if (log == null && floating == null) return null;
        object? Read(string field) => field switch
        {
            "name" => name, "id" => fact.UnitId, "detail" => fact.Detail,
            "buff" => !string.IsNullOrWhiteSpace(match) && content.TryGetBuff(match, out var buff) ? content.DataTexts.For(text.Locale).Name(buff) : match,
            "source" => fact.Damage?.SourceUnitId ?? fact.BuffChange?.SourceId ?? fact.Life?.SourceId,
            "level" => fact.BuffChange?.Level ?? fact.BuffReduction?.RemainingLevel,
            "turns" => fact.BuffChange?.RemainingTurns ?? fact.BuffReduction?.RemainingDuration,
            "lostLevels" => fact.BuffReduction?.LevelReduction, "lostTurns" => fact.BuffReduction?.DurationReduction,
            "outcome" => fact.BuffChange?.Outcome ?? fact.Life?.Result,
            "amount" => Amount(fact), "current" => fact.Resource?.Current,
            "critical" => fact.Damage?.IsCritical, "blocked" => fact.Damage?.Stage?.Blocked,
            "skill" => fact.SkillCast?.ResolvedSkillId ?? fact.Damage?.SkillId,
            "skillName" => fact.SkillCast is { } cast ? CastName(content, content.DataTexts.For(text.Locale), cast) : null,
            "ability" => fact.AbilityUsage?.AbilityId,
            "count" => fact.AbilityUsage?.Count,
            "requested" => fact.Damage?.Receipt?.Requested ?? fact.Flow?.Requested,
            "incoming" => fact.Damage?.Receipt?.Incoming ?? fact.Life?.Incoming ?? fact.Intervention?.DamageBefore,
            "dealt" => fact.Damage?.Receipt?.Dealt,
            "resource" => fact.Flow?.Resource, "paid" => fact.Flow?.Debited,
            "received" => fact.Flow?.Received, "overflow" => fact.Flow?.Overflow, "clipped" => fact.Flow?.Clipped,
            "before" => fact.Life?.HpBefore ?? fact.Intervention?.HpBefore,
            "after" => fact.Life?.HpAfter ?? fact.Intervention?.HpSet,
            "spent" => fact.Absorption?.Spent ?? fact.Life?.MpSpent, "pool" => fact.Absorption?.Pool,
            "prevented" => fact.Absorption?.Prevented,
            "remaining" => fact.Absorption?.Remaining ?? fact.Route?.Remaining,
            "assigned" => fact.Route?.Parts.Sum(p => (long)p.Assigned),
            "actual" => fact.Route?.Parts.Sum(p => (long)p.Actual),
            _ => null
        };
        string? Format(FeedbackBinding? row) => row != null && text.Line(row.Text, Read) is { } value &&
            !string.IsNullOrWhiteSpace(value) ? value : null;
        return new(Format(log), Format(floating), floating?.Style ?? BattleFloatTextStyle.Normal);
    }

    public static string CastName(IContentRepository content, DataText display, BattleSkillCastInfo cast)
    {
        if (cast.ResolvedSkillKind == SkillKind.Legend)
        {
            var legend = content.GetLegendSkillsFor(cast.BaseSkillId).FirstOrDefault(x => x.Id == cast.ResolvedSkillId);
            return legend != null ? display.Name(legend) : cast.ResolvedSkillName;
        }
        if (cast.ResolvedSkillKind == SkillKind.Form && cast.Source is { } source)
        {
            var form = content.TryGetExternalSkill(source.SourceSkill, out var external)
                ? external.FormSkills.FirstOrDefault(f => f.Id == cast.ResolvedSkillId)
                : content.TryGetInternalSkill(source.SourceSkill, out var inner)
                    ? inner.FormSkills.FirstOrDefault(f => f.Id == cast.ResolvedSkillId) : null;
            return form != null ? display.Name(form) : cast.ResolvedSkillName;
        }
        return SkillName(content, display, cast.ResolvedSkillKind, cast.ResolvedSkillId, cast.ResolvedSkillName);
    }

    // An instance may have its own name (e.g. loan attribution). Never replace that with a bare definition name.
    public static string SkillName(IContentRepository content, DataText display, SkillKind kind, string id, string original) =>
        kind switch
        {
            SkillKind.External when content.TryGetExternalSkill(id, out var external) && original == external.Name
                => display.Name(external),
            SkillKind.Internal when content.TryGetInternalSkill(id, out var inner) && original == inner.Name
                => display.Name(inner),
            SkillKind.Special when content.TryGetSpecialSkill(id, out var special) && original == special.Name
                => display.Name(special),
            _ => original
        };

    private static object? Amount(BattleFact fact)
    {
        if (fact.Damage != null) return fact.Damage.Amount;
        if (fact.Intervention != null) return fact.Intervention.DamageSet;
        if (fact.Lifesteal != null) return fact.Lifesteal.Amount;
        if (fact.Resource != null) return fact.Resource.Delta;
        if (fact.Detail is not { } detail || fact.Kind is not (BattleFactKind.MpDamaged or BattleFactKind.MpRecovered
            or BattleFactKind.Healed or BattleFactKind.ActionGaugeChanged or BattleFactKind.RageChanged)) return null;
        if (!double.TryParse(detail[(detail.LastIndexOf(':') + 1)..], NumberStyles.Float,
            CultureInfo.InvariantCulture, out var amount) || !double.IsFinite(amount)) return null;
        return fact.Kind == BattleFactKind.MpDamaged ? -Math.Abs(amount) : amount;
    }
}
