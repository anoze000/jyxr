using System.Text;
using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.StoryDsl;

Console.InputEncoding = Console.OutputEncoding = new UTF8Encoding(false);
var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
while (Console.ReadLine() is { } line)
{
    try
    {
        using var document = JsonDocument.Parse(line);
        var request = document.RootElement;
        string Field(string key) => request.GetProperty(key).GetString()!;
        object result = Field("op") switch
        {
            "story" => new StoryParser(Field("text"), Field("file")).Extract(),
            "language" => LanguageTag.Normalize(Field("tag")),
            "tokens" => request.GetProperty("values").EnumerateArray()
                .Select(v => LanguagePackLoader.ProtectedTokens(v.GetString()!)).ToArray(),
            "rows" => request.GetProperty("values").EnumerateArray().Select(Parse).ToArray(),
            "validate" => request.GetProperty("values").EnumerateArray().Select(pair =>
                LanguagePackLoader.HasSameProtectedTokens(pair[0].GetString()!, pair[1].GetString()!)).ToArray(),
            "book" => LanguagePackLoader.Read(Field("id"), Field("dir")).Entries.Count,
            "distribution" => Distribution.Execute(request),
            "load" => Load(Field("dir")),
            _ => throw new ArgumentException("未知操作")
        };
        Console.WriteLine(JsonSerializer.Serialize(new { result }, json));
    }
    catch (Exception error)
    {
        Console.WriteLine(JsonSerializer.Serialize(new { error = error.Message }, json));
    }
}

static object? Parse(JsonElement row)
{
    string raw = row.GetString()!;
    string? key = null;
    try
    {
        key = LanguageLine.ReadKey(raw);
        return key == null ? null : new { key, value = LanguageLine.ReadValue(raw) };
    }
    catch (Exception e) when (e is FormatException or JsonException)
    {
        return new { key, error = e.Message };
    }
}

static object Load(string directory)
{
    var root = ProjectDataRoot.FromPath(Path.GetDirectoryName(Path.GetFullPath(directory))!);
    var mod = ModRegistry.LoadMod(root, Path.GetFullPath(directory));
    var input = Distribution.Input(mod, root.LanguageKeyDirectory);
    if (!input.Required) throw new InvalidOperationException("单包内容核对需要主游戏。");
    var content = new JsonContentLoader().LoadFromMods([input]);
    var pack = content.LanguagePacks.Single();
    var keys = new HashSet<string>();
    int rendered = 0;
    foreach (var entry in content.StorySegments.Values)
    {
        if (entry.Language is not { } language) continue;
        foreach (var (raw, phrase) in language.Bindings)
        {
            keys.Add(phrase.Key);
            foreach (var tag in new[] { pack.DefaultLanguage, "zh-Hant" }.Distinct())
            {
                if (pack.Exact(tag, phrase.Key) is not { } row) continue;
                if (language.Render(phrase, tag) != row.Value)
                    throw new InvalidDataException($"{entry.Id} {raw} {tag}");
                rendered++;
            }
        }
    }
    return new { segments = content.StorySegments.Count, story = keys.Count,
        data = content.DataTexts.Count, rendered, entries = pack.Entries.Count };
}
