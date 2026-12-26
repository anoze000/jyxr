using Game.Core.Definitions;

namespace Game.Content.Loading;

// Owned by a single assembled repository. No runtime reads from mod directories.
internal sealed class LoadedLanguageCatalog : ILanguageCatalog
{
    private readonly Dictionary<string, LanguagePack[]> _layers;
    private readonly Dictionary<string, (string? Version, int Order)> _mods;
    private readonly Lazy<ILookup<(string Kind, string? Id), ContentOrigin>> _origins;
    private readonly Dictionary<string, string[]> _languages;

    internal LoadedLanguageCatalog(IReadOnlyList<ModContentInput> inputs, IReadOnlyList<LanguagePack> packs,
        IEnumerable<ContentOrigin> origins)
    {
        _mods = inputs.Select((m, i) => (m.ModId, m.ModVersion, Order: i + 1))
            .ToDictionary(m => m.ModId, m => (m.ModVersion, m.Order), StringComparer.Ordinal);
        _layers = packs.GroupBy(p => p.Target).ToDictionary(g => g.Key, g => g.Reverse().ToArray(),
            StringComparer.Ordinal);
        // Presentation loaders finish recording origins before the first runtime query.
        _origins = new(() => origins.ToLookup(o => (o.Kind, o.Id)));
        _languages = _layers.ToDictionary(g => g.Key, g => g.Value
            .SelectMany(p => p.Entries.Keys.Select(k => k.Language)).Distinct().ToArray());
    }

    internal RuleTextBinding Bind(string target, LanguageSlot slot, string key, string text,
        IReadOnlyDictionary<string, string>? inline)
    {
        if (!_layers.TryGetValue(target, out var layers) ||
            !layers[^1].Entries.TryGetValue((layers[^1].DefaultLanguage, key), out var source))
            throw new FormatException($"{target}:{key} 缺少必需的本包默认文案。");
        if (source.Value != text && (inline == null || !inline.Values.Contains(source.Value, StringComparer.Ordinal)))
            throw new FormatException($"{target}:{key} 的默认语言分册必须包含与绑定文本一致的源文。");
        var locales = InlineLocales(inline);
        var values = from pack in layers
                     from tag in _languages[target]
                     let row = pack.Entries.GetValueOrDefault((tag, key))
                     where row is { Stale: false } && (source.Value == text || inline?.Values.Contains(source.Value, StringComparer.Ordinal) == true)
                     select row.Value;
        return new(this, slot, target, key, text, locales, values.Distinct().ToArray());
    }

    public LanguageResolution Resolve(string target, string key, string language, string? original = null,
        IReadOnlyDictionary<string, string>? inline = null, LanguageSlot? slot = null,
        Func<string, bool>? accepts = null)
    {
        var trace = new List<LanguageAttempt>();
        var rejected = new HashSet<string>(StringComparer.Ordinal);
        var owner = slot == null ? null : _origins.Value[(slot.Kind, slot.Id)].LastOrDefault(o =>
            o.Path == slot.Path || slot.Path.StartsWith(o.Path + "/", StringComparison.Ordinal));
        if (slot != null && owner == null)
        {
            trace.Add(new(target, null, "", LanguageValueSource.Unavailable, null, null, "未知内容位置"));
            return new(target, key, null, null, trace.AsReadOnly());
        }
        if (owner != null && owner.ModId != target)
        {
            trace.Add(new(target, _mods.GetValueOrDefault(target).Version, "", LanguageValueSource.Unavailable,
                owner.FilePath, null, $"已由 {owner.ModId} 替换，忽略旧绑定"));
            // A key from a replaced segment does not grant a binding to a new segment.
            target = owner.ModId;
            return FinishOriginal();
        }

        var layers = _layers.GetValueOrDefault(target) ?? [];
        var package = layers.LastOrDefault();
        var source = package?.Entries.GetValueOrDefault((package.DefaultLanguage, key));
        var current = original == null || original == source?.Value;
        var locales = InlineLocales(inline);
        string tag = "";
        if (!string.IsNullOrEmpty(language))
        {
            try { tag = LanguagePack.Normalize(language); }
            catch (FormatException)
            {
                trace.Add(new(target, package?.Version, language, LanguageValueSource.Unavailable,
                    null, null, "不支持的请求语言，使用默认文案"));
            }
        }
        bool visitedDefault = false;
        // Each step shortens the tag. Manifests cannot inject arbitrary fallback edges.
        while (tag.Length > 0)
        {
            visitedDefault |= tag == package?.DefaultLanguage;
            foreach (var layer in layers)
            {
                var row = layer.Entries.GetValueOrDefault((tag, key));
                var kind = layer.IsTranslation ? LanguageValueSource.Translation : LanguageValueSource.Package;
                string? reason = row == null ? "缺译" : row.Stale ? "源文指纹过期" :
                    !current ? "当前显示原文已变" : null;
                var hit = Try(layer.Provider, layer.Version, tag, kind, row?.File, row?.Line, row?.Value, reason);
                if (hit != null) return hit;
            }
            if (locales != null)
            {
                var hit = Try(target, _mods.GetValueOrDefault(target).Version, tag, LanguageValueSource.Inline,
                    owner?.FilePath, null, locales.GetValueOrDefault(tag));
                if (hit != null) return hit;
            }
            tag = LanguageTag.Parent(tag);
        }
        if (package != null && !visitedDefault)
        {
            var hit = Try(target, package.Version, package.DefaultLanguage, LanguageValueSource.Default,
                source?.File, source?.Line, source?.Value, current ? null : "当前显示原文已变");
            if (hit != null) return hit;
        }
        return FinishOriginal();

        LanguageResolution FinishOriginal()
        {
            if (original != null)
            {
                var hit = Try(target, _mods.GetValueOrDefault(target).Version, "", LanguageValueSource.Original,
                    owner?.FilePath, null, original);
                if (hit != null) return hit;
            }
            trace.Add(new(target, null, "", LanguageValueSource.Unavailable, null, null, "无可显示候选"));
            return new(target, key, null, null, trace.AsReadOnly());
        }

        LanguageResolution? Try(string provider, string? version, string locale, LanguageValueSource kind,
            string? file, int? line, string? candidate, string? reason = null)
        {
            if (reason == null && string.IsNullOrWhiteSpace(candidate)) reason = "缺译";
            if (reason == null && accepts != null && (rejected.Contains(candidate!) || !accepts(candidate!)))
            {
                rejected.Add(candidate!);
                reason = "显示约束不符";
            }
            int? order = _mods.TryGetValue(provider, out var mod) ? mod.Order : null;
            var attempt = new LanguageAttempt(provider, version, locale, kind, file, line, reason ?? "命中", order);
            trace.Add(attempt);
            return reason == null ? new(target, key, candidate, attempt, trace.AsReadOnly()) : null;
        }
    }

    private static Dictionary<string, string>? InlineLocales(IReadOnlyDictionary<string, string>? values)
    {
        if (values == null) return null;
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (language, value) in values)
            if (!result.TryAdd(LanguagePack.Normalize(language), value))
                throw new FormatException($"内联语言重复：{language}。");
        return result;
    }
}
