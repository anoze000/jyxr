using System.Collections.Frozen;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Model;

namespace Game.Core.Definitions;

public enum TextSlot { Talent, External, Internal, Special, Forecast, Panel, Feedback, Interpolated }

public sealed record RuleTextBinding(ILanguageCatalog Catalog, LanguageSlot Slot, string Target, string Key, string Original,
    IReadOnlyDictionary<string, string>? Inline, IReadOnlyList<string> Candidates);

public sealed class RuleTextCatalog(IEnumerable<RuleText> entries)
{
    private readonly FrozenDictionary<(TextSlot, string), RuleText> _entries =
        entries.ToFrozenDictionary(e => (e.Slot, e.Id));
    public static RuleTextCatalog Empty { get; } = new([]);
    public RuleText? Find(TextSlot slot, string id) => _entries.GetValueOrDefault((slot, id));
}

// Compile once, before publishing a repository. Values and conditional arms are plain text.
public sealed class RuleText
{
    private sealed record Part(string Key, string? Yes = null, string? No = null, bool Literal = false,
        string? Format = null, IReadOnlyDictionary<string, string>? Forms = null);
    private readonly Dictionary<string, Part[]> _lines = new(StringComparer.OrdinalIgnoreCase);
    private readonly RuleTextBinding? _binding;
    private readonly Dictionary<string, Part[]>? _translated;
    private readonly InfoPage? _page;
    private readonly InfoList _list;
    private readonly FeedbackFields? _feedback;
    private readonly IReadOnlyDictionary<string, ExpressionValueKind>? _valueKinds;
    public TextSlot Slot { get; }
    public string Id { get; }
    public HookContinuation? Counter { get; }
    public LethalGuardEffect? Guard { get; }

