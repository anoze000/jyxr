using System.Collections.Frozen;
using System.Text.Json;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private const string FileName = "battle-modes.json";
    private static readonly JsonSerializerOptions Options = new(JsonContentLoader.ContentJson)
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    private sealed record Document(Mode[]? Modes = null, Entry[]? Entries = null);
    private sealed record Mode(string Id, string? Extends = null, Settings? Parameters = null);
    private sealed record Entry(string Id, string Mode, string Battle, string? Option = null,
        Settings? Parameters = null, SeriesSpec? Series = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        Game.Core.Battle.BattleStatisticsPolicy? Statistics = null,
        [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
        BattleRewards? Rewards = null);
    private sealed record Settings(string? Difficulty = null, bool? RoundScaling = null,
        double? ExperienceMultiplier = null, Dictionary<string, JsonElement>? InitialFields = null,
        Deployment? Deployment = null, Encounter? Encounter = null, FieldSpec? Field = null,
        ObjectiveSpec? Objectives = null, ControlSpec? Control = null, CandidateSpec? Candidates = null,
        BattleStrategy[]? Strategy = null, BattleExchange[]? Exchange = null, BattleAdaptation? Adaptation = null);
    private sealed record Deployment(int? Minimum = null, int? Maximum = null, bool Duel = false,
        string[]? Required = null, string[]? Forbidden = null, Dictionary<string, int>? Bindings = null,
        GridPosition[]? ExcludedPositions = null, BattlePlacement[]? Placements = null);

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository)
    {
        var modes = new Dictionary<string, (Mode Spec, ModContentInput Owner)>(StringComparer.Ordinal);
        var entries = new Dictionary<string, (Entry Spec, ModContentInput Owner)>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, FileName);
            if (!File.Exists(path)) continue;
            if (!input.EnableBattleModes) throw Error(input, "需要本包必选 battle.modes 1.0。");
            Document doc;
            try
            {
                doc = JsonSerializer.Deserialize<Document>(File.ReadAllText(path), Options)
                    ?? throw Error(input, "需要模式对象。");
            }
            catch (JsonException e) { throw new ContentLoadException($"{input.ModId}/{FileName}: {e.Message}", e); }

            foreach (var mode in doc.Modes ?? [])
            {
                if (mode == null || !Valid(mode.Id) || mode.Extends != null && !Valid(mode.Extends))
                    throw Error(input, "模式或父模式键无效。");
                if (!modes.TryAdd(mode.Id, (mode, input)))
                    throw Error(input, $"重复模式 {mode.Id}，已有来源 {modes[mode.Id].Owner.ModId}。");
            }
            foreach (var entry in doc.Entries ?? [])
            {
                if (entry == null || !Valid(entry.Id) || !Valid(entry.Mode) || entry.Option != null && !Valid(entry.Option))
                    throw Error(input, "入口、模式或选项键无效。");
                if (string.IsNullOrWhiteSpace(entry.Battle) || !repository.Battles.ContainsKey(entry.Battle))
                    throw Error(input, $"{entry.Id} 未知战场 {entry.Battle}。");
                if (!entries.TryAdd(entry.Id, (entry, input)))
                    throw Error(input, $"重复入口 {entry.Id}，已有来源 {entries[entry.Id].Owner.ModId}。");
            }
        }

        var resolved = new Dictionary<string, BattleModeParameters>(StringComparer.Ordinal);
        // Resolve forward references without depending on package order or recursive call depth.
        foreach (var (mode, owner) in modes.Values)
        {
            var chain = new Stack<(Mode Spec, ModContentInput Owner)>();
            var pending = new HashSet<string>(StringComparer.Ordinal);
            string? key = mode.Id;
            BattleModeParameters? inherited = null;
            while (key != null && !resolved.TryGetValue(key, out inherited))
            {
                if (!pending.Add(key)) throw Error(owner, $"{mode.Id} 循环继承 {key}。");
                if (!modes.TryGetValue(key, out var item)) throw Error(owner, $"{mode.Id} 未知父模式 {key}。");
                chain.Push(item);
                key = item.Spec.Extends;
            }
            while (chain.TryPop(out var item))
            {
                inherited = Merge(item.Owner, item.Spec.Id, inherited, item.Spec.Parameters, repository);
                resolved.Add(item.Spec.Id, inherited);
            }
        }
        var bindings = new Dictionary<string, BattleEntry>(StringComparer.Ordinal);
        foreach (var (entry, owner) in entries.Values)
        {
            if (!resolved.TryGetValue(entry.Mode, out var mode))
                throw Error(owner, $"{entry.Id} 未知模式 {entry.Mode}。");
            var parameters = Merge(owner, entry.Id, mode, entry.Parameters, repository);
            if (parameters.Candidates != null && parameters.Deployment == null)
                throw Error(owner, $"{entry.Id} AI 候选须声明 deployment。");
            if (parameters.Strategy != null)
                ValidateStrategy(owner, entry.Id, parameters, repository.Battles[entry.Battle]);
            if (parameters.Control is { } control)
                ValidateControl(owner, entry.Id, control, parameters, repository.Battles[entry.Battle]);
            if (parameters.Objectives is { } goals)
                ValidateObjectives(owner, entry.Id, goals, parameters, repository.Battles[entry.Battle]);
            if (parameters.Field != null && parameters.Deployment == null)
                throw Error(owner, $"{entry.Id} 战场临时规则须声明 deployment，以校验出战与增援站位。");
            if (parameters.Field is { } field && (parameters.Encounter == null ||
                !repository.Battles[entry.Battle].RandomParticipants.Any(p => p.Boss)) &&
                (field.Events.Any(e => e.Watch == "boss") ||
                 field.Always.Concat(field.Phases.Values.SelectMany(rows => rows)).Any(m => m.Target == "boss")))
                throw Error(owner, $"{entry.Id} boss 需要 encounter 与首领随机位。");
            if (parameters.Encounter is { } encounter)
            {
                if (parameters.Deployment == null)
                    throw Error(owner, $"{entry.Id} 随机阵容须声明 deployment，以校验选人和站位。");
                if (encounter.Slots.Count != repository.Battles[entry.Battle].RandomParticipants.Count)
                    throw Error(owner, $"{entry.Id} 随机位数量与 randomParticipants 不一致。");
            }
            if (parameters.Deployment != null && !owner.EnableDeployment)
                throw Error(owner, $"{entry.Id} 继承布阵需要本包必选 battle.modes 1.1。");
            try
            {
                if (entry.Statistics is { } stats)
                {
                    if (!owner.EnableStatistics) throw Error(owner, $"{entry.Id} 统计需要本包必选 battle.modes 1.10。");
                    int[] weights = [stats.Damage, stats.Taken, stats.Healing, stats.Kill];
                    if (weights.Any(w => w is < 0 or > 1000000) || weights.All(w => w == 0))
                        throw Error(owner, $"{entry.Id} 统计权重须在 0～1000000，至少一项非零。");
                }
                bindings.Add(entry.Id, new(entry.Id, entry.Mode, entry.Battle, entry.Option ?? entry.Id, parameters)
                {
                    Statistics = entry.Statistics,
                    Rewards = ValidateRewards(owner, entry, repository),
                    Formation = parameters.Deployment?.Arrange(repository.Battles[entry.Battle])
                });
            }
            catch (InvalidOperationException e) { throw Error(owner, $"{entry.Id}：{e.Message}"); }
        }
        BindSeries(entries, bindings);
        repository.BattleEntries = bindings.ToFrozenDictionary(StringComparer.Ordinal);
        repository.RewardReaders = inputs.Where(x => x.EnableRewards && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.StatisticsReaders = inputs.Where(x => x.EnableStatistics && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.CarryReaders = inputs.Where(x => x.EnableCarry)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.SeriesReaders = inputs.Where(x => x.EnableSeries && x.EnableBattleModes && x.EnableDeployment)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.CenterValueReaders = inputs.Where(x => x.EnableCenterValues)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.StrategyReaders = inputs.Where(x => x.EnableStrategy && x.EnableCandidates && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.CandidateReaders = inputs.Where(x => x.EnableCandidates && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.ControlReaders = inputs.Where(x => x.EnableControl && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.ObjectiveReaders = inputs.Where(x => x.EnableObjectives && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.FieldReaders = inputs.Where(x => x.EnableFieldRules && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.EncounterReaders = inputs.Where(x => x.EnableEncounter && x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.DeploymentReaders = inputs.Where(x => x.EnableDeployment && x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        repository.BattleModeReaders = inputs.Where(x => x.EnableBattleModes)
            .Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
    }

    private static BattleModeParameters Merge(ModContentInput owner, string id,
        BattleModeParameters? inherited, Settings? values, InMemoryContentRepository repository)
    {
        if (!owner.EnableCenterValues && (inherited?.Adaptation != null || values?.Adaptation != null ||
            inherited?.Exchange != null || values?.Exchange != null ||
            inherited?.Strategy?.Any(s => s.CenterValue != null || s.Quotes != null || s.Search != null) == true ||
            values?.Strategy?.Any(s => s?.CenterValue != null || s?.Quotes != null || s?.Search != null) == true))
            throw Error(owner, $"{id} 战中移交、换形、重登或独立估值需要本包必选 battle.modes 1.12。");
        if (values?.Adaptation is { } a &&
            (!ValidCombatant(a.Actor,repository) || !a.Refresh && a.MirrorSkill == null ||
             a.MirrorSkill != null && (a.Actor.StartsWith("member:",StringComparison.Ordinal) ||
                 repository.ExternalSkills.ContainsKey(a.MirrorSkill) == repository.SpecialSkills.ContainsKey(a.MirrorSkill)) ||
             !a.Refresh && (a.SelfBuff != null || a.CleanTarget != null) ||
             (a.CleanTarget == null) != (a.CleanBuff == null) ||
             a.CleanTarget != null && (!ValidCombatant(a.CleanTarget,repository) || !repository.Buffs.ContainsKey(a.CleanBuff!)) ||
             a.SelfBuff != null && !repository.Buffs.ContainsKey(a.SelfBuff)))
            throw Error(owner, $"{id}/adaptation：行动者、临时招式、状态或解除对象无效。");
        if ((inherited?.Strategy != null || values?.Strategy != null) && !owner.EnableStrategy)
            throw Error(owner, $"{id} AI 策略需要本包必选 battle.modes 1.7。");
        if ((inherited?.Candidates != null || values?.Candidates != null) && !owner.EnableCandidates)
            throw Error(owner, $"{id} AI 候选需要本包必选 battle.modes 1.6。");
        if ((inherited?.Control != null || values?.Control != null) && !owner.EnableControl)
            throw Error(owner, $"{id} 控制权策略需要本包必选 battle.modes 1.5。");
        if ((inherited?.Objectives != null || values?.Objectives != null) && !owner.EnableObjectives)
            throw Error(owner, $"{id} 特殊胜负需要本包必选 battle.modes 1.4。");
        if ((inherited?.Field != null || values?.Field != null) && !owner.EnableFieldRules)
            throw Error(owner, $"{id} 战场临时规则需要本包必选 battle.modes 1.3。");
        if (inherited?.Encounter != null && !owner.EnableEncounter)
            throw Error(owner, $"{id} 继承随机阵容需要本包必选 battle.modes 1.2。");
        if (values?.ExperienceMultiplier is double rate && (!double.IsFinite(rate) || rate is < 0 or > 1000))
            throw Error(owner, $"{id} 经验倍率须在 0～1000 之间。");
        GameDifficulty? difficulty = values?.Difficulty switch
        {
            null => inherited?.Difficulty,
            "normal" => GameDifficulty.Normal,
            "hard" => GameDifficulty.Hard,
            "crazy" => GameDifficulty.Crazy,
            _ => throw Error(owner, $"{id} 难度无效：{values.Difficulty}。")
        };
        var fields = inherited?.InitialFields ?? FrozenDictionary<string, ExpressionValue>.Empty;
        if (values?.InitialFields is { Count: > 0 } overrides)
        {
            var merged = new Dictionary<string, ExpressionValue>(fields, StringComparer.Ordinal);
            foreach (var (key, value) in overrides)
            {
                if (!key.StartsWith(owner.ModId + ":", StringComparison.Ordinal) ||
                    owner.BattleFields?.GetValueOrDefault(key) is not { Scope: "battle", Writable: true } declaration)
                    throw Error(owner, $"{id} 只能初始化本包可写的战斗域字段 {key}。");
                merged[key] = declaration.Type switch
                {
                    "int" when value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) =>
                        ExpressionValue.FromNumber(n),
                    "number" when value.ValueKind == JsonValueKind.Number && double.IsFinite(value.GetDouble()) =>
                        ExpressionValue.FromNumber(value.GetDouble()),
                    "bool" when value.ValueKind is JsonValueKind.True or JsonValueKind.False =>
                        ExpressionValue.FromBoolean(value.GetBoolean()),
                    "text" when value.ValueKind == JsonValueKind.String => ExpressionValue.FromString(value.GetString()!),
                    _ => throw Error(owner, $"{id} 字段 {key} 需要 {declaration.Type}。")
                };
            }
            fields = merged.ToFrozenDictionary(StringComparer.Ordinal);
        }
        return new(difficulty, values?.RoundScaling ?? inherited?.RoundScaling,
            values?.ExperienceMultiplier ?? inherited?.ExperienceMultiplier, fields)
        {
            Deployment = values?.Deployment is { } policy
                ? ParseDeployment(owner, id, policy) : inherited?.Deployment,
            Encounter = values?.Encounter is { } encounter
                ? ParseEncounter(owner, id, encounter, repository) : inherited?.Encounter,
            Candidates = values?.Candidates is { } candidates
                ? ParseCandidates(owner, id, candidates, repository) : inherited?.Candidates,
            Strategy = values?.Strategy is { } rows
                ? ParseStrategy(owner, id, rows, repository) : inherited?.Strategy,
            Exchange = values?.Exchange is { } exchange
                ? ParseExchange(owner, id, exchange, repository) : inherited?.Exchange,
            Adaptation = values?.Adaptation ?? inherited?.Adaptation,
            Control = values?.Control is { } control
                ? ParseControl(owner, id, control, repository) : inherited?.Control,
            Objectives = values?.Objectives is { } objectives
                ? ParseObjectives(owner, id, objectives, repository) : inherited?.Objectives,
            Field = values?.Field is { } field ? ParseField(owner, id, field, repository) : inherited?.Field
        };
    }

    private static BattleDeployment ParseDeployment(ModContentInput owner, string id, Deployment deployment)
    {
        if (!owner.EnableDeployment) throw Error(owner, $"{id} 的 deployment 需要本包必选 battle.modes 1.1。");
        const int capacity = BattleDeployment.Width * BattleDeployment.Height;
        var required = deployment.Required ?? [];
        var forbidden = deployment.Forbidden ?? [];
        var bindings = deployment.Bindings ?? [];
        var excluded = deployment.ExcludedPositions ?? [];
        var placements = deployment.Placements ?? [];
        if (deployment.Minimum is < 0 or > capacity || deployment.Maximum is < 0 or > capacity ||
            deployment.Minimum > deployment.Maximum ||
            deployment.Duel && (deployment.Minimum is not (null or 1) || deployment.Maximum is not (null or 1)))
            throw Error(owner, $"{id} 出战人数范围或单挑人数冲突。");
        if (required.Concat(forbidden).Concat(bindings.Keys).Any(key => !Valid(key)) ||
            required.Distinct(StringComparer.Ordinal).Count() != required.Length ||
            forbidden.Distinct(StringComparer.Ordinal).Count() != forbidden.Length)
            throw Error(owner, $"{id} 出战名单含空白或重复人物键。");
        if (bindings.Values.Any(index => index < 0) || bindings.Values.Distinct().Count() != bindings.Count)
            throw Error(owner, $"{id} 绑定出战位必须非负且不重复。");
        if (required.Concat(bindings.Keys).Intersect(forbidden, StringComparer.Ordinal).Any())
            throw Error(owner, $"{id} 必选或绑定人物同时被禁选。");
        if (excluded.Distinct().Count() != excluded.Length || excluded.Any(p => !BattleDeployment.OnBoard(p)))
            throw Error(owner, $"{id} 禁止初始站位越界或重复。");
        if (placements.Any(x => x == null || x.Participant < 0 ||
                x.Team is not (null or 1 or 2) || x.Facing is not (null or 0 or 1) ||
                x.Position is { } pos && !BattleDeployment.OnBoard(pos) ||
                x.Position == null && x.Team == null && x.Facing == null) ||
            placements.Select(x => x.Participant).Distinct().Count() != placements.Length)
            throw Error(owner, $"{id} 布阵覆盖项重复、越界或无效。");
        return new(deployment.Minimum, deployment.Maximum, deployment.Duel,
            required.ToFrozenSet(StringComparer.Ordinal), forbidden.ToFrozenSet(StringComparer.Ordinal),
            bindings.ToFrozenDictionary(StringComparer.Ordinal), excluded.ToFrozenSet(), Array.AsReadOnly(placements));
    }

    private static bool Valid(string key) => !string.IsNullOrWhiteSpace(key) && !key.Any(char.IsWhiteSpace);
    private static ContentLoadException Error(ModContentInput owner, string reason) =>
        new($"{owner.ModId}/data/{FileName}：{reason}");
}
