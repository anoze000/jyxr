using System.Collections.Frozen;
using System.Security.Cryptography;
using System.Text.Json;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record SeriesSpec(RoundSpec[] Stages, int? Count = null, int Retries = 0, bool Confirm = false,
        string? FirstCountField = null, bool RestoreOnRetry = false, CarrySpec? Carry = null);
    private sealed record CarrySpec(bool Hp = false, bool Mp = false, bool Rage = false, bool Buffs = false,
        bool Cooldowns = false, bool Uses = false, bool Roster = false, bool Limits = false, int[]? PauseAfter = null);
    private sealed record RoundSpec(string[] Entries, string Win = "next", string Lose = "end",
        string Timeout = "end", string Draw = "end");

    private static void BindSeries(Dictionary<string, (Entry Spec, ModContentInput Owner)> entries,
        Dictionary<string, BattleEntry> bindings)
    {
        foreach (var (entry, owner) in entries.Values)
        {
            if (entry.Series is not { } spec) continue;
            ContentLoadException Invalid(string reason) => Error(owner, $"{entry.Id} series：{reason}");
            if (!owner.EnableSeries) throw Invalid("需要本包必选 battle.modes 1.8。");
            if (spec.Stages is not { Length: > 0 and <= BattleSeries.Limit } || spec.Retries is < 0 or > 16)
                throw Invalid("stages 需要 1～128 关，retries 需要 0～16 次。");
            if (spec.RestoreOnRetry && spec.Retries == 0)
                throw Invalid("restoreOnRetry 需要重试预算。");
            var rounds = new List<BattleSeriesRound>();
            foreach (var row in spec.Stages)
            {
                if (row?.Entries is not { Length: > 0 and <= 128 })
                    throw Invalid("每关 entries 需要 1～128 个入口。");
                var choices = new List<BattleEntry>();
                foreach (var id in row.Entries)
                {
                    if (!Valid(id) || !bindings.TryGetValue(id, out var source))
                        throw Invalid($"未知候选入口 {id}。");
                    // Self means the base field of this entry, never another nested schedule.
                    if (id != entry.Id && entries[id].Spec.Series != null)
                        throw Invalid($"不能嵌套连战入口 {id}。");
                    if (source.Parameters.Deployment == null)
                        throw Invalid($"候选 {id} 需要 deployment 以支持逐场选人与取消。");
                    choices.Add(source);
                }

                SeriesRoute Read(string value, bool win = false) => value switch
                {
                    "next" => SeriesRoute.Next,
                    "end" => SeriesRoute.End,
                    "retry" when !win && spec.Retries > 0 => SeriesRoute.Retry,
                    "previous" when !win && spec.Retries > 0 && rounds.Count > 0 => SeriesRoute.Previous,
                    _ => throw Invalid($"第 {rounds.Count + 1} 关路径 {value} 无效；重试或回退须有预算及目标。")
                };
                rounds.Add(new(choices.AsReadOnly(), Read(row.Win, true), Read(row.Lose),
                    Read(row.Timeout), Read(row.Draw)));
            }
            if (spec.FirstCountField is { } key && (!key.StartsWith(owner.ModId + ":", StringComparison.Ordinal) ||
                owner.BattleFields?.GetValueOrDefault(key) is not { Scope: "battle", Type: "int", Writable: true }))
                throw Invalid("firstCountField 需要本包可由规则写入的 battle 整数字段。");
            var series = new BattleSeries(rounds.AsReadOnly(), spec.Count ?? rounds.Count, spec.Retries,
                spec.Confirm, spec.FirstCountField, spec.RestoreOnRetry);
            if (!series.AcceptsCount(series.Count))
                throw Invalid("count 应为 1～128；多关表不能超出表长。");
            if (spec.Carry is { } carry)
            {
                if (!owner.EnableCarry) throw Invalid("跨场携带需要本包必选 battle.modes 1.9。");
                var nodes = (carry.PauseAfter ?? []).ToFrozenSet();
                if (nodes.Count != (carry.PauseAfter?.Length ?? 0) || nodes.Any(n => !series.AcceptsCount(n)))
                    throw Invalid("pauseAfter 需要不重复且在关表范围内的关号。");
                // Bind saved draws to the ordered candidates (including duplicate weights), not just the map.
                var identity = new
                {
                    owner.ModId, entry, Sources = rounds.SelectMany(r => r.Entries).DistinctBy(e => e.Id)
                        .Select(e => new { e.Id, e.ModeId, e.OptionId, e.BattleId })
                };
                string schedule = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(identity)));
                series = series with { Carry = new(carry.Hp, carry.Mp, carry.Rage, carry.Buffs,
                    carry.Cooldowns, carry.Uses, carry.Roster, carry.Limits, nodes, schedule) };
            }
            bindings[entry.Id] = bindings[entry.Id] with { Series = series };
        }
    }
}
