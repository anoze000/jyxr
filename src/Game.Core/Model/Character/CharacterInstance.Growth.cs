using Game.Core.Definitions;
using Game.Core.Persistence;

namespace Game.Core.Model.Character;

public sealed partial class CharacterInstance
{
    private Dictionary<string, int>? _credits;
    private Dictionary<string, string>? _selections;
    public int GrowthUnlocked { get; private set; } = 1;
    public int Credit(string key) => _credits?.GetValueOrDefault(key) ?? 0;
    public string? Selection(string key) => _selections?.GetValueOrDefault(key);
    public GrowthPlan? Growth => Definition.Growth;

    internal void InitializeGrowth()
    {
        if (Growth is not { } plan) return;
        for (var i = 0; i < Level - 1; i++)
            if (plan.Steps[i].Gate != null) GrowthUnlocked = i + 2;
    }

    internal GrowthRecord? SaveGrowth() => Growth is { } plan
        ? new(plan.Id, GrowthUnlocked, new(_credits ?? []), new(_selections ?? [])) : null;

    internal void RestoreGrowth(GrowthRecord? value)
    {
        if (Growth is not { } plan)
        {
            if (value != null) throw new InvalidDataException($"{Id} 缺少成长方案。");
            return;
        }
        if (value == null || value.Plan != plan.Id || Level < Definition.Level || Level > plan.MaxLevel || Experience < plan.Minimum(Level) ||
            value.Unlocked < 1 || value.Unlocked > plan.MaxLevel ||
            value.Unlocked > 1 && plan.Steps[value.Unlocked - 2].Gate == null ||
            value.Unlocked > Level ||
            plan.Steps.Take(Level - 1).Select((step, index) => step.Gate != null && index + 2 > value.Unlocked).Any(x => x) ||
            value.Credits == null || value.Selections == null ||
            value.Credits.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value < 0))
            throw new InvalidDataException($"{Id} 成长方案、突破或点数无效。");
        // Initial levels come from the definition and have no retroactive awards.
        var earned = plan.Steps.Take(Level - 1).Skip(Definition.Level - 1).SelectMany(s => s.Credits ?? [])
            .GroupBy(p => p.Key).ToDictionary(g => g.Key, g => g.Sum(p => (long)p.Value), StringComparer.Ordinal);
        foreach (var (group, id) in value.Selections)
        {
            var option = plan.Choices?.FirstOrDefault(x => x.Group == group && x.Id == id);
            if (option == null || Level < option.MinLevel) throw new InvalidDataException($"{Id} 成长选择失效：{group}。");
            if (option.Spend > 0) earned[option.Credit] = earned.GetValueOrDefault(option.Credit) - option.Spend;
        }
        if (value.Credits.Keys.Any(k => !earned.ContainsKey(k)) ||
            earned.Any(p => value.Credits.GetValueOrDefault(p.Key) != p.Value))
            throw new InvalidDataException($"{Id} 分类点数与等级及选择不符。");
        GrowthUnlocked = value.Unlocked;
        _credits = new(value.Credits, StringComparer.Ordinal);
        _selections = new(value.Selections, StringComparer.Ordinal);
    }

    public void ApplyGrowthChoice(GrowthChoice option)
    {
        if (Growth?.Choices?.Any(x => ReferenceEquals(x, option)) != true ||
            Selection(option.Group) != null || Level < option.MinLevel ||
            UnspentStatPoints < option.Points || Credit(option.Credit) < option.Spend)
            throw new InvalidOperationException("成长选项不再适用。");
        foreach (var (stat, amount) in option.Stats ?? []) _ = checked(GetBaseStat(stat) + amount);
        (_selections ??= new(StringComparer.Ordinal)).Add(option.Group, option.Id);
        if (option.Spend > 0) _credits![option.Credit] -= option.Spend;
        UnspentStatPoints -= option.Points;
        if (option.Template != "") GrowTemplateId = option.Template;
        foreach (var (stat, amount) in option.Stats ?? []) AddBaseStat(stat, amount);
        RebuildSnapshot();
    }

    public (int CurrentExperience, int NextLevelExperience) ExperienceProgress(int maxLevel)
    {
        if (Growth is not { } plan)
            return CharacterLevelProgression.GetDisplayProgress(Level, Experience, maxLevel);
        var cost = plan.Steps[Math.Min(Level, plan.Steps.Length) - 1].Cost;
        return (Math.Max(0, Experience - plan.Start(Level)), cost);
    }

    internal CharacterExperienceChange GainPlanned(int added, int maxLevel, bool unlock = false)
    {
        var plan = Growth!;
        var oldLevel = Level;
        var ceiling = Math.Min(plan.MaxLevel, maxLevel);
        var target = oldLevel;
        var opened = unlock ? Level + 1 : GrowthUnlocked;
        var total = (int)Math.Min(int.MaxValue, (long)Experience + (Level >= ceiling ? 0 : added));
        var changes = new List<GrowthAward>();
        var stats = new Dictionary<StatType, int>(BaseStats);
        var credits = new Dictionary<string, int>(_credits ?? [], StringComparer.Ordinal);
        var points = UnspentStatPoints;
        var limit = RuleParty?.PermanentResourceLimit?.Invoke() ?? int.MaxValue;
        while (target < ceiling && total >= plan.Minimum(target + 1))
        {
            var step = plan.Steps[target - 1];
            if (step.Gate != null && opened < target + 1) break;
            var awarded = new Dictionary<StatType, int>();
            foreach (var (stat, amount) in step.Stats ?? [])
            {
                var before = stats.GetValueOrDefault(stat);
                var after = stat is StatType.MaxHp or StatType.MaxMp
                    ? (int)Math.Min((long)before + amount, limit)
                    : checked(before + amount);
                stats[stat] = after;
                awarded[stat] = after - before;
            }
            foreach (var (key, amount) in step.Credits ?? [])
                credits[key] = checked(credits.GetValueOrDefault(key) + amount);
            points = checked(points + step.Points);
            changes.Add(new(++target, step.Points, awarded, step.Credits ?? []));
        }

        // Preflight the complete sequence before changing the first level or its balances.
        var actual = total - Experience;
        GrowthUnlocked = opened;
        Experience = total;
        if (changes.Count > 0)
        {
            foreach (var row in changes)
            {
                SetLevel(row.Level);
                foreach (var (stat, amount) in row.Stats) AddBaseStat(stat, amount);
                GrantStatPoints(row.Points);
            }
            _credits = credits;
            RebuildSnapshot();
        }
        return new(this, actual, oldLevel, Level) { Awards = changes };
    }

    public CharacterExperienceChange BreakThrough(int maxLevel)
    {
        if (Growth?.Pending(this) == null || Level >= maxLevel || Experience < Growth.Minimum(Level + 1))
            throw new InvalidOperationException("未达到突破门槛。");
        return GainPlanned(0, maxLevel, true);
    }
}

public sealed record GrowthAward(int Level, int Points, Dictionary<StatType, int> Stats, Dictionary<string, int> Credits);
