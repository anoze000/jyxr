using System.Text.Json;
using System.Text.Json.Serialization;

namespace Game.Application.Mods;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ModStateDeclaration(
    string Key, string Scope, string Type, JsonElement Initial, string Writer,
    int Version = 1, string Restore = "reject")
{
    internal static readonly string[] Windows = ["challenge", "battle", "action", "hit"];

    public static IReadOnlyDictionary<string, Game.Core.Battle.BattleStateField>? BattleFields(ModManifest manifest) =>
        manifest.States?.Where(d => d.Scope is "battle" or "action" or "hit")
            .ToDictionary(d => manifest.Id + ":" + d.Key,
                d => new Game.Core.Battle.BattleStateField(d.Scope, d.Type, d.Writer == "rule"), StringComparer.Ordinal);

    public static Game.Core.Definitions.ReadingConditionSource ReadingSource(ModManifest manifest) => new(
        manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingConditions, Optional: false }) == true,
        manifest.ResolvedDependencies,
        (manifest.States ?? []).ToDictionary(d => manifest.Id + ":" + d.Key,
            d => new Game.Core.Definitions.ReadingStateField(d.Scope, d.Type switch
            {
                "bool" => ExpressionValueKind.Boolean,
                "text" => ExpressionValueKind.Text,
                _ => ExpressionValueKind.Number,
            }), StringComparer.Ordinal))
    {
        TaskReminders = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.TaskReminders, Optional: false }) == true,
        ReadsMemories = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.NpcMemories, Optional: false }) == true,
        Encounters = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.Encounters, Optional: false }) == true,
        Variants = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingText, Optional: false }
            && System.Version.Parse(r.MinVersion) >= new System.Version(1, 1)) == true,
        Typography = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingText, Optional: false }
            && System.Version.Parse(r.MinVersion) >= new System.Version(1, 2)) == true,
        Memories = manifest.NpcMemories ?? [],
        Documents = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingDocuments, Optional: false }) == true,
        StoryPreviews = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.StoryPreviews, Optional: false }) == true,
        StoryOptions = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.StoryOptions, Optional: false }) == true,
        TextMotion = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.TextMotion, Optional: false }) == true,
        RichText = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingText, Optional: false }) == true,
        Languages = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.Languages, Optional: false }) == true,
        StoryLanguages = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.Languages, Optional: false }
            && System.Version.Parse(r.MinVersion) >= new System.Version(1, 1)) == true,
        Buttons = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.ReadingButtons, Optional: false }) == true,
        Inspection = manifest.Capabilities?.Any(r => r is { Id: ModCapabilities.Inspection, Optional: false }) == true
    };

    internal void Validate(string owner)
    {
        if (!ModCapabilities.IsKey(Key) || Version <= 0 || Restore is not ("reject" or "reset") ||
            Writer is not ("story" or "rule" or "title") ||
            Writer == "title" && Scope is not ("preference" or "session") ||
            Scope is not ("preference" or "profile" or "save" or "round" or "session") && !Windows.Contains(Scope))
            throw new InvalidOperationException($"{owner}: states 中的 {Key} 声明无效。");
        Check(Initial, owner + ":" + Key);
    }

    internal void Check(JsonElement value, string key)
    {
        bool valid = Type switch
        {
            "int" => value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out _),
            "number" => value.ValueKind == JsonValueKind.Number && double.IsFinite(value.GetDouble()),
            "bool" => value.ValueKind is JsonValueKind.False or JsonValueKind.True,
            "text" => value.ValueKind == JsonValueKind.String,
            _ => false,
        };
        if (!valid) throw new InvalidDataException($"状态 {key} 需要 {Type} 类型的值。");
    }
}
