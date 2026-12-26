using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Content.Loading;

internal static class SoundBindingLoader
{
    private sealed record Entry(string Event, string Channel, string Key, string? Actor = null,
        string? Skill = null, string? Kind = null, string? Buff = null, string? Scene = null,
        string? Speaker = null, int? DelayMs = null, bool Restart = false, string[]? Next = null, int? Plays = null,
        string? Line = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    private static T Parse<T>(string? value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var parsed) && Enum.GetName(parsed) is { } name &&
        value == JsonNamingPolicy.CamelCase.ConvertName(name) ? parsed :
        throw new FormatException($"不支持的 {typeof(T).Name}：{value}。");

    internal static SoundCatalog Read(IReadOnlyList<ModContentInput> inputs, IContentRepository content,
        IReadOnlyList<MediaBinding> media, List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var keys = media.Where(m => m.Kind == MediaAssetKind.Audio).Select(m => m.Key).ToHashSet();
        var bindings = new Dictionary<string, (string Owner, SoundBinding Binding)>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "sound-bindings.json");
            if (!File.Exists(path)) continue;
            string at = $"{input.ModId}/{path}";
            if (!input.EnableSoundBindings) throw new ContentLoadException($"{at} 需要本包必选 ui.sound.bindings 1.0。");
            try
            {
                var rows = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path), Options);
                if (rows is not { Length: > 0 and <= 512 }) throw new FormatException("每包须有 1–512 条声音绑定。");
                for (int i = 0; i < rows.Length; i++)
                {
                    at = $"{input.ModId}/{path}[{i}]";
                    var row = rows[i] ?? throw new FormatException("空行。");
                    var channel = Parse<SoundChannel>(row.Channel);
                    var match = Validate(row, channel, content);
                    if (row.Line != null)
                    {
                        if (!input.EnableDialogueLines || match.Event != SoundEvent.Dialogue ||
                            content is not InMemoryContentRepository repository || !repository.DialogueKeys.Contains(row.Line))
                            throw new FormatException($"line 需要本包必选 ui.sound.bindings 1.1 和有效对白键：{row.Line}。");
                        match = match with { Line = row.Line };
                    }
                    string[] tracks = [row.Key, .. row.Next ?? []];
                    if (tracks.Length > 16) throw new FormatException("曲表最多 16 项。");
                    foreach (string id in tracks)
                        if (string.IsNullOrWhiteSpace(id) || !keys.Contains(id))
                            throw new FormatException($"缺少 audio 媒体索引：{id}。");
                    var key = $"{channel}:{match.Event}:{match.Kind}:{match.Actor?.Length ?? 0}:{match.Actor}:{match.Detail}";
                    if (match.Line != null) key = $"line:{match.Line.Length}:{match.Line}:{key}";
                    if (bindings.TryGetValue(key, out var old))
                    {
                        if (old.Owner == input.ModId) throw new FormatException($"重复声音绑定 {key}。");
                        warnings.Add(new(key, old.Owner, input.ModId, $"{at} 整项替换 {key}。"));
                    }
                    bindings[key] = (input.ModId, new(match, channel, Array.AsReadOnly(tracks),
                        row.Plays ?? 0, row.DelayMs ?? 0, row.Restart));
                    origins.Add(new("sound", key, "", input.ModId, path, "row", i));
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
        }
        return bindings.Count == 0 ? SoundCatalog.Empty : new(bindings.Values.Select(v => v.Binding));
    }

    private static SoundContext Validate(Entry row, SoundChannel channel, IContentRepository content)
    {
        var trigger = Parse<SoundEvent>(row.Event);
        bool scene = trigger is SoundEvent.Menu or SoundEvent.Map or SoundEvent.Battle or SoundEvent.Shop;
        bool skill = trigger is SoundEvent.Cast or SoundEvent.Impact or SoundEvent.Finish;
        bool status = trigger is SoundEvent.BuffApplied or SoundEvent.BuffRemoved or SoundEvent.BuffResisted;
        if (scene != (channel == SoundChannel.Music) || scene && row.DelayMs != null ||
            !scene && (row.Next != null || row.Plays != null) || row.Plays is < 0 or > 10000 ||
            row.DelayMs is < 0 or > 10000)
            throw new FormatException("场景仅支持 music、next 和 plays；短音仅支持 sfx 或 voice 及 delayMs。次数和毫秒范围 0–10000。");
        if (row.Scene is { } id && !(trigger switch
            {
                SoundEvent.Map => content.TryGetMap(id, out _),
                SoundEvent.Shop => content.TryGetShop(id, out _),
                SoundEvent.Battle => content.TryGetBattle(id, out _),
                _ => false
            })) throw new FormatException($"场景与事件不匹配：{id}。");
        if (row.Speaker != null && (trigger != SoundEvent.Dialogue || string.IsNullOrWhiteSpace(row.Speaker)
            || row.Speaker != row.Speaker.Trim())) throw new FormatException("speaker 仅适用于对白，须填写非空发言人。");
        if (row.Actor != null && (scene || trigger == SoundEvent.Dialogue || !content.TryGetCharacter(row.Actor, out _)))
            throw new FormatException($"人物与事件不匹配：{row.Actor}。");
        if (row.Buff != null && (!status || !content.TryGetBuff(row.Buff, out _)))
            throw new FormatException($"状态与事件不匹配：{row.Buff}。");
        SkillKind? kind = row.Kind == null ? null : Parse<SkillKind>(row.Kind);
        if ((row.Skill == null) != (kind == null) || row.Skill != null &&
            (!skill || !BattleVisualLoader.HasSkill(content, kind!.Value, row.Skill)))
            throw new FormatException($"技能与事件不匹配：{kind}/{row.Skill}。");
        return new(trigger, row.Actor, row.Skill ?? row.Buff ?? row.Scene ?? row.Speaker, kind);
    }
}