    public RuleText(TextSlot slot, string id, string text, IReadOnlyDictionary<string, string>? locales = null,
        HookAffix? hook = null, InfoPage? page = null, InfoList list = InfoList.Self,
        FeedbackFields? feedback = null, RuleTextBinding? binding = null,
        IReadOnlyDictionary<string, ExpressionValueKind>? valueKinds = null)
    {
        if ((slot == TextSlot.Panel) != page.HasValue) throw new FormatException("面板模板须指定页面。");
        if ((slot == TextSlot.Feedback) != (feedback != null)) throw new FormatException("战斗反馈须指定用途。");
        _feedback = feedback;
        if (slot == TextSlot.Interpolated && (valueKinds is not { Count: > 0 } || valueKinds.Keys.Any(k =>
            string.IsNullOrWhiteSpace(k) || !k.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '.'))))
            throw new FormatException("内嵌译文须声明具名只读字段。");
        if (slot != TextSlot.Interpolated && valueKinds != null)
            throw new FormatException("具名只读字段仅适用于内嵌译文。");
        _valueKinds = valueKinds;
        _page = page;
        _list = list;
        Slot = slot;
        Id = id;
        Counter = hook?.Continuation;
        Guard = hook?.Effects is [LethalGuardEffect guard] ? guard : null;
        _lines.Add("", Compile(text));
        if (binding != null)
        {
            _binding = binding;
            _translated = new(StringComparer.Ordinal) { [text] = _lines[""] };
            foreach (var value in binding.Candidates.Concat(binding.Inline?.Values ?? []))
            {
                // A long translation may be usable in another slot; reject it only here.
                if (value.Length > (slot == TextSlot.Forecast ? 96 : 1024)) continue;
                var translated = Compile(value);
                if (value == text) continue;
                if (!SameGrammar(_lines[""], translated))
                    throw new FormatException("译文改变了说明占位、格式或条件规则。");
                _translated.TryAdd(value, translated);
            }
        }
        if (locales is null) return;
        if (locales.Count > 32) throw new FormatException("每项最多 32 份译文。");
        foreach (var (locale, translation) in locales)
        {
            string tag = LanguageTag.Normalize(locale);
            var translated = Compile(translation);
            // The original inline locale field predates stable language bindings. Keep its
            // existing fallback behavior; explicitly bound F80 translations are validated above.
            if (binding != null && !SameGrammar(_lines[""], translated) || !_lines.TryAdd(tag, translated))
                throw new FormatException($"语言标识无效或重复：{locale}。");
            _translated?.TryAdd(translation, _lines[tag]);
        }
    }

    private static bool SameGrammar(IEnumerable<Part> source, IEnumerable<Part> translation)
    {
        if (source.Any(static part => part.Literal && part.Key.Contains('{')) ||
            translation.Any(static part => part.Literal && part.Key.Contains('{'))) return false;
        static string Signature(Part part) => part.Format == "plural" || part.Forms != null && part.Format == "plural" ||
            SupportsNumber(part.Key) && part.Format == null
                ? $"quantity\0{part.Key}"
                : part.Forms != null || part.Key == "gender"
                    ? $"choice\0{part.Key}\0{part.Format}"
                    : SupportsNumber(part.Key)
                        ? $"number\0{part.Key}\0{part.Format}"
                        : part.Yes != null ? $"condition\0{part.Key}\0{part.Format}" : $"value\0{part.Key}\0{part.Format}";
        static IEnumerable<string> Tokens(IEnumerable<Part> parts) =>
            parts.Where(static p => !p.Literal).Select(Signature).Order(StringComparer.Ordinal);
        static IEnumerable<string> Markup(IEnumerable<Part> parts) => parts.SelectMany(static part =>
                part.Literal ? [part.Key] : part.Yes != null ? [part.Yes, part.No!] :
                part.Forms?.Values ?? [])
            .SelectMany(static text => Regex.Matches(text, @"\[/?[a-zA-Z#][^\]\n]*\]",
                RegexOptions.NonBacktracking).Select(static match => match.Value))
            .Order(StringComparer.Ordinal);
        var originalTokens = source.Where(static p => !p.Literal).ToArray();
        var translatedTokens = translation.Where(static p => !p.Literal).ToArray();
        bool usesGender = translatedTokens.Any(static p => p.Key == "gender");
        int ownerCount = originalTokens.Count(static p => p.Key == "owner");
        bool genderIsDerived = translatedTokens.Count(static p => p.Key == "gender") <= 1 &&
            (!usesGender || ownerCount == 1);
        bool replaceOwnerWithGender = usesGender && ownerCount == 1;
        bool sameBindings = Tokens(originalTokens.Where(p => p.Key != "gender" &&
                !(replaceOwnerWithGender && p.Key == "owner")))
            .SequenceEqual(Tokens(translatedTokens.Where(static p => p.Key != "gender")));
        return genderIsDerived && sameBindings &&
            Markup(source).SequenceEqual(Markup(translation));
    }

    private Part[] Compile(string text)
    {
        int limit = _feedback?.Slot switch
        {
            FeedbackSlot.Meter => 32, FeedbackSlot.Float => 64, FeedbackSlot.Range => 96,
            FeedbackSlot.Log => 256, _ => Slot == TextSlot.Forecast ? 96 : 1024
        };
        if (string.IsNullOrWhiteSpace(text) || text.Length > limit ||
            text.Any(c => char.IsControl(c) && (c != '\n' || Slot is TextSlot.Forecast or TextSlot.Feedback)))
            throw new FormatException($"说明不能为空、含控制字符或超过 {limit} 字符。");
        var parts = new List<Part>();
        int start = 0, fields = 0;
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] == '}') throw new FormatException("多余的 }。");
            if (text[i] != '{') continue;
            if (start < i) parts.Add(new(text[start..i], Literal: true));
            int end = text.IndexOf('}', i + 1);
            if (end < 0 || ++fields > 48) throw new FormatException("缺少 } 或超过 48 个占位。");
            string token = text[(i + 1)..end];
            var pieces = token.Split('|');
            string head = pieces[0];
            int colon = head.LastIndexOf(':');
            string key = colon < 0 ? head : head[..colon];
            string? format = colon < 0 ? null : head[(colon + 1)..];
            if (format != null && (format != "select" && !SupportsNumber(key) ||
                format is not ("0" or "0.0" or "0.00" or "percent" or "signed" or "plural" or "select" or "locale0" or
                    "locale1" or "locale2" or "localePercent")))
                throw new FormatException($"此处数字格式无效：{token}。");
            bool condition = _feedback != null ? key is "critical" or "blocked" :
                _page is { } page ? InfoLine.Accepts(page, _list, key, true) :
                _valueKinds?.GetValueOrDefault(key) == ExpressionValueKind.Boolean ||
                key is "below" or "available" or "sealed" or "unlocked" or "limited";
            bool numeric = SupportsNumber(key) || _valueKinds?.GetValueOrDefault(key) == ExpressionValueKind.Number;
            if (token.Contains('{') || !Accepts(key) && !(format != null && numeric &&
                (Slot != TextSlot.Feedback || key is "amount" or "current" or "value" or "max" or "percent")))
                throw new FormatException($"此处占位或条件格式无效：{token}。");
            if (pieces.Length == 1 && condition && format == null)
                throw new FormatException($"条件字段 {key} 需要显式的真／假分支。");
            if (pieces.Length == 1) parts.Add(new(key, Format: format));
            else if (condition && format == null && pieces.Length == 3 &&
                pieces.Skip(1).All(static p => !string.IsNullOrWhiteSpace(p)))
                parts.Add(new(key, pieces[1], pieces[2]));
            else if (!condition && format == "plural" && numeric &&
                TryQuantity(pieces.Skip(1), out var forms))
                parts.Add(new(key, Format: "plural", Forms: forms));
            else if (format == "select" && (key == "gender" || _valueKinds?.GetValueOrDefault(key) == ExpressionValueKind.Text) &&
                TrySelect(pieces.Skip(1), out var choices))
                parts.Add(new(key, Format: "select", Forms: choices));
            else throw new FormatException($"此处占位或条件格式无效：{token}。");
            i = end;
            start = i + 1;
        }
        if (start < text.Length) parts.Add(new(text[start..], Literal: true));
        return parts.ToArray();
    }

    private static bool TryQuantity(IEnumerable<string> forms, out IReadOnlyDictionary<string, string> result)
    {
        result = new Dictionary<string, string>();
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var form in forms)
        {
            int equal = form.IndexOf('=', form.StartsWith('=') ? 1 : 0);
            if (equal < 1 || equal == form.Length - 1) return false;
            var category = form[..equal];
            if (category is not ("zero" or "one" or "two" or "few" or "many" or "other") &&
                (!category.StartsWith('=') || !decimal.TryParse(category.AsSpan(1),
                    NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint,
                    CultureInfo.InvariantCulture, out _))) return false;
            string normalized = category.StartsWith('=') && decimal.TryParse(category.AsSpan(1),
                NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var exact)
                ? "=" + exact.ToString(CultureInfo.InvariantCulture) : category;
            if (!parsed.TryAdd(normalized, form[(equal + 1)..])) return false;
        }
        if (!parsed.ContainsKey("other") || parsed.Count is < 1 or > 17)
        {
            result = new Dictionary<string, string>();
            return false;
        }
        result = parsed;
        return true;
    }

    private static bool TrySelect(IEnumerable<string> forms, out IReadOnlyDictionary<string, string> result)
    {
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var form in forms)
        {
            int equal = form.IndexOf('=');
            if (equal < 1 || equal == form.Length - 1 ||
                form[..equal] is not ("male" or "female" or "neutral" or "animal" or "eunuch" or "other") ||
                !parsed.TryAdd(form[..equal], form[(equal + 1)..]))
            {
                result = new Dictionary<string, string>();
                return false;
            }
        }
        if (!parsed.ContainsKey("other") || parsed.Count is < 1 or > 6)
        {
            result = new Dictionary<string, string>();
            return false;
        }
        result = parsed;
        return true;
    }

    private static bool SupportsNumber(string key) =>
        key.StartsWith("stat.", StringComparison.Ordinal) ||
        key is "quantity" or "silver" or "hp" or "maxHp" or "mp" or "maxMp" or "level" or "hpPercent" or
            "experience" or "points" or "equipmentCount" or "skillCount" or "uses" or "limit" or "threshold" or
            "keepHp" or "turns" or "skillLevel" or "baseMp" or "cost" or "rageCost" or "cooldown" or
            "chargeAt" or "targetHp" or "afterHp" or "afterMp" or "targetAfterHp" or "afterCooldown" or
            "amount" or "x" or "y" or "centers" or "cells" or "allies" or "enemies" or "value" or "max" or "percent" or
            "requested" or "incoming" or "dealt" or "before" or "after" or "spent" or "pool" or "prevented" or
            "remaining" or "assigned" or "actual" or "received" or "overflow" or "clipped" or "current" or "count" or
            "lostLevels" or "lostTurns" or "number" or "members" or "silver";

    private bool Accepts(string key)
    {
        if (_feedback != null) return _feedback.Accepts(key);
        if (_page is { } page)
            return InfoLine.Accepts(page, _list, key, false) || InfoLine.Accepts(page, _list, key, true);
        if (_valueKinds?.ContainsKey(key) == true) return Slot == TextSlot.Interpolated;
        if (key == "gender") return Slot is TextSlot.Talent or TextSlot.External or TextSlot.Internal or TextSlot.Special or TextSlot.Forecast;
        if (key is "name" or "owner" or "hp" or "maxHp" or "mp" or "maxMp" or "level" or "hpPercent")
            return Slot is not (TextSlot.Feedback or TextSlot.Panel);
        if (key.StartsWith("stat.", StringComparison.Ordinal))
            return Enum.TryParse<StatType>(key[5..], out var stat) && Enum.GetName(stat) == key[5..];
        return Slot switch
        {
            TextSlot.Forecast => key is "target" or "targetHp" or "afterHp" or "afterMp" or "targetAfterHp" or "afterCooldown",
            TextSlot.Talent => key switch
            {
                "unlocked" or "points" => true,
                "uses" or "limit" => Counter?.Limit != null,
                "below" or "threshold" => Guard?.Below != null,
                "keepHp" => Guard is { Mode: "limit", HpRate: null },
                "turns" => Guard?.RequiredBuff != null,
                _ => false
            },
            _ => key is "quantity" or "skillLevel" or "baseMp" or "cost" or "rageCost" or "cooldown" or
                "uses" or "limited" or "available" or "sealed" or "chargeAt"
        };
    }

    public string? Render(string locale, Func<string, object?> read, Func<int, bool>? hasGlyph = null) =>
        Render(locale, read, out _, hasGlyph);

    public string? Render(string locale, Func<string, object?> read, out LanguageResolution? resolution,
        Func<int, bool>? hasGlyph = null)
    {
        resolution = null;
        if (_binding != null)
        {
            string? rendered = null;
            resolution = _binding.Catalog.Resolve(_binding.Target, _binding.Key, locale, _binding.Original, _binding.Inline,
                _binding.Slot,
                accepts: value => _translated!.TryGetValue(value, out var compiled) &&
                    (rendered = FormatLine(compiled, read, locale)) != null && Visible(rendered, hasGlyph));
            return resolution.Selected == null ? null : rendered;
        }
        string tag = locale.Replace('_', '-');
        while (true)
        {
            if (_lines.TryGetValue(tag, out var parts))
            {
                var line = FormatLine(parts, read, locale);
                if (line == null || Visible(line, hasGlyph)) return line;
            }
            if (tag.Length == 0) return null;
            int split = tag.LastIndexOf('-');
            tag = split < 0 ? "" : tag[..split];
        }
    }

    private static bool Visible(string line, Func<int, bool>? hasGlyph) =>
        hasGlyph == null || line.EnumerateRunes().All(r => Rune.IsWhiteSpace(r) || hasGlyph(r.Value));

    private static string? FormatLine(Part[] parts, Func<string, object?> read, string locale)
    {
        var result = new StringBuilder();
        foreach (var part in parts)
        {
            if (part.Literal) result.Append(part.Key);
            else
            {
                object? value = read(part.Key);
                if (part.Format == "plural")
                {
                    if (value == null) result.Append("—");
                    else if (TryNumber(value!, out var amount) && double.IsFinite(amount))
                    {
                        string exact = "=" + amount.ToString("G", CultureInfo.InvariantCulture);
                        string category = PluralCategory(locale, amount);
                        var forms = part.Forms!;
                        string selected = forms.TryGetValue(exact, out var exactText) ? exactText :
                            forms.TryGetValue(category, out var categoryText) ? categoryText : forms["other"];
                        result.Append(selected.Replace("#", FormatPluralNumber(value, locale),
                            StringComparison.Ordinal));
                    }
                    else return null;
                }
                else if (part.Format == "select")
                {
                    string choice = value?.ToString()?.ToLowerInvariant() ?? "other";
                        var forms = part.Forms!;
                        result.Append(forms.GetValueOrDefault(choice) ?? forms.GetValueOrDefault("other", "—"));
                }
                else if (part.Yes != null)
                    result.Append(value switch { bool flag => flag ? part.Yes : part.No, _ => "—" });
                else
                {
                    var formatted = FormatValue(value, part.Format, locale);
                    if (formatted == null) return null;
                    result.Append(formatted);
                }
            }
            if (result.Length > 4096) return null;
        }
        return result.ToString();
    }

    private static string PluralCategory(string locale, double value)
    {
        string language = locale.Replace('_', '-').Split('-', 2)[0].ToLowerInvariant();
        if (language is "zh" or "ja" or "ko" or "th" or "vi") return "other";
        if (value != Math.Truncate(value)) return "other";
        long n = value is >= long.MinValue and <= long.MaxValue ? (long)value : long.MaxValue;
        return language switch
        {
            "ar" => n == 0 ? "zero" : n == 1 ? "one" : n == 2 ? "two" :
                n % 100 is >= 3 and <= 10 ? "few" : n % 100 is >= 11 and <= 99 ? "many" : "other",
            "ru" or "uk" or "be" => Math.Abs(n % 10) == 1 && Math.Abs(n % 100) != 11 ? "one" :
                Math.Abs(n % 10) is >= 2 and <= 4 && Math.Abs(n % 100) is not (>= 12 and <= 14) ? "few" :
                n == 0 || Math.Abs(n % 10) is >= 5 and <= 9 || Math.Abs(n % 100) is >= 11 and <= 14 ? "many" : "other",
            "pl" => n == 1 ? "one" : Math.Abs(n % 10) is >= 2 and <= 4 && Math.Abs(n % 100) is not (>= 12 and <= 14)
                ? "few" : n == 0 || Math.Abs(n % 10) is 0 or 1 or >= 5 || Math.Abs(n % 100) is >= 12 and <= 14
                    ? "many" : "other",
            "cs" or "sk" => n == 1 ? "one" : n is >= 2 and <= 4 ? "few" : "other",
            "sl" => Math.Abs(n % 100) == 1 ? "one" : Math.Abs(n % 100) == 2 ? "two" :
                Math.Abs(n % 100) is 3 or 4 ? "few" : "other",
            "en" or "de" or "es" or "it" or "nl" or "sv" or "da" or "no" => n == 1 ? "one" : "other",
            "fr" or "pt" => n is 0 or 1 ? "one" : "other",
            _ => "other"
        };
    }

    private static bool TryNumber(object value, out double result)
    {
        switch (value)
        {
            case byte n: result = n; return true;
            case sbyte n: result = n; return true;
            case short n: result = n; return true;
            case ushort n: result = n; return true;
            case int n: result = n; return true;
            case uint n: result = n; return true;
            case long n: result = n; return true;
            case ulong n: result = n; return true;
            case float n: result = n; return true;
            case double n: result = n; return true;
            case decimal n: result = (double)n; return true;
            default: result = 0; return false;
        }
    }

    private static string FormatPluralNumber(object value, string locale)
    {
        CultureInfo culture;
        try { culture = string.IsNullOrWhiteSpace(locale) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale.Replace('_', '-')); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
        return value switch
        {
            decimal decimalValue => TrimFraction(decimalValue.ToString("N", culture), culture.NumberFormat.NumberDecimalSeparator),
            _ when TryNumber(value, out var numericValue) => TrimFraction(numericValue.ToString("N", culture), culture.NumberFormat.NumberDecimalSeparator),
            _ => "—"
        };

        static string TrimFraction(string text, string separator)
        {
            int decimalAt = text.LastIndexOf(separator, StringComparison.Ordinal);
            if (decimalAt < 0) return text;
            int end = text.Length;
            while (end > decimalAt + separator.Length && text[end - 1] == '0') end--;
            if (end == decimalAt + separator.Length) end = decimalAt;
            return text[..end];
        }
    }

    private static string? FormatValue(object? value, string? format, string locale)
    {
        if (value == null) return "—";
        CultureInfo culture;
        try { culture = string.IsNullOrWhiteSpace(locale) ? CultureInfo.InvariantCulture : CultureInfo.GetCultureInfo(locale.Replace('_', '-')); }
        catch (CultureNotFoundException) { culture = CultureInfo.InvariantCulture; }
        if (format == null) return value is double number
            ? number.ToString("0.##", culture)
            : Convert.ToString(value, CultureInfo.InvariantCulture);
        if (!TryNumber(value, out var amount) || !double.IsFinite(amount)) return null;
        return amount.ToString(format switch
        {
            "percent" => "0.##%", "signed" => "0.##;-0.##;0",
            "locale0" => "N0", "locale1" => "N1", "locale2" => "N2", "localePercent" => "P",
            _ => format
        }, format is "locale0" or "locale1" or "locale2" or "localePercent" ? culture : CultureInfo.InvariantCulture);
    }
}
