using System.Globalization;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Application.Formatters;

// All reads are synchronous. No skill, character, quote or forecast is cached across renders.
public sealed class RuleTextFormatter(RuleTextCatalog catalog, string locale, Func<int, bool>? hasGlyph = null,
    DataTextCatalog? data = null)
{
    internal string Locale => locale;
    private readonly DataText _display = (data ?? DataTextCatalog.Empty).For(locale);
    private static string Percent(double n) => n.ToString("0.##", CultureInfo.InvariantCulture) + "%";

    internal string? Line(RuleText text, Func<string, object?> read) => text.Render(locale, read, hasGlyph);

    internal static object? Common(string key, string name, CharacterInstance owner, BattleUnit? unit, DataText display) => key switch
    {
        "name" => name,
        "owner" => display.Name(owner),
        "gender" => owner.Gender.ToString().ToLowerInvariant(),
        "level" => owner.Level,
        "hp" => unit?.Hp ?? owner.CurrentHp,
        "mp" => unit?.Mp ?? owner.CurrentMp,
        "maxHp" => unit?.MaxHp ?? owner.GetStat(StatType.MaxHp),
        "maxMp" => unit?.MaxMp ?? owner.GetStat(StatType.MaxMp),
        "hpPercent" when unit is { MaxHp: > 0 } => Percent(100d * unit.Hp / unit.MaxHp),
        _ when key.StartsWith("stat.", StringComparison.Ordinal) =>
            Stat(Enum.Parse<StatType>(key[5..]), owner, unit),
        _ => null
    };

    private static double Stat(StatType stat, CharacterInstance owner, BattleUnit? unit) =>
        unit?.GetStat(stat) ?? owner.GetStat(stat);

    public string? Talent(TalentDefinition talent, bool unlocked, CharacterInstance owner, BattleUnit? unit)
    {
        var text = catalog.Find(TextSlot.Talent, talent.Id);
        if (text == null || unit != null && !ReferenceEquals(owner, unit.Character)) return null;
        return text.Render(locale, key => key switch
        {
            "points" => talent.Point,
            "unlocked" => unlocked,
            "uses" when unit != null && (unlocked || owner.HasCandidateTalent(talent.Id)) => text.Counter!.RemainingUses(unit),
            "limit" => text.Counter!.Limit,
            "threshold" => Percent(text.Guard!.Below!.Value / 100d),
            "below" when unit != null => text.Guard!.MeetsLifeThreshold(unit.Hp, unit.MaxHp),
            "turns" => text.Guard!.RequiredBuff!.Duration,
            "keepHp" => text.Guard!.Hp ?? 1,
            _ => Common(key, _display.Name(talent), owner, unit, _display)
        }, hasGlyph);
    }

    public static RuleText? ForSkill(RuleTextCatalog texts, SkillInstance skill) => skill.SkillKind switch
    {
        SkillKind.External => texts.Find(TextSlot.External, skill.Id),
        SkillKind.Internal => texts.Find(TextSlot.Internal, skill.Id),
        SkillKind.Special => texts.Find(TextSlot.Special, skill.Id),
        _ => null
    };

    public string? Skill(SkillInstance skill, BattleUnit? unit, BattleSkillAvailability? quote)
    {
        var text = ForSkill(catalog, skill);
        if (text == null || unit != null && !ReferenceEquals(unit.Character, skill.Owner) ||
            quote != null && (unit == null || !ReferenceEquals(quote.Skill, skill))) return null;
        return text.Render(locale, key => key switch
        {
            "skillLevel" => skill.Level,
            "baseMp" => skill.MpCost,
            "cost" => quote?.QuotedMp,
            "rageCost" => skill.RageCost,
            "cooldown" => skill.CurrentCooldown,
            "uses" => quote?.RemainingUses,
            "limited" when quote != null => quote.RemainingUses.HasValue,
            "available" => quote?.IsAvailable,
            "sealed" => quote?.IsSealed,
            "chargeAt" => quote?.ChargeAt switch
            {
                SkillChargePoint.Cast => _display.Ui("rate.cast"),
                SkillChargePoint.Hit => _display.Ui("rate.hit"),
                SkillChargePoint.Success => _display.Ui("rate.success"),
                SkillChargePoint.EachHit => _display.Ui("rate.each"),
                _ => null
            },
            _ => Common(key, _display.Name(skill), skill.Owner, unit, _display)
        }, hasGlyph);
    }

    public static string PriceFallback(BattleSkillAvailability quote, DataText display = default) =>
        quote.QuotedMp is int mp ? display.Ui("rate.quote", mp, quote.Skill.RageCost) : display.Ui("rate.unavailable");

    public string? Forecast(BattleEngine engine, BattleState state, SkillInstance skill, GridPosition center)
    {
        if (skill.SkillKind != SkillKind.External || catalog.Find(TextSlot.Forecast, skill.Id) is not { } text ||
            state.CurrentAction is not { } action || state.TryGetUnit(action.ActingUnitId) is not { } actor ||
            !ReferenceEquals(skill.Owner, actor.Character)) return null;
        var target = state.GetUnitAt(center);
        var prediction = engine.PreviewCast(state, actor.Id, skill, center);
        if (!prediction.Resolved) return prediction.Failure != null ? _display.Ui("rate.no_cast") : _display.Ui("rate.unknown");
        var self = prediction.Units.FirstOrDefault(u => u.Id == actor.Id);
        var other = prediction.Units.FirstOrDefault(u => u.Id == target?.Id);
        var line = text.Render(locale, key => key switch
        {
            "target" => target == null ? null : _display.Name(target.Character),
            "targetHp" => target?.Hp,
            "targetAfterHp" => other?.Hp,
            "afterHp" => self?.Hp,
            "afterMp" => self?.Mp,
            "afterCooldown" => prediction.Cooldown,
            _ => Common(key, _display.Name(skill), actor.Character, actor, _display)
        }, hasGlyph);
        return line == null ? null : _display.Ui("rate.expected", line);
    }
}
