using System.Collections.Frozen;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record ControlSpec(string Handoff = "selection", string OnTakeover = "rollback",
        bool WaitFrame = false, OverrideSpec[]? Overrides = null, GaugeSpec? Gauge = null);
    private sealed record OverrideSpec(string Target, string Owner, string? Buff = null, string? Phase = null);
    private sealed record GaugeSpec(string Target, string Mode, string? Buff = null, string[]? Unless = null);

    private static BattleControl ParseControl(ModContentInput owner, string id, ControlSpec spec,
        InMemoryContentRepository repository)
    {
        ContentLoadException Issue(string message) => Error(owner, $"{id}/control：{message}");
        if (spec.Handoff is not ("selection" or "nextAction") || spec.OnTakeover is not ("rollback" or "stay"))
            throw Issue("接管时点或移动处理无效。");
        bool Target(string key) => ValidCombatant(key, repository);
        bool Buff(string key) => Valid(key) && repository.Buffs.ContainsKey(key);

        var rules = new List<ControlOverride>();
        var unique = new HashSet<(string, string?, string?)>();
        foreach (var row in spec.Overrides ?? [])
        {
            if (row == null || !Target(row.Target) || row.Owner is not ("manual" or "auto") ||
                row.Buff != null && !Buff(row.Buff) || row.Phase != null && !Valid(row.Phase) ||
                !unique.Add((row.Target, row.Buff, row.Phase)))
                throw Issue($"控制对象、方式、状态或阶段无效，或条件重复：{row?.Target}。");
            rules.Add(new(row.Target, row.Owner == "auto", row.Buff, row.Phase));
        }
        ControlGauge? gauge = null;
        if (spec.Gauge is { } g)
        {
            var unless = g.Unless ?? [];
            if (!Target(g.Target) || g.Mode is not ("carry" or "ready" or "clear") ||
                (g.Mode == "clear" ? g.Buff != null || unless.Length > 0 : g.Buff == null || !Buff(g.Buff)) ||
                unless.Any(b => !Buff(b) || b == g.Buff) || unless.Distinct().Count() != unless.Length)
                throw Issue("行动量规则需要合法对象、保留状态和互斥状态。");
            gauge = new(g.Target, g.Buff, unless.ToFrozenSet(StringComparer.Ordinal), g.Mode == "ready");
        }
        return new(spec.Handoff == "nextAction", spec.OnTakeover == "rollback", spec.WaitFrame,
            rules.AsReadOnly(), gauge);
    }

    private static void ValidateControl(ModContentInput owner, string id, BattleControl control,
        BattleModeParameters parameters, BattleDefinition battle)
    {
        if (parameters.Deployment == null) throw Error(owner, $"{id} 控制权策略须声明 deployment。");
        if ((control.Overrides.Any(r => r.Target == "boss") || control.Gauge?.Target == "boss") &&
            (parameters.Encounter == null || !battle.RandomParticipants.Any(p => p.Boss)))
            throw Error(owner, $"{id} boss 需要 encounter 与首领随机位。");
        foreach (var row in control.Overrides)
            if (row.Phase != null && parameters.Field?.Phases.ContainsKey(row.Phase) != true)
                throw Error(owner, $"{id} 控制权引用未知阶段 {row.Phase}。");
    }
}
