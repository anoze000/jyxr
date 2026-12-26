using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static class BattleFeedbackLoader
{
    private sealed record Entry(string Slot, string Text, string? Event = null, string? Match = null,
        string? Style = null, string? Source = null, string? Key = null, int? Maximum = null,
        bool? Tooltip = null, Dictionary<string, string>? Locales = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static BattleFeedbackCatalog Read(IReadOnlyList<ModContentInput> inputs, IContentRepository content,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var lines = new Dictionary<string, FeedbackBinding>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "battle-feedback.json");
            if (!File.Exists(path)) continue;
            string at = $"{input.ModId}/{path}";
            if (!input.EnableBattleFeedback) throw new ContentLoadException($"{at} 需要本包必选 ui.battle.feedback 1.0。");
            try
            {
                var entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path), Options);
                if (entries is not { Length: > 0 and <= 256 }) throw new FormatException("每包须有 1–256 条反馈。");
                for (int i = 0; i < entries.Length; i++)
                {
                    at = $"{input.ModId}/{path}[{i}]";
                    var binding = Compile(entries[i] ?? throw new FormatException("空行。"), input, content)
                        with { Inspection = input.ConditionSource?.Inspection == true };
                    string key = binding.Identity;
                    if (lines.TryGetValue(key, out var old))
                    {
                        if (old.ModId == input.ModId) throw new FormatException($"重复反馈 {key}。");
                        warnings.Add(new(key, old.ModId, input.ModId, $"{at} 整行替换 {key}。"));
                    }
                    lines[key] = binding;
                    origins.Add(new("feedback", key, "", input.ModId, path, "row", i));
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
        }
        return lines.Count == 0 ? BattleFeedbackCatalog.Empty : new(lines.Values);
    }

    private static T Parse<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var parsed) && Enum.GetName(parsed) is { } name &&
        value == JsonNamingPolicy.CamelCase.ConvertName(name) ? parsed :
        throw new FormatException($"未知或未填写 {typeof(T).Name}：{value}。");

    private static FeedbackBinding Compile(Entry row, ModContentInput input, IContentRepository content)
    {
        var slot = Parse<FeedbackSlot>(row.Slot);
        MeterSource? source = null;
        BattleFactKind? kind = null;
        BattleFloatTextStyle? style = null;
        if (row.Match != null && string.IsNullOrWhiteSpace(row.Match))
            throw new FormatException("match 不能为空。");
        if (slot == FeedbackSlot.Meter)
        {
            source = Parse<MeterSource>(row.Source);
            if (row.Match != null && !content.TryGetCharacter(row.Match, out _))
                throw new FormatException($"找不到人物 {row.Match}。");
            if (row.Maximum is <= 0) throw new FormatException("maximum 必须为正整数。");
            if (source == MeterSource.State)
            {
                if (row.Match == null || !input.EnableBattleEvents || string.IsNullOrWhiteSpace(row.Key) ||
                    input.BattleFields?.GetValueOrDefault(row.Key) is not { Scope: "battle", Type: "int" })
                    throw new FormatException($"state 需要 match、本包 rules.windows 1.1 和本包 battle 整数键：{row.Key}。");
            }
            else if (source is MeterSource.BuffLevel or MeterSource.BuffTurns)
            {
                if (string.IsNullOrWhiteSpace(row.Key) || !content.TryGetBuff(row.Key, out _) || row.Maximum == null)
                    throw new FormatException($"状态读数须指定有效 key 和 maximum：{row.Key}。");
            }
            else if (row.Key != null) throw new FormatException("只有状态和战斗变量读数可填 key。");
        }
        else if (row.Source != null || row.Key != null || row.Maximum != null || row.Tooltip != null)
            throw new FormatException("只有 meter 可填 source、key、maximum、tooltip。");

        if (slot is FeedbackSlot.Float or FeedbackSlot.Log)
        {
            kind = Parse<BattleFactKind>(row.Event);
            if (kind == BattleFactKind.Moved)
                throw new FormatException("移动由位移演出接管，不提供 moved 反馈。");
            if (row.Match != null && (!FeedbackFields.IsBuff(kind) || !content.TryGetBuff(row.Match, out _)))
                throw new FormatException($"事件 match 只支持有效状态 ID：{row.Match}。");
        }
        else if (row.Event != null || slot == FeedbackSlot.Range && row.Match != null)
            throw new FormatException("仅日志或浮字可绑定 event，范围模板不支持 match。");
        if (row.Style != null)
        {
            if (slot != FeedbackSlot.Float) throw new FormatException("只有 float 可指定 style。");
            style = Parse<BattleFloatTextStyle>(row.Style);
        }
        var text = new RuleText(TextSlot.Feedback, row.Event ?? row.Slot, row.Text, row.Locales,
            feedback: new(slot, kind));
        return new(slot, text, input.ModId, kind, row.Match, style, source, row.Key, row.Maximum, row.Tooltip ?? true);
    }
}
