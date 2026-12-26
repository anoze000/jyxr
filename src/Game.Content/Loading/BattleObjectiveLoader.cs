using System.Collections.Frozen;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record ObjectiveSpec(GoalSpec[] Rules, string Surrender = "lose");
    private sealed record GoalSpec(string Id, string Result, string? Reason = null, int Priority = 0,
        string At = "any", TestSpec[]? All = null, TestSpec[]? Any = null);
    private sealed record TestSpec(string Kind, string? Target = null, int? Value = null,
        int? Min = null, int? Max = null, GridPosition[]? Positions = null);

    private static BattleObjectives ParseObjectives(ModContentInput owner, string id, ObjectiveSpec spec,
        InMemoryContentRepository repository)
    {
        ContentLoadException Issue(string message) => Error(owner, $"{id}/objectives：{message}");
        var surrender = spec.Surrender switch
        {
            "lose" => SurrenderPolicy.Lose, "disabled" => SurrenderPolicy.Disabled, "draw" => SurrenderPolicy.Draw,
            _ => throw Issue("surrender 只允许 lose、draw 或 disabled。")
        };
        if (spec.Rules is not { Length: > 0 }) throw Issue("缺少胜负条件。");
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var rules = new List<BattleObjective>();
        foreach (var row in spec.Rules)
        {
            if (row == null || !Valid(row.Id) || !keys.Add(row.Id) ||
                row.Reason != null && string.IsNullOrWhiteSpace(row.Reason))
                throw Issue($"规则键为空、重复或原因无效：{row?.Id}。");
            var result = row.Result switch
            {
                "win" => ObjectiveResult.Win, "lose" => ObjectiveResult.Lose,
                "draw" => ObjectiveResult.Draw, "timeout" => ObjectiveResult.Timeout,
                _ => throw Issue($"{row.Id} 结果无效。")
            };
            var at = row.At switch
            {
                "any" => ObjectiveCheck.Any, "start" => ObjectiveCheck.Start, "tick" => ObjectiveCheck.Tick,
                "actionStart" => ObjectiveCheck.ActionStart, "move" => ObjectiveCheck.Move,
                "actionEnd" => ObjectiveCheck.ActionEnd,
                _ => throw Issue($"{row.Id} 检查时点无效。")
            };
            var tests = row.All ?? row.Any;
            if (tests is not { Length: > 0 } || row.All != null && row.Any != null)
                throw Issue($"{row.Id} 需要且仅需非空 all 或 any。");
            var conditions = new List<ObjectiveCondition>();
            foreach (var test in tests)
            {
                if (test == null) throw Issue($"{row.Id} 条件为空。");
                var kind = test.Kind switch
                {
                    "ticks" => ObjectiveKind.Ticks, "rounds" => ObjectiveKind.Rounds,
                    "actions" => ObjectiveKind.Actions, "alive" => ObjectiveKind.Alive,
                    "defeated" => ObjectiveKind.Defeated, "count" => ObjectiveKind.Count,
                    "occupy" => ObjectiveKind.Occupy, "phase" => ObjectiveKind.Phase,
                    _ => throw Issue($"{row.Id} 条件类型无效：{test.Kind}。")
                };
                var target = test.Target;
                bool unit = target != null && (target is "all" or "team:1" or "team:2" or "boss" ||
                    target.StartsWith("member:", StringComparison.Ordinal) && Valid(target[7..]) ||
                    target.StartsWith("character:", StringComparison.Ordinal) &&
                    Valid(target[10..]) && repository.Characters.ContainsKey(target[10..]));
                bool bounded = test.Min != null || test.Max != null;
                bool valid = kind switch
                {
                    ObjectiveKind.Ticks or ObjectiveKind.Rounds or ObjectiveKind.Actions =>
                        test.Value > 0 && target == null && !bounded && test.Positions == null &&
                        at != ObjectiveCheck.Start,
                    ObjectiveKind.Count => unit && bounded && test.Min is not < 0 && test.Max is not < 0 &&
                        !(test.Min > test.Max) && test.Value == null && test.Positions == null,
                    ObjectiveKind.Occupy => unit && test.Value == null && !bounded &&
                        test.Positions is { Length: > 0 } cells && cells.All(BattleDeployment.OnBoard) &&
                        cells.Distinct().Count() == cells.Length,
                    _ => (kind == ObjectiveKind.Phase ? target != null && Valid(target) : unit) &&
                        !bounded && test.Value == null && test.Positions == null
                };
                if (!valid) throw Issue($"{row.Id}/{test.Kind} 目标、参数或范围无效。");
                conditions.Add(new(kind, target, test.Value ?? 0, test.Min ?? 0,
                    test.Max ?? int.MaxValue, test.Positions?.ToFrozenSet()));
            }
            rules.Add(new(row.Id, row.Reason ?? row.Id, row.Priority, result, at, row.All != null,
                conditions.AsReadOnly()));
        }
        return new(Array.AsReadOnly(rules.OrderByDescending(x => x.Priority).ToArray()), surrender);
    }

    // References are checked on the final entry, after inheritance and any field replacement.
    private static void ValidateObjectives(ModContentInput owner, string entry, BattleObjectives goals,
        BattleModeParameters parameters, BattleDefinition battle)
    {
        if (parameters.Deployment == null)
            throw Error(owner, $"{entry} 特殊胜负须声明 deployment。");
        foreach (var rule in goals.Rules)
        foreach (var test in rule.Conditions)
        {
            if (test.Kind == ObjectiveKind.Phase)
            {
                if (parameters.Field?.Phases.ContainsKey(test.Target!) != true)
                    throw Error(owner, $"{entry}/{rule.Id} 未知战场阶段 {test.Target}。");
            }
            else if (test.Target == "boss" && (parameters.Encounter == null ||
                !battle.RandomParticipants.Any(p => p.Boss)))
                throw Error(owner, $"{entry}/{rule.Id} boss 需要 encounter 与首领随机位。");
        }
    }
}
