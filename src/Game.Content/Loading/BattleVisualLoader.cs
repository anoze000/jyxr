using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Content.Loading;

internal static class BattleVisualLoader
{
    private sealed record Entry(string Key, string Action, string? Actor = null, string? Pose = null,
        string? Buff = null, int? Priority = null, string? Kind = null, string? Skill = null,
        string? Moment = null, string? Anchor = null, string Direction = "facing", bool Mirror = true,
        int X = 0, int Y = 0, int Layer = 0);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    private static T Parse<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var parsed) && Enum.GetName(parsed) is { } name &&
        value == JsonNamingPolicy.CamelCase.ConvertName(name) ? parsed :
        throw new FormatException($"未知或未填写 {typeof(T).Name}：{value}。");

    internal static BattleVisualCatalog Read(IReadOnlyList<ModContentInput> inputs, IContentRepository content,
        IReadOnlyList<MediaBinding> media, List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var clips = media.Where(x => x.Frame == 1 && x.Direction is "left" or "right")
            .Select(x => (x.Key, x.Action, x.Direction)).ToHashSet();
        var actors = new Dictionary<(string Actor, BattlePose Pose, string? Buff), PoseBinding>();
        var effects = new Dictionary<(SkillKind, string, VisualMoment, VisualAnchor, int), CastVisual>();
        var owners = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "battle-visuals.json");
            if (!File.Exists(path)) continue;
            string at = $"{input.ModId}/{path}";
            if (!input.EnableBattleVisuals) throw new ContentLoadException($"{at} 需要本包必选 ui.battle.visuals 1.0。");
            try
            {
                var entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path), Options);
                if (entries is not { Length: > 0 and <= 512 }) throw new FormatException("每包须有 1–512 条战斗画面绑定。");
                for (int i = 0; i < entries.Length; i++)
                {
                    at = $"{input.ModId}/{path}[{i}]";
                    var row = entries[i] ?? throw new FormatException("空行。");
                    if (row.X is < -4096 or > 4096 || row.Y is < -4096 or > 4096 || row.Layer is < -16 or > 8)
                        throw new FormatException("偏移须在 ±4096 像素内，layer 须在 -16 至 8。");
                    var clip = new VisualClip(row.Key, row.Action, Parse<VisualDirection>(row.Direction),
                        row.Mirror, row.X, row.Y, row.Layer);
                    bool left = clips.Contains((row.Key,row.Action,"left"));
                    bool right = clips.Contains((row.Key,row.Action,"right"));
                    if (!left && !right || !row.Mirror && (clip.Direction != VisualDirection.Right && !left ||
                        clip.Direction != VisualDirection.Left && !right))
                        throw new FormatException($"找不到所需方向帧：{row.Key}/{row.Action}。");
                    string key;
                    if (row.Actor != null)
                    {
                        if (row.Actor.Length == 0 || !content.TryGetCharacter(row.Actor, out _) ||
                            row.Skill != null || row.Kind != null || row.Anchor != null || row.Moment != null ||
                            row.Buff == null && row.Priority != null || row.Buff != null &&
                            (string.IsNullOrWhiteSpace(row.Buff) || !content.TryGetBuff(row.Buff, out _)))
                            throw new FormatException($"人物、变身状态或动作字段不合法：{row.Actor}/{row.Buff}。");
                        var pose = Parse<BattlePose>(row.Pose);
                        key = $"actor:{row.Actor.Length}:{row.Actor}:{pose}:{row.Buff}";
                        actors[(row.Actor,pose,row.Buff)] = new(row.Actor,pose,row.Buff,row.Priority ?? 0,clip);
                    }
                    else
                    {
                        if (row.Pose != null || row.Priority != null || row.Buff != null || string.IsNullOrWhiteSpace(row.Skill))
                            throw new FormatException("技能特效须填写 skill，不接受角色动作字段。");
                        var kind = Parse<SkillKind>(row.Kind);
                        if (!HasSkill(content, kind, row.Skill)) throw new FormatException($"未找到 {kind} 技能 {row.Skill}。");
                        var moment = Parse<VisualMoment>(row.Moment);
                        var anchor = Parse<VisualAnchor>(row.Anchor);
                        key = $"skill:{kind}:{row.Skill}:{moment}:{anchor}:{row.Layer}";
                        effects[(kind,row.Skill,moment,anchor,row.Layer)] = new(kind,row.Skill,moment,anchor,clip);
                    }
                    if (owners.TryGetValue(key, out var old))
                    {
                        if (old == input.ModId) throw new FormatException($"重复战斗画面绑定 {key}。");
                        warnings.Add(new(key, old, input.ModId, $"{at} 整项替换 {key}。"));
                    }
                    owners[key] = input.ModId;
                    origins.Add(new("visual", key, "", input.ModId, path, "row", i));
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
        }
        foreach (var form in actors.Values.Where(a => a.Buff != null).GroupBy(a => (a.Actor, a.Buff)))
            if (!form.Any(a => a.Pose == BattlePose.Idle) || form.Select(a => a.Priority).Distinct().Count() != 1)
                throw new ContentLoadException($"变身 {form.Key} 需要 idle，各动作 priority 必须一致。");
        return owners.Count == 0 ? BattleVisualCatalog.Empty : new(actors.Values, effects.Values);
    }

    internal static bool HasSkill(IContentRepository content, SkillKind kind, string id) => kind switch
    {
        SkillKind.External => content.TryGetExternalSkill(id, out _),
        SkillKind.Internal => content.TryGetInternalSkill(id, out _),
        SkillKind.Special => content.TryGetSpecialSkill(id, out _),
        SkillKind.Legend => content.GetLegendSkills().Any(x => x.Id == id),
        SkillKind.Form => content.GetExternalSkills().Any(x => x.FormSkills.Any(f => f.Id == id)) ||
            content.GetInternalSkills().Any(x => x.FormSkills.Any(f => f.Id == id)),
        _ => false
    };
}
