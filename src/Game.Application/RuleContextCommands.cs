using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Story;

namespace Game.Application;

internal sealed class RuleContextCommands(GameSession session)
{
    private Party Party => session.State.Party;

    internal static IEnumerable<CharacterInstance> Select(Party party, string scope, string group = "")
    {
        if (group.Length != 0 && scope != "recall") throw new ArgumentException("只有 recall 支持指定暂离组。");
        return scope switch
        {
            "members" => party.Members,
            "followers" => party.Followers,
            "active" => party.GetActiveMembers(),
            "reserves" => party.Reserves,
            "all" => party.GetAllCharacters(),
            "recall" => party.Reserves.Where(c => party.GetReserveGroup(c.Id) is { } name &&
                (group.Length == 0 || group == name)),
            _ => throw new ArgumentException($"未知人物范围 {scope}。"),
        };
    }

    [ExpressionFunction("roster_has")]
    public bool Has(string scope, string instance, string group = "") =>
        Select(Party, scope, group).Any(c => c.Id == instance);

    [ExpressionFunction("roster_count")]
    public int Count(string scope, string definition = "", string group = "") =>
        Select(Party, scope, group).Count(c => definition.Length == 0 || c.Definition.Id == definition);

    [ExpressionFunction("related")]
    public bool Related(string source, string kind, string target) => Party.Related(source, kind, target);

    [StoryCommand("party_relation")]
    public void Relation(string source, string kind, string target, bool enabled = true, bool mutual = false)
    {
        if (Party.SetRelation(source, kind, target, enabled, mutual))
            session.Events.Publish(new PartyChangedEvent());
    }

    [ExpressionFunction("shared_completed")]
    public bool Completed(string key) => session.State.MapEventProgress.HasShared(key);

    [StoryCommand("advance_to_slot")]
    public void Advance(string branch)
    {
        int index = "子丑寅卯辰巳午未申酉戌亥".IndexOf(branch, StringComparison.Ordinal);
        if (index < 0 || branch.Length != 1) throw new ArgumentException($"无效时辰 {branch}。");
        var clock = session.State.Clock;
        int slots = (index - (int)clock.TimeSlot + ClockState.TimeSlotsPerDay) % ClockState.TimeSlotsPerDay;
        if (slots == 0) return;
        clock.AdvanceTimeSlots(slots);
        session.Events.Publish(new ClockChangedEvent());
    }

    [StoryCommand("set_slot_deadline")]
    public void Schedule(string key, int slots, string storyId = "", bool inclusive = true)
    {
        if (storyId.Length > 0) session.ContentRepository.GetStorySegment(storyId);
        session.State.Story.SetSlotDeadline(key, session.State.Clock, slots, storyId, inclusive);
        session.Events.Publish(new StoryStateChangedEvent());
    }
}

internal sealed class SkillRecordQueries(GameSession session)
{
    [ExpressionFunction("skill_records")]
    public double Aggregate(string mode, int basis = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(basis);
        var records = session.Profile.SkillMaxLevelBonuses;
        if (mode == "count") return records.Count;
        long total = records.Values.Sum(value => (long)value + basis);
        return mode switch
        {
            "sum" when total <= 9007199254740991L => total,
            "sum" => throw new OverflowException("档案武学总和超出精确整数范围。"),
            "ceil_mean" => records.Count == 0 ? 0 :
                total / records.Count + (total % records.Count == 0 ? 0 : 1),
            _ => throw new ArgumentException("需要 count、sum 或 ceil_mean。")
        };
    }

    [ExpressionFunction("skill_record_bonus")]
    public int Bonus(string skill) => session.Profile.GetSkillMaxLevelBonus(skill);
}
