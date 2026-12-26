using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static class PresentationTimingLoader
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static PresentationTiming Read(IReadOnlyList<ModContentInput> inputs,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var value = PresentationTiming.Default;
        string? previous = null;
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "presentation-timing.json");
            if (!File.Exists(path)) continue;
            if (!input.EnablePresentationTiming)
                throw new ContentLoadException($"{input.ModId}/{path} 需要本包必选 ui.presentation.timing 1.0。");
            try
            {
                value = JsonSerializer.Deserialize<PresentationTiming>(File.ReadAllText(path), Options)
                    ?? throw new FormatException("时序表不能为空。");
                value.Validate();
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{input.ModId}/{path} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
            if (previous != null)
                warnings.Add(new("timing", previous, input.ModId, $"{path} 整表替换演出时序。"));
            origins.Add(new("timing", "default", "", input.ModId, path, "table", 0));
            previous = input.ModId;
        }
        return value;
    }
}
