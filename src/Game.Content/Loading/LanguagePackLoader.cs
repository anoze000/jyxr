using Game.Core.Definitions;
using System.Security.Cryptography;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace Game.Content.Loading;

public static class LanguagePackLoader
{
    private sealed record Manifest(int Format, string Target, string Version, string DefaultLanguage, string[] Files);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
    };

    internal static IReadOnlyList<LanguagePack> ReadEnabled(IReadOnlyList<ModContentInput> inputs,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var packs = new List<LanguagePack>();
        var sources = new Dictionary<string, (string? Version, LanguagePack Pack)>(StringComparer.Ordinal);
        var winners = new Dictionary<(string Target, string Language, string Key), (LanguagePack Pack, LanguageEntry Row)>();
        foreach (var input in inputs)
        {
            LanguagePack pack;
            if (input.TranslationDependency is { } pin)
            {
                if (input.Required || input.EnableLanguages || string.IsNullOrWhiteSpace(input.ModVersion) ||
                    string.IsNullOrWhiteSpace(pin.Target) || string.IsNullOrWhiteSpace(pin.Version) ||
                    !sources.TryGetValue(pin.Target, out var target) || target.Version != pin.Version)
                    throw new ContentLoadException($"{input.ModId}: 独立译包需要先加载 text.languages 目标 " +
                        $"{pin.Target}@{pin.Version}，且不能兼作内容包。");
                pack = ReadCore(input, target.Pack);
                ReportOverrides(pack);
            }
            else if (input.EnableLanguages)
            {
                pack = ReadCore(input, null);
                sources.Add(input.ModId, (input.ModVersion, pack));
            }
            else continue;
            packs.Add(pack);
            origins.Add(new("language", pack.Target, "", pack.Provider, pack.SourceFile,
                pack.IsTranslation ? "translate" : "declare"));
        }
        return packs.AsReadOnly();

        // Limit logging for a whole-book update. Every entry remains individually traceable.
        void ReportOverrides(LanguagePack pack)
        {
            int count = 0;
            foreach (var row in pack.Entries.Values.OrderBy(r => r.File, StringComparer.Ordinal).ThenBy(r => r.Line))
            {
                var id = (pack.Target, row.Language, row.Key);
                var previous = winners.GetValueOrDefault(id);
                if (!row.Stale) winners[id] = (pack, row);
                if (!row.Stale && previous.Pack == null) continue;
                if (++count > 50) continue;
                string from = row.Stale ? pack.Target : previous.Pack.Provider;
                string reason = row.Stale ? "源文指纹过期，跳过本条" :
                    $"同级优先于 {from}@{previous.Pack.Version}/language/{previous.Row.File}:{previous.Row.Line}";
                string key = $"{pack.Target}:{row.Language}:{row.Key}";
                warnings.Add(new(key, from, pack.Provider,
                    $"{key} {pack.Provider}@{pack.Version}/language/{row.File}:{row.Line}：{reason}。"));
            }
            if (count > 50)
                warnings.Add(new(pack.Target, pack.Target, pack.Provider,
                    $"{pack.Provider} → {pack.Target} 另有 {count - 50} 条冲突或过期，按键查询来源。"));
        }
    }

    // The caller owns publication. All entries belong to this provider and are staged locally.
    public static LanguagePack Read(string provider, string packageDirectory) =>
        ReadCore(new(provider, packageDirectory, false), null);

    // Author tools supply either an installed target or its explicitly disclosed subset.
    public static LanguagePack ReadPackage(ModContentInput input, LanguagePack? target = null)
    {
        CheckRelease(input, target);
        return ReadCore(input, target, release: true);
    }

    public static byte[] Publish(ModContentInput input, LanguagePack? target, string? keyDirectory)
    {
        CheckRelease(input, target);
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        ReadCore(input, target, files);
        return LanguageBundle.Encode(input.ModId, input.ModVersion!, input.TranslationDependency, files, keyDirectory);
    }

    private static void CheckRelease(ModContentInput input, LanguagePack? target)
    {
        if (string.IsNullOrWhiteSpace(input.ModVersion) ||
            (input.TranslationDependency is { } pin
                ? input.Required || input.EnableLanguages || target == null || target.IsTranslation ||
                  target.Provider != pin.Target || input.ModId == pin.Target
                : !input.EnableLanguages || target != null))
            throw new ContentLoadException($"{input.ModId}: 需要本包版本和必选语言能力，独立译包须提供正确的翻译目标。");
    }

    private static LanguagePack ReadCore(ModContentInput input, LanguagePack? target,
        Dictionary<string, byte[]>? capture = null, bool release = false)
    {
        string provider = input.ModId, packageDirectory = input.ModDirectoryPath;
        string at = "manifest.json";
        try
        {
            string root = Path.Combine(packageDirectory, "language");
            int remaining = LanguageBundle.MaxText;
            if (target != null)
            {
                RejectLink(packageDirectory);
                foreach (var path in Directory.EnumerateFileSystemEntries(packageDirectory))
                {
                    RejectLink(path);
                    if (Path.GetFileName(path) != (Directory.Exists(path) ? "language" : "mod.json"))
                        throw new FormatException($"独立译包根目录只允许 mod.json 和 language/，发现 {Path.GetFileName(path)}。");
                }
            }
            RejectLink(root);
            string bundle = Path.Combine(root, LanguageBundle.FileName);
            Dictionary<string, byte[]>? packed = null;
            if (Path.Exists(bundle))
            {
                at = LanguageBundle.FileName;
                RejectLink(bundle);
                if (capture != null || Directory.EnumerateFileSystemEntries(root).Count() != 1)
                    throw new FormatException("请从明文目录发布；已打包目录只能含一个 book.jyl。");
                packed = LanguageBundle.Open(bundle, provider, input.ModVersion, input.TranslationDependency,
                    input.LanguageKeyDirectory);
            }
            string Text(string file, int limit)
            {
                byte[] bytes;
                if (packed != null)
                {
                    if (!packed.Remove(file, out var data)) throw new FormatException($"发布件缺少 {file}。");
                    bytes = data;
                }
                else bytes = ReadFile(root, file, Math.Min(limit, remaining));
                if (bytes.Length > limit || bytes.Length > remaining)
                    throw new FormatException("文件或语言包超出字节上限。");
                remaining -= bytes.Length;
                capture?.Add(file, bytes);
                return DecodeUtf8(bytes);
            }
            at = "manifest.json";
            var manifest = JsonSerializer.Deserialize<Manifest>(Text(at, 256 * 1024), Options)
                ?? throw new FormatException("清单不能为空。");
            if (manifest.Format != 1) throw new FormatException("format 必须为 1。");
            if (string.IsNullOrWhiteSpace(provider) || manifest.Target != (target?.Provider ?? provider))
                throw new FormatException(target == null ? "target 必须为当前包 ID。" : $"target 必须为依赖目标 {target.Provider}。");
            if (target != null && manifest.Version != input.ModVersion)
                throw new FormatException($"version 必须为独立译包自身版本 {input.ModVersion}。");
            if (string.IsNullOrWhiteSpace(manifest.Version) || manifest.Version.Length > 64 ||
                manifest.Version.Any(char.IsWhiteSpace) || manifest.Version.Any(char.IsControl))
                throw new FormatException("version 需要非空版本号（最多 64 字符）。");
            at = "manifest.json:defaultLanguage";
            string primary = LanguagePack.Normalize(manifest.DefaultLanguage);
            if (target != null && primary != target.DefaultLanguage)
                throw new FormatException($"译包不能更改 {target.Provider} 默认语言 {target.DefaultLanguage}。");
            at = "manifest.json:files";
            if (manifest.Files is not { Length: > 0 and <= 1024 })
                throw new FormatException("files 需要 1～1024 个文件。");

            var files = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var rows = new Dictionary<(string Language, string Key), LanguageEntry>();
            foreach (string file in manifest.Files.Order(StringComparer.Ordinal))
            {
                at = $"manifest.json:files ({file})";
                if (!files.Add(file)) throw new FormatException("重复文件。");
                string language = FileLanguage(file);
                at = file;
                string content = Text(file, 4 * 1024 * 1024);
                ReadRows(content, language, file, rows, ref at);
            }

            at = "manifest.json:defaultLanguage";
            Dictionary<string, string>? fingerprints = null;
            if (target != null)
            {
                at = "sources.json";
                fingerprints = JsonSerializer.Deserialize<Dictionary<string, string>>(
                    Text(at, LanguageBundle.MaxText), Options);
                if (rows.Count == 0 || fingerprints == null ||
                    fingerprints.Count != rows.Keys.Select(k => k.Key).Distinct(StringComparer.Ordinal).Count())
                    throw new FormatException("独立译包正文不能为空，每个已译键必须且只能有一个源文指纹。");
            }
            else if (!rows.Keys.Any(k => k.Language == primary))
                throw new FormatException($"缺少默认语言 {primary} 的正文。");
            foreach (var binding in new[] { input.ListingName, input.ListingDescription })
                if (binding is { } label &&
                    (!rows.TryGetValue((primary, label.Key), out var text) || text.Value != label.Original))
                    throw new FormatException($"清单显示键 {label.Key} 缺失或默认语言与 mod.json 原值不一致。");
            foreach (var (id, row) in rows)
            {
                at = $"{row.File}:{row.Line} [{row.Language}:{row.Key}]";
                if (!(target?.Entries ?? rows).TryGetValue((primary, row.Key), out var source))
                    throw new FormatException($"默认语言 {primary} 未定义此键。");
                string digest = source.SourceSha256;
                bool stale = false;
                if (fingerprints != null)
                {
                    if (!fingerprints.TryGetValue(row.Key, out var saved) || saved is not { Length: 64 } ||
                        !saved.All(char.IsAsciiHexDigit))
                        throw new FormatException("sources.json 中缺少对应的 64 位十六进制源文指纹。");
                    digest = saved.ToLowerInvariant();
                    stale = digest != source.SourceSha256;
                }
                else if (digest.Length == 0)
                    digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(source.Value)));
                if (!stale && (target != null || row.Language != primary) && !SameTokens(row.Value, source.Value))
                    throw new FormatException("译文的变量、标签或引用与默认文案不符。");
                rows[id] = row with { SourceSha256 = digest, Stale = stale };
            }
            if (packed is { Count: > 0 })
                throw new FormatException("语言发布件夹带了未声明文件。");
            if (packed == null && (target != null || capture != null || release))
            {
                at = "manifest.json:files";
                ValidateContents(root, files, target != null);
            }
            return new(provider, manifest.Target, manifest.Version, primary, rows)
            {
                SourceFile = "language/" + (packed != null ? LanguageBundle.FileName : "manifest.json")
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException
            or JsonException or DecoderFallbackException)
        {
            throw new ContentLoadException($"{provider}/language/{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
        }
    }

    private static void ReadRows(string content, string language, string file,
        Dictionary<(string Language, string Key), LanguageEntry> rows, ref string at)
    {
        using var reader = new StringReader(content);
        int line = 0;
        while (reader.ReadLine() is { } raw)
        {
            at = $"{file}:{++line}";
            if (LanguageLine.ReadKey(raw) is not { } key) continue;
            at += $" [{language}:{key}]";
            string value = LanguageLine.ReadValue(raw);
            if (rows.TryGetValue((language, key), out var first))
                throw new FormatException($"重复键，首次定义于 {first.File}:{first.Line}。");
            if (rows.Count >= 250000) throw new FormatException("超过整包 250000 条上限。");
            rows.Add((language, key), new(language, key, value, file, line, ""));
        }
    }

    // Only the client assembly supplies bootstrap strings, never a mounted pack or mod directory.
    public static IReadOnlyDictionary<(string Language, string Key), LanguageEntry> ReadLauncher() =>
        ReadClientBook("launcher");

    internal static IReadOnlyDictionary<(string Language, string Key), LanguageEntry> ReadClientBook(string book)
    {
        var rows = new Dictionary<(string Language, string Key), LanguageEntry>();
        foreach (var language in new[] { "zh-Hans", "zh-Hant", "en" })
        {
            string file = $"{book}.{language}.yml";
            using var input = typeof(LanguagePackLoader).Assembly.GetManifestResourceStream(file)
                ?? throw new InvalidDataException(file);
            using var reader = new StreamReader(input, Strict);
            string at = file;
            try { ReadRows(reader.ReadToEnd(), language, file, rows, ref at); }
            catch (Exception error) when (error is FormatException or JsonException)
            {
                throw new InvalidDataException($"{at}: {error.Message}", error);
            }
        }
        foreach (var entry in rows.Values)
            if (!rows.TryGetValue(("zh-Hans", entry.Key), out var source) ||
                !SameTokens(entry.Value, source.Value) ||
                !rows.ContainsKey(("zh-Hant", entry.Key)) || !rows.ContainsKey(("en", entry.Key)))
                throw new InvalidDataException($"{entry.File}:{entry.Line} {entry.Key} 客户端文案或占位不匹配。");
        return rows.AsReadOnly();
    }

    private static void ValidateContents(string root, HashSet<string> files, bool translation)
    {
        var allowed = new HashSet<string>(StringComparer.Ordinal) { "manifest.json" };
        if (translation) allowed.Add("sources.json");
        foreach (string file in files)
        {
            allowed.Add(file);
            for (int i = file.IndexOf('/'); i >= 0; i = file.IndexOf('/', i + 1))
                allowed.Add(file[..(i + 1)]);
        }
        Check(root);
        void Check(string directory)
        {
            foreach (var path in Directory.EnumerateFileSystemEntries(directory))
            {
                RejectLink(path);
                var child = Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/');
                bool dir = Directory.Exists(path);
                if (!allowed.Contains(dir ? child + "/" : child))
                    throw new FormatException($"语言发布目录不能含未声明的文件或目录：{child}。");
                if (dir) Check(path);
            }
        }
    }

    private const string Variable = @"\$[\p{L}_〇][\p{L}\d_〇]*\$";
    private static readonly Regex Variables = new(Variable, RegexOptions.NonBacktracking);
    private static readonly Regex Protected = new(
        Variable + @"|\{[^{}\n]+\}|\[/?[a-zA-Z#][^\]\n]*\]|@(?:text|loc)\([^()\n]+\)",
        RegexOptions.NonBacktracking);

    // A translation may move arguments and translate authorized prose, but not logic,
    // quantity categories, markup or link targets.
    private static bool SameTokens(string value, string source)
    {
        static (List<string> Arguments, List<string> Conditions, List<string> Quantities, List<string> Selections,
            List<string> Structure, List<string> Invalid) Layout(string text)
        {
            var arguments = new List<string>();
            var conditions = new List<string>();
            var quantities = new List<string>();
            var selections = new List<string>();
            var structure = new List<string>();
            var invalid = new List<string>();
            foreach (Match m in Protected.Matches(text))
            {
                if (m.Value[0] == '{')
                {
                    string[] pieces = m.Value[1..^1].Split('|');
                    string head = pieces[0];
                    if (head.EndsWith(":plural", StringComparison.Ordinal))
                    {
                        var categories = new List<string>();
                        var unique = new HashSet<string>(StringComparer.Ordinal);
                        bool valid = pieces.Length is >= 2 and <= 18;
                        foreach (string form in pieces.Skip(1))
                        {
                            int equals = form.IndexOf('=');
                            string category = equals < 0 ? "" : form[..equals];
                            string body = equals < 0 ? "" : form[(equals + 1)..];
                            bool categoryValid = category is "zero" or "one" or "two" or "few" or "many" or "other" ||
                                category.StartsWith('=') &&
                                decimal.TryParse(category.AsSpan(1), NumberStyles.AllowLeadingSign |
                                    NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);
                            if (!categoryValid || body.Length == 0 || !unique.Add(category))
                                valid = false;
                            else categories.Add(category);
                        }
                        if (!categories.Contains("other", StringComparer.Ordinal)) valid = false;
                        if (valid)
                            quantities.Add(head);
                        else invalid.Add(m.Value);
                    }
                    else if (head.EndsWith(":select", StringComparison.Ordinal))
                    {
                        var choices = new HashSet<string>(StringComparer.Ordinal);
                        bool valid = pieces.Length is >= 2 and <= 7;
                        foreach (string form in pieces.Skip(1))
                        {
                            int equals = form.IndexOf('=');
                            string category = equals < 0 ? "" : form[..equals];
                            string body = equals < 0 ? "" : form[(equals + 1)..];
                            if (category.Length is < 1 or > 24 || !category.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-') ||
                                body.Length == 0 || !choices.Add(category)) valid = false;
                        }
                        if (!choices.Contains("other")) valid = false;
                        if (valid) selections.Add(head);
                        else invalid.Add(m.Value);
                    }
                    else if (pieces.Length == 1)
                        arguments.Add(head);
                    else if (pieces.Length == 3 && pieces[1].Length > 0 && pieces[2].Length > 0)
                        conditions.Add(head);
                    else invalid.Add(m.Value);
                    continue;
                }
                if (m.Value[0] != '$') structure.Add(m.Value);
            }
            string stripped = Protected.Replace(text, "");
            if (stripped.Contains('{') || stripped.Contains('}') || stripped.Contains('$') ||
                Regex.IsMatch(stripped, @"\[/?[a-zA-Z#][^\]\n]*\]|@(?:text|loc)\(", RegexOptions.NonBacktracking))
                invalid.Add("unmatched protected marker");
            return (arguments, conditions, quantities, selections, structure, invalid);
        }
        // Check variable reads even inside other tokens. Translation may change word
        // order but never the identity or multiplicity of a legacy story variable.
        static IEnumerable<string> Reads(string text) =>
            Variables.Matches(text).Select(m => m.Value).Order(StringComparer.Ordinal);
        if ((value.Contains('$') || source.Contains('$')) && !Reads(value).SequenceEqual(Reads(source))) return false;
        var left = Layout(value);
        var right = Layout(source);
        static string NumberKey(string token) => token.Split(':', 2)[0];
        var rightFields = right.Arguments.Concat(right.Quantities).Select(NumberKey).ToList();
        var leftSelections = left.Selections.Select(NumberKey).ToList();
        var rightSelections = right.Selections.Select(NumberKey).ToList();
        // A translated sentence may replace the character's owner name with an
        // explicit grammatical form. Generic name also denotes skills and talents.
        bool replacesOwnerWithGender = leftSelections.Count(key => key == "gender") == 1 &&
            !rightSelections.Contains("gender");
        if (replacesOwnerWithGender)
        {
            int owner = rightFields.FindIndex(field => field == "owner");
            if (owner >= 0 && rightFields.Count(field => field == "owner") == 1)
            {
                rightFields.RemoveAt(owner);
                leftSelections.Remove("gender");
            }
        }
        static string Format(string token)
        {
            int colon = token.IndexOf(':');
            return colon < 0 ? "" : token[(colon + 1)..];
        }
        var sourceFields = right.Arguments.Concat(right.Quantities).ToList();
        var translatedFields = left.Arguments.Concat(left.Quantities).ToList();
        if (replacesOwnerWithGender) sourceFields.Remove("owner");
        // Match each named read and its presentation type. A plain numeric value
        // may gain or drop plural grammar; other format changes alter the source slot.
        bool sameFields = sourceFields.Count == translatedFields.Count;
        if (sameFields)
        {
            foreach (string key in sourceFields.Select(NumberKey).Distinct(StringComparer.Ordinal))
            {
                var sourceFormats = sourceFields.Where(field => NumberKey(field) == key).Select(Format).ToList();
                var translatedFormats = translatedFields.Where(field => NumberKey(field) == key).Select(Format).ToList();
                if (sourceFormats.Count != translatedFormats.Count)
                {
                    sameFields = false;
                    break;
                }
                foreach (string format in sourceFormats)
                {
                    int match = translatedFormats.FindIndex(candidate => candidate == format ||
                        format.Length == 0 && candidate == "plural" || format == "plural" && candidate.Length == 0);
                    if (match < 0) { sameFields = false; break; }
                    translatedFormats.RemoveAt(match);
                }
                if (!sameFields) break;
            }
        }
        return sameFields &&
            left.Conditions.Order(StringComparer.Ordinal).SequenceEqual(right.Conditions.Order(StringComparer.Ordinal)) &&
            leftSelections.Order(StringComparer.Ordinal).SequenceEqual(rightSelections.Order(StringComparer.Ordinal)) &&
            left.Structure.SequenceEqual(right.Structure) && left.Invalid.Count == 0 && right.Invalid.Count == 0;
    }

    // Offline translation tools must accept the same grammatical changes as the loader.
    public static bool HasSameProtectedTokens(string value, string source) => SameTokens(value, source);

    public static string[] ProtectedTokens(string text) =>
        Protected.Matches(text).Select(match => match.Value).ToArray();

    internal static string FileLanguage(string file)
    {
        if (string.IsNullOrEmpty(file) || file.Length > 200 || !file.EndsWith(".yml", StringComparison.Ordinal))
            throw new FormatException("需要语言目录下的 .yml 相对路径（最多 200 字符）。");
        var parts = file[..^4].Split('/');
        if (parts.Length is < 2 or > 8 || parts.Any(p =>
            p.Length is < 1 or > 64 || !p.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_') ||
            Regex.IsMatch(p, @"\A(?:con|prn|aux|nul|com[0-9]|lpt[0-9])\z",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            throw new FormatException("无效语言文件路径。");
        return LanguagePack.Normalize(parts[0]);
    }

    internal static void RejectLink(string path)
    {
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
            throw new FormatException("语言目录或文件不能为链接。");
    }

    private static readonly UTF8Encoding Strict = new(false, true);

    private static byte[] ReadFile(string root, string file, int limit)
    {
        string path = root;
        foreach (string part in file.Split('/'))
        {
            path = Path.Combine(path, part);
            RejectLink(path);
        }
        using var input = File.OpenRead(path);
        long size = input.Length;
        if (size > limit) throw new FormatException("文件或语言包超出字节上限。");
        byte[] data = new byte[size];
        input.ReadExactly(data);
        if (input.ReadByte() != -1) throw new IOException("读取过程中长度改变。");
        return data;
    }

    private static string DecodeUtf8(byte[] data)
    {
        var bytes = data.AsSpan();
        string content = Strict.GetString(bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[3..] : bytes);
        if (content.AsSpan().IndexOf('\r') >= 0 && content.Replace("\r\n", "").Contains('\r'))
            throw new FormatException("文件换行只允许 LF 或 CRLF。");
        return content;
    }
}
