using System.Text.RegularExpressions;

namespace Game.Core.Definitions;

// Shared by the content loader and launcher preferences. No runtime culture changes.
public static class LanguageTag
{
    // Language, optional script and optional region. Do not drop a region here:
    // exact selection and fallback are separate operations.
    public static string Normalize(string language)
    {
        if (string.IsNullOrEmpty(language) || language.Length > 35 ||
            !language.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'))
            throw new FormatException($"语言标识无效：{language}。");
        string tag = language.ToLowerInvariant().Replace('_', '-') switch
        {
            "simple-chinese" or "simplified-chinese" => "zh-hans",
            "traditional-chinese" => "zh-hant",
            "english" => "en",
            "japanese" => "ja",
            var t => t,
        };
        var parts = Regex.Match(tag, @"\A([a-z]{2,3})(?:-([a-z]{4}))?(?:-([a-z]{2}|[0-9]{3}))?\z");
        if (!parts.Success) throw new FormatException($"语言标识无效：{language}。");
        string result = parts.Groups[1].Value;
        if (parts.Groups[2].Value is { Length: > 0 } script)
            result += "-" + char.ToUpperInvariant(script[0]) + script[1..];
        if (parts.Groups[3].Value is { Length: > 0 } region)
            result += "-" + region.ToUpperInvariant();
        return result;
    }

    public static string? TryNormalize(string? language)
    {
        if (string.IsNullOrEmpty(language)) return null;
        try { return Normalize(language); }
        catch (FormatException) { return null; }
    }

    public static string Parent(string tag)
    {
        int split = tag.LastIndexOf('-');
        return split > 0 ? tag[..split] : "";
    }
}

// Display bindings carry the identity of the final content location, never a line number.
public sealed record LanguageSlot(string Kind, string? Id, string Path = "");

public enum LanguageValueSource { Translation, Package, Inline, Default, Original, Unavailable }

public sealed record LanguageAttempt(string Provider, string? Version, string Language,
    LanguageValueSource Source, string? File, int? Line, string Reason, int? LoadOrder = null);

public sealed record LanguageResolution(string Target, string Key, string? Value,
    LanguageAttempt? Selected, IReadOnlyList<LanguageAttempt> Trace);

public interface ILanguageCatalog
{
    // Original belongs to the currently effective slot. Null requests the package default
    // as the source. A consumer can reject a whole candidate (length, glyphs, etc.).
    LanguageResolution Resolve(string target, string key, string language, string? original = null,
        IReadOnlyDictionary<string, string>? inline = null, LanguageSlot? slot = null,
        Func<string, bool>? accepts = null);
}
