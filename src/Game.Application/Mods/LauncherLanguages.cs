using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;

namespace Game.Application.Mods;

// Missing preferences follow the game's actual interface language, not the launcher's request.
public sealed record DialogueLanguages(string? Subtitles = null, string? Voice = null)
{
    public const string Original = "original", Muted = "muted";
    public string? VoiceLocale(string display) => Voice is Original or Muted ? null : Voice ?? display;
    internal DialogueLanguages Normalize() => new(Subtitles == null ? null : LanguageTag.Normalize(Subtitles),
        Voice is null or Original or Muted ? Voice : LanguageTag.Normalize(Voice));
}

// Keep the launcher, the selected game's order and its display preferences in one atomic file.
// Null global keeps the old host locale; missing game entries inherit the global choice.
[JsonConverter(typeof(LauncherLanguages.Converter))]
public sealed class LauncherLanguages
{
    public static readonly LauncherLanguages Empty = new(null, new(), new());
    public string? Global { get; }
    public IReadOnlyDictionary<string, string> Games { get; }
    private readonly FrozenDictionary<string, DialogueLanguages> _dialogue;
    public DialogueLanguages DialogueFor(string id) => _dialogue.GetValueOrDefault(id) ?? new();

    private LauncherLanguages(string? global, Dictionary<string, string> games, Dictionary<string, DialogueLanguages> dialogue)
    {
        Global = global;
        Games = games.ToFrozenDictionary(StringComparer.Ordinal);
        _dialogue = dialogue.ToFrozenDictionary(StringComparer.Ordinal);
    }

    public string? ForGame(string id) => Games.GetValueOrDefault(id) ?? Global;

    public static bool IsLauncherLanguage(string? tag) => tag is "zh-Hans" or "zh-Hant" or "en";

    public LauncherLanguages? Apply(string? global, string? game, string? selection, DialogueLanguages? media = null)
    {
        if (global != null && !IsLauncherLanguage(global))
            throw new ArgumentException("启动器没有该语言。", nameof(global));
        var games = new Dictionary<string, string>(Games, StringComparer.Ordinal);
        var dialogue = new Dictionary<string, DialogueLanguages>(_dialogue, StringComparer.Ordinal);
        if (!string.IsNullOrEmpty(game))
        {
            if (selection == null) games.Remove(game);
            else games[game] = LanguageTag.Normalize(selection);
            if (media is { Subtitles: null, Voice: null }) dialogue.Remove(game);
            else if (media != null) dialogue[game] = media.Normalize();
        }
        return global == null && games.Count == 0 && dialogue.Count == 0 ? null : new(global, games, dialogue);
    }

    public sealed class Converter : JsonConverter<LauncherLanguages>
    {
        public override LauncherLanguages? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var block = JsonDocument.ParseValue(ref reader);
            if (block.RootElement.ValueKind != JsonValueKind.Object) return null;
            string? global = null;
            var games = new Dictionary<string, string>(StringComparer.Ordinal);
            var dialogue = new Dictionary<string, DialogueLanguages>(StringComparer.Ordinal);
            foreach (var part in block.RootElement.EnumerateObject())
            {
                if (part.Name.Equals("Dialogue", StringComparison.OrdinalIgnoreCase) && part.Value.ValueKind == JsonValueKind.Object)
                    foreach (var game in part.Value.EnumerateObject())
                    {
                        if (game.Name.Length == 0 || game.Value.ValueKind != JsonValueKind.Object) continue;
                        string? ReadString(string key) => game.Value.TryGetProperty(key, out var field) &&
                            field.ValueKind == JsonValueKind.String ? field.GetString() : null;
                        var subtitles = LanguageTag.TryNormalize(ReadString("Subtitles"));
                        var voice = ReadString("Voice");
                        if (voice is not (DialogueLanguages.Original or DialogueLanguages.Muted))
                            voice = LanguageTag.TryNormalize(voice);
                        if (subtitles != null || voice != null) dialogue[game.Name] = new(subtitles, voice);
                    }
                if (part.Name.Equals("Global", StringComparison.OrdinalIgnoreCase) && part.Value.ValueKind == JsonValueKind.String)
                {
                    var tag = LanguageTag.TryNormalize(part.Value.GetString());
                    if (IsLauncherLanguage(tag)) global = tag;
                }
                if (!part.Name.Equals("Games", StringComparison.OrdinalIgnoreCase) || part.Value.ValueKind != JsonValueKind.Object)
                    continue;
                foreach (var game in part.Value.EnumerateObject())
                    if (game.Name.Length != 0 && game.Value.ValueKind == JsonValueKind.String &&
                        LanguageTag.TryNormalize(game.Value.GetString()) is { } tag)
                        games[game.Name] = tag;
            }
            return global == null && games.Count == 0 && dialogue.Count == 0 ? null : new(global, games, dialogue);
        }

        public override void Write(Utf8JsonWriter writer, LauncherLanguages value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            if (value.Global != null) writer.WriteString("Global", value.Global);
            writer.WriteStartObject("Games");
            foreach (var (game, tag) in value.Games.OrderBy(k => k.Key, StringComparer.Ordinal))
                writer.WriteString(game, tag);
            writer.WriteEndObject();
            if (value._dialogue.Count != 0)
            {
                writer.WriteStartObject("Dialogue");
                foreach (var (game, media) in value._dialogue.OrderBy(k => k.Key, StringComparer.Ordinal))
                {
                    writer.WriteStartObject(game);
                    if (media.Subtitles != null) writer.WriteString("Subtitles", media.Subtitles);
                    if (media.Voice != null) writer.WriteString("Voice", media.Voice);
                    writer.WriteEndObject();
                }
                writer.WriteEndObject();
            }
            writer.WriteEndObject();
        }
    }
}
