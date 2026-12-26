using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;
using BattleOutcome = Game.Core.Story.BattleOutcome;

namespace Game.Application;

// Reconstruct counters and draw slots from completed transitions. Never run battles, RNG or rewards here.
internal sealed class SeriesCursor(BattleSeries plan, int total)
{
    internal readonly List<SeriesVisit> History = [];
    internal readonly BattleEntry?[] Selected = new BattleEntry?[plan.Stages.Count];
    internal readonly int[] Attempts = new int[BattleSeries.Limit];
    internal int Index { get; private set; }
    internal int Total = total;
    internal int RemainingRetries = plan.Retries;
    internal int DrawSlot => plan.Stages.Count == 1 ? 0 : Index;
    internal BattleSeriesRound Round => plan.Stages[DrawSlot];

    internal bool Advance(string source, BattleOutcome outcome)
    {
        var route = Round.Route(outcome);
        switch (route)
        {
            case SeriesRoute.Next when Index + 1 < Total:
                Index++;
                break;
            case SeriesRoute.Retry or SeriesRoute.Previous when RemainingRetries > 0:
                RemainingRetries--;
                if (route == SeriesRoute.Previous) Index--;
                break;
            default: return false;
        }
        History.Add(new(source, outcome));
        return true;
    }

    // Checkpoints have already passed Check on load. Use the same routing for the
    // prompt and journal; neither history length nor number of wins is a slot.
    internal static (int Slot, int Attempt) Progress(BattleSeries plan, SeriesCheckpoint saved)
    {
        var cursor = new SeriesCursor(plan, saved.Total);
        foreach (var visit in saved.History)
        {
            cursor.Attempts[cursor.Index]++;
            cursor.Advance(visit.Source, visit.Outcome);
        }
        return (cursor.Index + 1, cursor.Attempts[cursor.Index] + 1);
    }

    internal static SeriesCursor Check(GameSession session, SeriesCheckpoint saved, Party party)
    {
        static InvalidDataException Bad(string reason) => new($"无效的连战恢复点：{reason}。");
        if (session.Profile.Rewards.Find(saved.ChallengeId) != null)
            throw new InvalidDataException("此暂停点的挑战奖励已结算，请读取结算后的存档。");
        if (saved.Version != 1 || saved.ChallengeId == Guid.Empty || string.IsNullOrWhiteSpace(saved.EntryId) ||
            !session.Capabilities.Supports(Mods.ModCapabilities.BattleModes, "1.9") ||
            !session.ContentRepository.BattleEntries.TryGetValue(saved.EntryId, out var entry) ||
            entry.OptionId != saved.OptionId || entry.Series is not { Carry: { } policy } series ||
            policy.Schedule != saved.Schedule || !series.AcceptsCount(saved.Total) ||
            saved.History is not { Length: > 0 } || saved.History.Length > saved.Total - 1 + 2 * series.Retries)
            throw Bad("能力、入口、原选项、关表或场数不符");

        if ((entry.Statistics != null) != (saved.Report != null) ||
            saved.Report != null && (saved.Report.Stages.IsDefault || saved.Report.Stages.Length != saved.History.Length))
            throw Bad("统计声明或已结算场数不符");
        var cursor = new SeriesCursor(series, saved.Total);
        int last = 0;
        bool repeat = false;
        foreach (var visit in saved.History)
        {
            if (visit == null || !Enum.IsDefined(visit.Outcome)) throw Bad("无效战果");
            var source = cursor.Selected[cursor.DrawSlot] ??= cursor.Round.Entries.FirstOrDefault(e => e.Id == visit.Source);
            last = cursor.Index + 1;
            cursor.Attempts[cursor.Index]++;
            repeat = cursor.Round.Route(visit.Outcome) is SeriesRoute.Retry or SeriesRoute.Previous;
            if (source == null || source.Id != visit.Source || !cursor.Advance(visit.Source, visit.Outcome))
                throw Bad("候选、回退、终态或重试次数不符");
            if (saved.Report is { } report)
            {
                int stage = cursor.History.Count;
                var expected = new BattleSettlementReference(saved.ChallengeId, stage, entry.Id,
                    entry.OptionId, source.BattleId, source.Id);
                BattleChallenge.ValidateReport(report.Stages[stage - 1], expected, entry.Statistics!,
                    visit.Outcome, last, cursor.Attempts[last - 1], session.Config.BattlePlayerTeam, party);
            }
        }
        if (!policy.PauseAfter.Contains(last)) throw Bad("本关不允许暂停");
        if (saved.Fields == null || saved.Members == null || saved.LastRoster == null || saved.RetryHp == null)
            throw Bad("缺少携带记录");
        session.ModState.RestoreChallenge(saved.Fields, apply: false);
        var members = new HashSet<string>(StringComparer.Ordinal);
        foreach (var m in saved.Members)
        {
            if (m == null || string.IsNullOrWhiteSpace(m.Id) || !members.Add(m.Id) ||
                !party.TryGetCharacter(m.Id, out var actor) || actor.Definition.Id != m.Definition ||
                m.Hp.HasValue != policy.Hp || m.Mp.HasValue != policy.Mp || m.Rage.HasValue != policy.Rage ||
                m.Hp < 0 || m.Mp < 0 || m.Rage is < 0 or > BattleUnit.MaxRage ||
                !policy.Limits && (m.HpLimit != 0 || m.MpLimit != 0) ||
                m.HpLimit is < -4294967295L or > 4294967295L || m.MpLimit is < -4294967295L or > 4294967295L ||
                m.ItemCooldown < 0 || !policy.Cooldowns && m.ItemCooldown != 0 ||
                InvalidCounts(m.Cooldowns, policy.Cooldowns) || InvalidCounts(m.Uses, policy.Uses) ||
                m.Buffs == null || !policy.Buffs && m.Buffs.Length != 0)
                throw Bad("队员、资源或携带范围不符");
        }
        if (saved.LastRoster.Distinct().Count() != saved.LastRoster.Length ||
            !members.IsSupersetOf(saved.LastRoster) || saved.RetryHp.Any(p =>
                !repeat || !series.RestoreOnRetry || p.Value <= 0 || !saved.LastRoster.Contains(p.Key)))
            throw Bad("阵容或重试血量不符");
        foreach (var m in saved.Members)
        {
            var unique = new HashSet<(string, string?)>();
            foreach (var b in m.Buffs)
            {
                if (b == null || !members.Contains(b.Source) || string.IsNullOrWhiteSpace(b.Id) ||
                    !session.ContentRepository.TryGetBuff(b.Id, out var definition) ||
                    !unique.Add((b.Id, definition.BuffRules?.PerSource == true ? b.Source : null)) ||
                    b.Level < 0 || b.Turns < 1 || b.Ticks < 1 ||
                    b.Ticks > (definition.BuffRules?.IntervalTicks ?? BattleBuffInstance.TimelineTicksPerRound) ||
                    b.Skip && definition.BuffRules?.SkipFirst != true)
                    throw Bad("状态来源、时钟或层数不符");
            }
        }
        return cursor;
    }

    private static bool InvalidCounts(Dictionary<string,int>? values, bool enabled) =>
        values == null || !enabled && values.Count != 0 ||
        values.Any(p => string.IsNullOrWhiteSpace(p.Key) || p.Value <= 0 || p.Value == int.MaxValue);
}
