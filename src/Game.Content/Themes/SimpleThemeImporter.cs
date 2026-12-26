using System.Text;
using System.Text.Json;
using Game.Content.Loading;

namespace Game.Content.Themes;

/// <summary>Validated sparse overrides. Missing values belong to the existing UI, not to the catalog baseline.</summary>
public sealed class SimpleTheme
{
    internal SimpleTheme(JsonElement document, ThemeScope scope, string source)
    {
        Document = document.Clone();
        Scope = scope;
        Source = source;
    }

    public JsonElement Document { get; }
    public string Id => Document.GetProperty("id").GetString()!;
    public ThemeScope Scope { get; }
    public string Source { get; }

    public bool TryGet(string target, string state, string parameter, out JsonElement value)
    {
        value = default;
        return Document.GetProperty("styles").TryGetProperty(target, out var states) &&
               states.TryGetProperty(state, out var parameters) && parameters.TryGetProperty(parameter, out value);
    }
}

/// <summary>One slot per environment. Load a single parameter document, never a directory or a package.</summary>
public sealed class SimpleThemeImporter(ThemeScope scope, MediaIndex? media = null)
{
    public SimpleTheme? Current { get; private set; }
    public void Reset() => Current = null;

    public SimpleTheme ImportFile(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length > MaxBytes) throw TooLarge(path);
        var bytes = new byte[(int)stream.Length];
        stream.ReadExactly(bytes);
        if (stream.ReadByte() != -1) throw new IOException($"{path}：读取期间文件发生变化。");
        return Import(bytes, path);
    }

    private static JsonElement Contract => ThemeCatalog.Document.GetProperty("document");
    private static int MaxBytes => Contract.GetProperty("maxBytes").GetInt32();
    private static InvalidDataException TooLarge(string source) => new($"{source} $：简单主题不能超过 {MaxBytes / 1024} KiB。");

    public SimpleTheme Import(ReadOnlyMemory<byte> utf8, string source)
    {
        if (utf8.Length > MaxBytes) throw TooLarge(source);
        if (utf8.Span.StartsWith(Encoding.UTF8.Preamble)) utf8 = utf8[Encoding.UTF8.Preamble.Length..];
        try
        {
            // Duplicate keys are checked below after unescaping, so diagnostics can name the entire selector.
            using var json = JsonDocument.Parse(utf8, new JsonDocumentOptions { MaxDepth = Contract.GetProperty("maxDepth").GetInt32() });
            var root = json.RootElement;
            new Validator(scope, source, media).Validate(root);
            return Current = new SimpleTheme(root, scope, source);
        }
        catch (JsonException ex)
        {
            throw new InvalidDataException($"{source} $：JSON 无效，行 {ex.LineNumber + 1}，字节 {ex.BytePositionInLine + 1}。", ex);
        }
        catch (InvalidOperationException ex)
        {
            // JsonDocument decodes string values lazily, including escaped surrogate pairs.
            throw new InvalidDataException($"{source} $：主题字符串编码无效。", ex);
        }
    }

    private sealed class Validator(ThemeScope scope, string source, MediaIndex? media)
    {
        private const string Boundary = "仅接受公开参数；新增资源和布局须通过主游戏或 MOD 装配，动作和代码没有执行权限";

        private InvalidDataException Error(string path, string reason) => new($"{source} {path}：{reason}。");

        private IEnumerable<JsonProperty> Fields(JsonElement item, string path)
        {
            if (item.ValueKind != JsonValueKind.Object) throw Error(path, "应为对象");
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var field in item.EnumerateObject())
            {
                if (!seen.Add(field.Name)) throw Error($"{path}['{field.Name}']", "重复字段");
                yield return field;
            }
            if (seen.Count == 0) throw Error(path, "对象不能为空");
        }

        public void Validate(JsonElement root)
        {
            bool extended = false;
            foreach (var field in Fields(root, "$"))
                if (field.Name is "inheritance" or "conditions" or "feedback") extended = true;
                else if (field.Name is not ("version" or "kind" or "id" or "scope" or "styles"))
                    throw Error($"$.{field.Name}", Boundary);

            string Read(string key) =>
                root.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String
                    ? value.GetString()!
                    : throw Error($"$.{key}", "缺少必填字符串或类型错误");

            var version = Read("version");
            if (version != (extended ? ThemeCatalog.Cascade.GetProperty("version").GetString() : ThemeCatalog.Version))
                throw Error("$.version", "基础参数使用 1.0，含继承、条件或反馈的主题使用 1.1");
            if (Read("kind") != ThemeCatalog.Document.GetProperty("kind").GetString())
                throw Error("$.kind", $"独立入口仅接受 simple。{Boundary}");
            var id = Read("id");
            int limit = Contract.GetProperty("idMaxLength").GetInt32();
            if (!ThemeCatalog.ValidId(id))
                throw Error("$.id", $"需 1～{limit} 个 ASCII 字母、数字、短横线或下划线，可用点分隔非空段");
            if (Read("scope") != ThemeCatalog.ScopeName(scope))
                throw Error("$.scope", $"当前入口只接受 {ThemeCatalog.ScopeName(scope)}");
            if (!root.TryGetProperty("styles", out var styles)) throw Error("$.styles", "缺少样式对象");
            Styles(styles, "$.styles");
            if (root.TryGetProperty("inheritance", out var inheritance))
                foreach (var page in Fields(inheritance, "$.inheritance"))
                {
                    var path = $"$.inheritance['{page.Name}']";
                    if (!ThemeCatalog.TryTarget(page.Name, scope, out var target) || !target.GetProperty("level").ValueEquals("page"))
                        throw Error(path, "需要本范围页面");
                    if (page.Value.ValueKind == JsonValueKind.String && page.Value.GetString() is "all" or "none") continue;
                    if (page.Value.ValueKind != JsonValueKind.Array || page.Value.GetArrayLength() == 0)
                        throw Error(path, "需要 all、none 或非空参数名数组");
                    var names = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var item in page.Value.EnumerateArray())
                        if (item.ValueKind != JsonValueKind.String || !names.Add(item.GetString()!) ||
                            item.GetString() is not ("sound" or "transitionMs") &&
                            !ThemeCatalog.Document.GetProperty("parameters").TryGetProperty(item.GetString()!, out _))
                            throw Error(path, "未知或重复的继承参数");
                }
            if (root.TryGetProperty("conditions", out var conditions))
                foreach (var flag in Fields(conditions, "$.conditions"))
                {
                    var path = $"$.conditions['{flag.Name}']";
                    if (!ThemeCatalog.IsFlag(flag.Name)) throw Error(path, "仅允许公开状态");
                    Styles(flag.Value, path);
                }
            if (root.TryGetProperty("feedback", out var feedback)) Styles(feedback, "$.feedback", true);
        }

        private void Styles(JsonElement styles, string section, bool feedback = false)
        {
            foreach (var entry in Fields(styles, section))
            {
                var path = $"{section}['{entry.Name}']";
                if (!ThemeCatalog.TryTarget(entry.Name, scope, out var target))
                    throw Error(path, $"本范围未公开此目标。{Boundary}");
                var allowed = ThemeCatalog.States(target);
                foreach (var state in Fields(entry.Value, path))
                {
                    var statePath = $"{path}.{state.Name}";
                    if (!allowed.TryGetProperty(state.Name, out var parameters))
                        throw Error(statePath, $"没有此状态。{Boundary}");
                    foreach (var field in Fields(state.Value, statePath))
                    {
                        var at = $"{statePath}.{field.Name}";
                        if (feedback)
                        {
                            if (field.Name == "transitionMs" && field.Value.ValueKind == JsonValueKind.Number &&
                                field.Value.TryGetInt32(out int ms) && ms is >= 0 and <= 1000) continue;
                            if (field.Name == "sound" && scope == ThemeScope.Game && state.Name != "normal" &&
                                field.Value.ValueKind == JsonValueKind.String &&
                                media?.Themes.PublicSounds.ContainsKey(field.Value.GetString()!) == true) continue;
                            throw Error(at, "过渡须为 0～1000 毫秒，声音仅可引用游戏已公开的非正常态提示音");
                        }
                        if (!parameters.EnumerateArray().Any(p => p.ValueEquals(field.Name)))
                            throw Error(at, $"此状态未开放该字段。{Boundary}");
                        if (scope == ThemeScope.Game && field.Name == "texture" && field.Value.ValueKind == JsonValueKind.String &&
                            media?.Themes.PublicTextures.ContainsKey(field.Value.GetString()!) == true) continue;
                        if (scope == ThemeScope.Game && field.Name == "font" && field.Value.ValueKind == JsonValueKind.String &&
                            media?.Fonts.IsPublic(field.Value.GetString()!) == true) continue;
                        if (ThemeCatalog.InvalidValue(scope, field.Name, field.Value) is { } issue)
                            throw Error(at, issue);
                    }
                }
            }
        }
    }
}
