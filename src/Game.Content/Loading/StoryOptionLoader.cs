using System.Text.Json;
using Game.Core.Definitions;
using Game.Core.Story;

namespace Game.Content.Loading;

internal static class StoryOptionLoader
{
    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        List<ContentOrigin> origins)
    {
        var readers = new List<string>();
        var menus = new Dictionary<(string, string, string), string>();
        foreach (var input in inputs)
        {
            var owner = input.ModId;
            var file = Path.Combine(input.DataDirectoryPath, "story-options.json");
            var enabled = input.ConditionSource is { StoryOptions: true };
            if (enabled) readers.Add(owner);
            if (!File.Exists(file)) continue;
            var at = owner + "/data/story-options.json";
            if (!enabled || repository.FlowReaders?.ContainsKey(owner) != true)
                throw new ContentLoadException($"{at} 须本包必选 story.options 和 story.flow。");
            try
            {
                var rows = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
                    File.ReadAllText(file), new JsonSerializerOptions { AllowDuplicateProperties = false });
                if (rows is not { Count: > 0 }) throw new JsonException("需要非空的菜单映射。");
                int index = 0;
                foreach (var (result, entries) in rows)
                {
                    if (string.IsNullOrWhiteSpace(result) || entries is not { Count: > 0 })
                        throw new JsonException("结果变量和选项映射不能为空。");
                    foreach (var (key, button) in entries)
                    {
                        if (string.IsNullOrWhiteSpace(key)) throw new JsonException("稳定键不能为空。");
                        Check(repository, owner, button, $"{at} {result}/{key}");
                        menus.Add((owner, result, key), button);
                    }
                    origins.Add(new("story-menu", owner + ":" + result, "", owner, file, "menu", index++));
                }
            }
            catch (JsonException error)
            {
                throw new ContentLoadException($"{at}：{error.Message}", error);
            }
        }
        repository.StoryOptions = new(readers, menus);
    }

    internal static void Validate(InMemoryContentRepository repository, StorySegmentEntry entry, string source)
    {
        if (repository.StoryOptions.Enabled(entry.ScriptId) && StoryOptionCatalog.Reference(source) is { } button)
            Check(repository, entry.ScriptId.Split('/')[0], button, $"{entry.ScriptId}「{entry.Id}」{source}");
    }

    internal static void Check(InMemoryContentRepository repository, string owner, string? key, string at)
    {
        var source = repository.ConditionSources[owner];
        if (source is not { Buttons: true, RichText: true, Inspection: true } || string.IsNullOrEmpty(key) ||
            !source.CanRead(owner, key.Split(':')[0]) ||
            !repository.ReadingButtons.Entries.TryGetValue(key, out var button) ||
            !button.Inspection || !button.Contexts.Contains(ReadingContext.Game) ||
            button.Action.Steps is not [ButtonStep.Return { Result: "selected" }])
            throw new ContentLoadException($"{at}：{key} 需要 ui.buttons、ui.rich-text、ui.inspection、本包或直接依赖的 game 按钮，动作限 return selected。");
    }
}
