using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Story;
using Game.Content.Themes;
using Game.Expressions;

namespace Game.Content.Loading;

internal static class ReadingTextLoader
{
    private sealed record Row(string Id, string[] Contexts, string Fallback, JsonElement Parts,
        Dictionary<string, JsonElement>? Locales = null, string? Defines = null, string? Reveal = null,
        JsonElement Punctuation = default);
    private sealed record Source(ModContentInput Input, Row Row, string Key,
        IReadOnlySet<ReadingContext> Contexts, ReadingTerm? Term, string At);
    private sealed record Variant(string Id, string When, JsonElement Parts, int Priority = 0);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        IReadOnlyList<MediaBinding> media, FontCatalog fonts, List<ContentOrigin> origins)
    {
        // Index names first. Linking a term never expands its description.
        var rows = new Dictionary<string, Source>(StringComparer.Ordinal);
        var terms = new Dictionary<ReadingTerm, Source>();
        var readers = inputs.Where(i => i.ConditionSource?.RichText == true).Select(i => i.ModId).ToArray();
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "reading-texts.json");
            if (!File.Exists(file)) continue;
            var at = $"{input.ModId}/data/reading-texts.json";
            if (input.ConditionSource?.RichText != true)
                throw new ContentLoadException($"{at} 需要本包必选 ui.rich-text 1.0。");
            try
            {
                var items = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(file), Options)
                    ?? throw new FormatException("必须为数组。");
                for (int i = 0; i < items.Length; i++)
                {
                    at = $"{input.ModId}/data/reading-texts.json[{i}]";
                    var row = items[i] ?? throw new FormatException("空项。");
                    var key = input.ModId + ":" + row.Id;
                    at += " " + key;
                    if (!Valid(row.Id) || string.IsNullOrWhiteSpace(row.Fallback) || row.Fallback.Length > 128 ||
                        row.Fallback.Any(char.IsControl) || row.Fallback.ReplaceLineEndings(" ") != row.Fallback)
                        throw new FormatException("需要稳定 id 和 1–128 字符的单行静态 fallback。");
                    var term = row.Defines == null ? null : Term(input.ModId + ":" + row.Defines);
                    var source = new Source(input, row, key,
                        ReadingConditionLoader.Contexts(row.Contexts).ToFrozenSet(), term, at);
                    if (!rows.TryAdd(key, source)) throw new FormatException("同包模板重复。");
                    if (term != null && !terms.TryAdd(term, source))
                        throw new FormatException($"词条 {term} 与 {terms[term].At} 重复。");
                    origins.Add(new("reading-text", key, "", input.ModId, file, "template", i));
                }
            }
            catch (Exception e) when (e is JsonException or FormatException or IOException or ArgumentException)
            {
                throw new ContentLoadException($"{at} {(e as JsonException)?.Path}：{e.Message}", e);
            }
        }
        if (readers.Length == 0) return;
        var textures = media.Where(m => m.Kind == MediaAssetKind.Texture && m.Action == null)
            .ToDictionary(m => m.Key, StringComparer.Ordinal);
        var entries = new List<ReadingTemplate>();
        foreach (var source in rows.Values)
        {
            try { entries.Add(new Compiler(source, repository, terms, textures, fonts).Compile()); }
            catch (Exception e) when (e is FormatException or ExpressionException or ArgumentException or JsonException)
            {
                throw new ContentLoadException($"{source.At}：{e.Message}", e);
            }
        }
        repository.ReadingTexts = new(entries, readers);
    }

    internal static void ValidateDialogue(InMemoryContentRepository repository, StorySegmentEntry entry, string text)
    {
        var catalog = repository.ReadingTexts;
        if (catalog.DialogueKey(entry.ScriptId, text) is not { } key) return;
        var owner = entry.ScriptId.Split('/')[0];
        if (!repository.ConditionSources[owner].CanRead(owner, key.Split(':')[0]) ||
            !catalog.Entries.TryGetValue(key, out var target) || !target.Contexts.Contains(ReadingContext.Game))
            throw new ContentLoadException($"{entry.ScriptId}「{entry.Id}」{text}：模板未声明、缺少直接依赖或不适用于 game。");
    }

    private static bool Valid(string value) => !string.IsNullOrEmpty(value) && value.Split('.').All(
        part => part.Length > 0 && part.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    private static ReadingTerm Term(string text) =>
        text.Split(':') is [var package, var type, var key] && Valid(package) && Valid(type) && Valid(key)
            ? new(package, type, key) : throw new FormatException($"词条 {text} 应为 包名:类型:稳定键。");

    private sealed class Compiler(Source source, InMemoryContentRepository repository,
        Dictionary<ReadingTerm, Source> terms, Dictionary<string, MediaBinding> textures, FontCatalog fonts)
    {
        private readonly ReadingConditionLoader.Compiler _fields =
            new(source.Input, source.Input.ConditionSource!, source.Contexts, repository);
        private readonly HashSet<ReadingBinding> _reads = [];
        private int _count;
        private bool _bindLanguage = true;

        internal ReadingTemplate Compile()
        {
            if (source.Row.Reveal is { } reveal && (source.Term == null ||
                source.Input.ConditionSource is not { Inspection: true, Required: true } permission ||
                !permission.CanRead(source.Input.ModId, reveal.Split(':')[0]) ||
                !repository.ReadingConditions.Entries.TryGetValue(reveal, out var condition) ||
                !source.Contexts.IsSubsetOf(condition.Contexts)))
                throw new FormatException($"reveal {reveal} 须声明词条、ui.inspection 和可访问的同上下文条件。");
            bool punctuation = source.Row.Punctuation.ValueKind switch
            {
                JsonValueKind.Undefined => false,
                _ when !source.Input.ConditionSource!.TextMotion =>
                    throw new FormatException("punctuation 须本包必选 ui.text-motion 1.0。"),
                JsonValueKind.True => true,
                JsonValueKind.False => false,
                _ => throw new FormatException("punctuation 需要布尔值。")
            };
            var lines = new Dictionary<string, IReadOnlyList<ReadingPart>>(StringComparer.OrdinalIgnoreCase)
            {
                [""] = Parts(source.Row.Parts, "parts")
            };
            if (source.Row.Locales?.Count > 32) throw new FormatException("每项最多 32 份译文。");
            _bindLanguage = false;
            foreach (var (locale, parts) in source.Row.Locales ?? [])
            {
                var tag = locale.Replace('_', '-');
                var parsed = Parts(parts, "locales." + locale);
                if (tag.Length > 35 || tag.Split('-').Any(p => p.Length is < 1 or > 8 || !p.All(char.IsAsciiLetterOrDigit)) ||
                    lines.ContainsKey(tag))
                    throw new FormatException($"语言标识无效或重复：{locale}。");
                if (source.Input.ConditionSource!.Languages)
                {
                    ValidateTranslation("locales." + locale, lines[""], parsed);
                    ValidateLanguageKeys(source.Row.Parts, parts, "locales." + locale);
                    lines.Add(tag, AttachLanguageBindings(lines[""], parsed, tag, "locales." + locale));
                }
                else lines.Add(tag, parsed);
            }
            _bindLanguage = true;
            return new(source.Key, source.Contexts, lines.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase),
                source.Row.Fallback, _reads.ToArray(), source.Term, source.Row.Reveal, punctuation);
        }

        private static void ValidateTranslation(string at, IReadOnlyList<ReadingPart> sourceParts,
            IReadOnlyList<ReadingPart> translatedParts)
        {
            static string Signature(IEnumerable<ReadingPart> parts)
            {
                var protectedParts = parts.Select(part => (part switch
                {
                    ReadingLiteral literal when literal.Text == "\n" || literal.Style != ReadingStyle.Normal ||
                        literal.Term != null || literal.Icon != null || literal.Inspection != null ||
                        literal.Motion != GlyphMotion.None => $"literal:{literal.Text == "\n"}:{literal.Style}:{literal.Term}:{literal.Icon}:{literal.Inspection}:{literal.Motion}",
                    ReadingValue value => $"value:{value.Field.Source}:{value.Field.Key}:{value.Field.Memory}:{value.Field.Relation}:{value.Format}:{value.Style}:{value.Motion}",
                    ReadingInterpolated value => $"interpolated:{value.Template.Id}:{string.Join(",", value.Values.OrderBy(pair => pair.Key, StringComparer.Ordinal).Select(pair => pair.Key + ":" + pair.Value.Source + ":" + pair.Value.Key + ":" + pair.Value.Kind))}:{value.Style}:{value.Motion}",
                    ReadingBranch branch => $"branch:{branch.Condition}?{Signature(branch.Then)}:{Signature(branch.Else)}",
                    _ => "text"
                }) + "|" + part.Typography).Order(StringComparer.Ordinal);
                return string.Join("\0", protectedParts);
            }
            if (!string.Equals(Signature(sourceParts), Signature(translatedParts), StringComparison.Ordinal))
                throw new FormatException($"{at} 改变了高级文本结构、条件、字段、格式、样式、动效、图标或词条目标。");
        }

        private static IReadOnlyList<ReadingPart> AttachLanguageBindings(IReadOnlyList<ReadingPart> sourceParts,
            IReadOnlyList<ReadingPart> translatedParts, string locale, string at)
        {
            if (sourceParts.Count != translatedParts.Count)
                throw new FormatException($"{at} 片段数量与默认文本不符。");
            var result = new ReadingPart[sourceParts.Count];
            for (int i = 0; i < sourceParts.Count; i++)
            {
                // Inline translations attach by slot. Two plain literals with
                // distinct fonts must not silently trade styles after sorting.
                if (sourceParts[i].Typography != translatedParts[i].Typography)
                    throw new FormatException($"{at}[{i}] 改变了片段排版样式。");
                result[i] = (sourceParts[i], translatedParts[i]) switch
                {
                    (ReadingLiteral { Language: not null } source, ReadingLiteral translated) =>
                        translated with { Language = AddInline(source.Language!, locale, translated.Text, at) },
                    (ReadingBranch source, ReadingBranch translated) => translated with
                    {
                        Then = AttachLanguageBindings(source.Then, translated.Then, locale, at + ".then"),
                        Else = AttachLanguageBindings(source.Else, translated.Else, locale, at + ".else")
                    },
                    _ => translatedParts[i]
                };
            }
            return Array.AsReadOnly(result);
        }

        private static RuleTextBinding AddInline(RuleTextBinding binding, string locale, string value, string at)
        {
            var inline = binding.Inline == null
                ? new Dictionary<string, string>(StringComparer.Ordinal)
                : binding.Inline.ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
            var tag = LanguageTag.Normalize(locale);
            if (inline.TryGetValue(tag, out var existing) && existing != value)
                throw new FormatException($"{at} 与 languageKey 的 {tag} 文案冲突。");
            inline[tag] = value;
            return binding with { Inline = inline };
        }

        private static void ValidateLanguageKeys(JsonElement source, JsonElement translated, string at)
        {
            static List<string> Keys(JsonElement root, string path, int depth)
            {
                if (depth > 12) throw new FormatException($"{path} 条件层数超限。");
                var keys = new List<string>();
                if (root.ValueKind == JsonValueKind.Array)
                {
                    for (int i = 0; i < root.GetArrayLength(); i++)
                        keys.AddRange(Keys(root[i], $"{path}[{i}]", depth + 1));
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    if (root.TryGetProperty("languageKey", out var key))
                    {
                        if (key.ValueKind != JsonValueKind.String) throw new FormatException($"{path}.languageKey 需要文本。");
                        keys.Add(key.GetString()!);
                    }
                    foreach (string child in new[] { "then", "else", "parts" })
                        if (root.TryGetProperty(child, out var value)) keys.AddRange(Keys(value, path + "." + child, depth + 1));
                }
                return keys;
            }
            if (!Keys(source, at, 0).Order(StringComparer.Ordinal)
                    .SequenceEqual(Keys(translated, at, 0).Order(StringComparer.Ordinal), StringComparer.Ordinal))
                throw new FormatException($"{at} 添加、删除或更改了 languageKey。");
        }

        private IReadOnlyList<ReadingPart> Parts(JsonElement parts, string at, int depth = 0)
        {
            if (depth > 12 || parts.ValueKind != JsonValueKind.Array || (depth == 0 && parts.GetArrayLength() == 0))
                throw new FormatException($"{at} 需要片段数组，正文不能为空，条件至多 12 层。");
            var result = new List<ReadingPart>();
            foreach (var item in parts.EnumerateArray())
            {
                if (++_count > 4096) throw new FormatException($"{at} 片段总数超过 4096。");
                var path = $"{at}[{result.Count}]";
                var part = Part(item, path, depth);
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("typography", out var spec))
                    part = part with { Typography = Type(spec, path + ".typography", item.TryGetProperty("icon", out _)) };
                result.Add(part);
            }
            return result.AsReadOnly();
        }

        private ReadingType Type(JsonElement spec, string at, bool icon)
        {
            if (!source.Input.ConditionSource!.Typography)
                throw new FormatException($"{at} 须本包必选 ui.rich-text 1.2。");
            if (spec.ValueKind != JsonValueKind.Object || !spec.EnumerateObject().Any() ||
                spec.EnumerateObject().Any(p => p.Value.ValueKind == JsonValueKind.Null ||
                    icon && p.Name is not ("size" or "scale")))
                throw new FormatException($"{at} 需要非空样式对象，图标仅支持 size 或 scale。");
            ReadingType type;
            try { type = spec.Deserialize<ReadingType>(Options)!; }
            catch (JsonException e) { throw new FormatException($"{at} {e.Path}：{e.Message}", e); }
            if (type.Font is { } font && (!source.Input.EnableFonts ||
                font != FontCatalog.Base && !fonts.Faces.Any(f => f.Id == font &&
                    source.Input.ConditionSource.CanRead(source.Input.ModId, f.Owner))))
                throw new FormatException($"{at}.font {font} 需要 ui.fonts 及本包或直接依赖声明的字体。");
            if (type.Size is < 12 or > 96 || type.Scale is < 0.5 or > 2 ||
                type.Size != null && type.Scale != null || type.Spacing is < 0 or > 12)
                throw new FormatException($"{at} size 12–96、scale 0.5–2 二选一，spacing 0–12。");
            static bool Color(string? value) => value is { Length: 7 } && value[0] == '#' &&
                value.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;
            if (type.Color != null && !Color(type.Color) ||
                type.Gradient != null && (type.Color == null || !Color(type.Gradient)) ||
                type.Outline is { } pen && (!Color(pen.Color) || pen.Width is < 1 or > 6) ||
                type.Shadow is { } shade && (!Color(shade.Color) || shade.X is < -6 or > 6 ||
                    shade.Y is < -6 or > 6 || shade.X == 0 && shade.Y == 0))
                throw new FormatException($"{at} 颜色用 #RRGGBB；渐变须起色，描边 1–6，阴影偏移 ±6 且不能都为零。");
            return type;
        }

        private ReadingPart Part(JsonElement item, string at, int depth)
        {
            if (item.ValueKind == JsonValueKind.String) return new ReadingLiteral(item.GetString()!);
            if (item.ValueKind != JsonValueKind.Object) throw new FormatException($"{at} 需要文字或片段对象。");
            void Only(params string[] allowed)
            {
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in item.EnumerateObject())
                    if (!allowed.Contains(p.Name) || !seen.Add(p.Name))
                        throw new FormatException($"{at} 意外或重复字段 {p.Name}。");
            }
            string Get(string name) => item.TryGetProperty(name, out var value) &&
                value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
                    ? value.GetString()! : throw new FormatException($"{at}.{name} 需要非空文本。");
            bool Has(string name) => item.TryGetProperty(name, out _);
            bool CanRead(string package) => source.Input.ConditionSource!.CanRead(source.Input.ModId, package);
            if (Has("br"))
            {
                Only("br");
                if (item.GetProperty("br").ValueKind != JsonValueKind.True) throw new FormatException($"{at}.br 需要 true。");
                return new ReadingLiteral("\n");
            }
            if ((Has("if") || Has("value") || Has("variants")) && !source.Input.ConditionSource!.Required)
                throw new FormatException($"{at} 动态读取须本包必选 ui.conditions。");
            void CheckCondition(string key)
            {
                if (string.IsNullOrWhiteSpace(key) || !CanRead(key.Split(':')[0]) ||
                    !repository.ReadingConditions.Entries.TryGetValue(key, out var condition)
                    || !source.Contexts.IsSubsetOf(condition.Contexts))
                    throw new FormatException($"{at} 条件 {key} 未声明、缺直接依赖或上下文不兼容。");
            }
            if (Has("variants"))
            {
                Only("variants", "else");
                if (!source.Input.ConditionSource!.Variants)
                    throw new FormatException($"{at} variants 需要本包必选 ui.rich-text 1.1。");
                var choices = item.GetProperty("variants").Deserialize<Variant[]>(Options);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                if (choices is not { Length: >= 1 and <= 64 } ||
                    choices.Any(c => c == null || !Valid(c.Id) || !ids.Add(c.Id)))
                    throw new FormatException($"{at} 需要 1 至 64 个具有唯一稳定键的叙述变体。");
                var tail = Parts(item.TryGetProperty("else", out var other) ? other : default, at + ".else", depth + 1);
                // Compile once into existing branches: the same snapshot, term and document dependencies apply.
                foreach (var choice in choices.OrderBy(c => c.Priority).ThenByDescending(c => c.Id, StringComparer.Ordinal))
                {
                    CheckCondition(choice.When);
                    if (++_count > 4096) throw new FormatException($"{at} 含变体的片段总数超过 4096。");
                    var line = Parts(choice.Parts, $"{at}.variants[{choice.Id}]", depth + 1);
                    tail = [new ReadingBranch(choice.When, line, tail)];
                }
                return tail[0];
            }
            if (Has("if"))
            {
                Only("if", "then", "else");
                var key = Get("if");
                CheckCondition(key);
                return new ReadingBranch(key, Parts(item.TryGetProperty("then", out var yes) ? yes : default, at + ".then", depth + 1),
                    Parts(item.TryGetProperty("else", out var no) ? no : default, at + ".else", depth + 1));
            }
            var motion = !Has("motion") ? GlyphMotion.None : !source.Input.ConditionSource!.TextMotion
                ? throw new FormatException($"{at}.motion 须本包必选 ui.text-motion 1.0。")
                : Get("motion") switch
                {
                    "fade" => GlyphMotion.Fade, "tremble" => GlyphMotion.Tremble,
                    "sway" => GlyphMotion.Sway, "whisper" => GlyphMotion.Whisper,
                    var unknown => throw new FormatException($"{at}.motion 未知文字动效 {unknown}。")
                };
            var style = (Has("style") ? Get("style") : "normal") switch
            {
                "normal" => ReadingStyle.Normal, "emphasis" => ReadingStyle.Emphasis,
                "positive" => ReadingStyle.Positive, "warning" => ReadingStyle.Warning, "muted" => ReadingStyle.Muted,
                var invalid => throw new FormatException($"{at} 未知样式 {invalid}。")
            };
            if (Has("value"))
            {
                Only("value", "format", "style", "motion", "typography");
                var field = _fields.Field(Get("value"), at + ".value");
                var format = Has("format") ? Get("format") : null;
                if (format != null && (field.Kind != ExpressionValueKind.Number ||
                    format is not ("0" or "0.0" or "0.00" or "percent" or "signed" or
                        "locale0" or "locale1" or "locale2" or "localePercent")))
                    throw new FormatException($"{at} 格式 {format} 不适用。");
                _reads.Add(field);
                return new ReadingValue(field, format, style) { Motion = motion };
            }
            if (Has("translate"))
            {
                Only("translate", "values", "style", "motion", "languageKey", "locales", "typography");
                if (!source.Input.EnableTextTemplates || !source.Input.EnableLanguages ||
                    source.Input.ConditionSource is not { RichText: true, Languages: true } ||
                    !item.TryGetProperty("values", out var values) || values.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"{at}.translate 须来自声明 ui.rich-text、text.templates、text.languages 的本包，且提供具名 values。");
                var declared = new Dictionary<string, ReadingBinding>(StringComparer.Ordinal);
                foreach (var property in values.EnumerateObject())
                {
                    if (!Valid(property.Name)) throw new FormatException($"{at}.values.{property.Name} 不是有效字段键。");
                    declared.Add(property.Name, _fields.Field(property.Value.ValueKind == JsonValueKind.String
                        ? property.Value.GetString()! : throw new FormatException($"{at}.values.{property.Name} 需要一个只读表达式字符串。"),
                        $"{at}.values.{property.Name}"));
                }
                if (declared.Count == 0) throw new FormatException($"{at}.values 不能为空。");
                var translated = new RuleText(TextSlot.Interpolated, source.Key + ":" + at,
                    Get("translate"), binding: BindLanguage(item, at, Get("translate"), force: true),
                    valueKinds: declared.ToDictionary(pair => pair.Key, pair => pair.Value.Kind, StringComparer.Ordinal));
                foreach (var field in declared.Values) _reads.Add(field);
                return new ReadingInterpolated(translated, declared, style) { Motion = motion };
            }
            if (!Has("icon") && !Has("term"))
            {
                Only("text", "style", "motion", "languageKey", "locales", "typography");
                var literal = Get("text");
                return new ReadingLiteral(literal, style, Language: BindLanguage(item, at, literal)) { Motion = motion };
            }
            if (Has("icon")) Only("icon", "text", "optional", "style", "languageKey", "locales", "typography");
            else Only("term", "text", "optional", "style", "inspect", "delayMs", "display", "motion",
                "languageKey", "locales", "typography");
            var label = Get("text");
            var binding = BindLanguage(item, at, label);
            var optional = !Has("optional") ? false : item.GetProperty("optional").ValueKind switch
            {
                JsonValueKind.True => true, JsonValueKind.False => false,
                _ => throw new FormatException($"{at}.optional 需要布尔值。")
            };
            if (Has("icon"))
            {
                var key = Get("icon");
                if (textures.TryGetValue(key, out var texture) && (optional || texture.Required))
                    return new ReadingLiteral(label, style, Icon: key, Language: binding);
                if (!optional) throw new FormatException($"{at} 图标 {key} 缺少必需的 media.index texture 声明。");
            }
            else
            {
                var reference = Term(Get("term"));
                bool enabled = source.Input.ConditionSource!.Inspection;
                if (!enabled && (Has("inspect") || Has("delayMs") || Has("display")))
                    throw new FormatException($"{at} 词条查看需本包必选 ui.inspection 1.0。");
                var mode = Has("inspect") ? Get("inspect") : "both";
                if (mode is not ("both" or "click" or "off"))
                    throw new FormatException($"{at}.inspect 需要 both、click 或 off。");
                int delay = 500;
                if (item.TryGetProperty("delayMs", out var ms) && (mode != "both" ||
                    ms.ValueKind != JsonValueKind.Number || !ms.TryGetInt32(out delay) || delay is < 0 or > 600000))
                    throw new FormatException($"{at}.delayMs 只适用于自动悬停，须为 0–600000 整数毫秒。");
                bool panel = (Has("display") ? Get("display") : "bubble") switch
                {
                    "panel" => true, "bubble" => false, _ => throw new FormatException($"{at}.display 无效。")
                };
                if (CanRead(reference.Package) && terms.TryGetValue(reference, out var target) &&
                    source.Contexts.IsSubsetOf(target.Contexts))
                    return mode == "off" ? new ReadingLiteral(label, style, Language: binding) { Motion = motion } :
                        new ReadingLiteral(label, style, reference, Inspection: enabled
                            ? new ReadingInspection(mode == "click" ? null : delay, panel) : null,
                            Language: binding) { Motion = motion };
                if (!optional) throw new FormatException($"{at} 词条 {reference} 未声明、缺直接依赖或上下文不兼容。");
            }
            return new ReadingLiteral(label, style, Language: binding) { Motion = motion };
        }

        private RuleTextBinding? BindLanguage(JsonElement item, string at, string text, bool force = false)
        {
            if (!_bindLanguage && !force) return null;
            bool hasLocales = item.TryGetProperty("locales", out var values);
            if (!item.TryGetProperty("languageKey", out var languageKey))
            {
                if (hasLocales) throw new FormatException($"{at}.locales 必须与 languageKey 一起使用。");
                return null;
            }
            if (!source.Input.EnableLanguages || source.Input.ConditionSource is not { Languages: true })
                throw new FormatException($"{at}.languageKey 需要本包必选 text.languages 1.0。");
            if (languageKey.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(languageKey.GetString()))
                throw new FormatException($"{at}.languageKey 需要稳定文本键。");
            if (repository.Languages is not LoadedLanguageCatalog catalog)
                throw new FormatException($"{at}.languageKey 的语言目录未装配。");
            IReadOnlyDictionary<string, string>? inline = null;
            if (hasLocales)
            {
                if (values.ValueKind != JsonValueKind.Object)
                    throw new FormatException($"{at}.locales 需要语言到纯文本的对象。");
                inline = values.EnumerateObject().ToDictionary(p => p.Name,
                    p => p.Value.ValueKind == JsonValueKind.String
                        ? p.Value.GetString()!
                        : throw new FormatException($"{at}.locales.{p.Name} 需要字符串。"),
                    StringComparer.Ordinal);
                foreach (var translation in inline.Values)
                    if (!LanguagePackLoader.HasSameProtectedTokens(translation, text))
                        throw new FormatException($"{at}.locales 改变了占位、条件、数量、标记或引用。");
            }
            return catalog.Bind(source.Input.ModId, new("reading-text", source.Key),
                languageKey.GetString()!, text, inline);
        }

    }
}
