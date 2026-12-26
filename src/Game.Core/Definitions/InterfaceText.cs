using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Game.Core.Definitions;

// A single line of a plain language book. The content loader owns file access, scopes,
// duplicate detection and the additional checks required for author templates.
public static class LanguageLine
{
    private static readonly Regex Key = new(@"\A[a-z][a-z0-9_]*(?:\.[a-z0-9_]+)*\z", RegexOptions.NonBacktracking);
    private static readonly Regex Argument = new(@"\{@([0-9]+)\}", RegexOptions.NonBacktracking);

    public static string? ReadKey(string raw)
    {
        string text = raw.Trim(' ', '\t');
        if (text.Length == 0 || text.StartsWith('#')) return null;
        int colon = text.IndexOf(':');
        if (colon is < 1 or > 128 || !Key.IsMatch(text[..colon]))
            throw new FormatException("需要 1～128 位的点分键和冒号。");
        return text[..colon];
    }

    public static string ReadValue(string raw)
    {
        string value = JsonSerializer.Deserialize<string>(raw[(raw.IndexOf(':') + 1)..])
            ?? throw new FormatException("值必须为双引号字符串。");
        if (string.IsNullOrWhiteSpace(value) || value.Length > 16384 ||
            value.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            throw new FormatException("值为空、超出 16384 或含非法控制字符。");
        return value;
    }

    // Insert values once: text like "{@1}" in an input name must stay literal.
    public static string Format(string line, params object?[] args) =>
        args.Length == 0 ? line : Argument.Replace(line, m =>
            Convert.ToString(args[int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture)],
                CultureInfo.InvariantCulture) ?? "");
}

// Only engine-owned short messages; language files in a MOD cannot replace receipts.
// Keep these immutable across sessions. No current-language singleton.
internal static class InterfaceText
{
    private static readonly Regex Protected = new(@"\{[^{}]+\}|\[[a-zA-Z/][^\]\n]*\]", RegexOptions.NonBacktracking);
    private static readonly Dictionary<string, string> Simplified = Read("zh-Hans");
    private static readonly Dictionary<string, string> Traditional = Read("zh-Hant");

    static InterfaceText()
    {
        static IEnumerable<string> Tokens(string line) =>
            Protected.Matches(line).Select(m => m.Value).Order(StringComparer.Ordinal);
        if (Simplified.Count == 0 || Simplified.Count != Traditional.Count)
            throw new InvalidDataException("游戏内简繁文案键集不一致。");
        foreach (var (key, source) in Simplified)
            if (!Traditional.TryGetValue(key, out var value) || !Tokens(source).SequenceEqual(Tokens(value)))
                throw new InvalidDataException($"游戏内文案 {key} 缺少译文或参数不一致。");
    }

    private static Dictionary<string, string> Read(string language)
    {
        var rows = new Dictionary<string, string>(StringComparer.Ordinal);
        var assembly = typeof(InterfaceText).Assembly;
        foreach (var file in assembly.GetManifestResourceNames().Where(
            n => n.StartsWith($"ui.{language}.", StringComparison.Ordinal)).Order(StringComparer.Ordinal))
        {
            using var reader = new StreamReader(assembly.GetManifestResourceStream(file)!, new UTF8Encoding(false, true));
            while (reader.ReadLine() is { } raw)
                if (LanguageLine.ReadKey(raw) is { } key && !rows.TryAdd(key, LanguageLine.ReadValue(raw)))
                    throw new InvalidDataException($"{file}: 重复键 {key}。");
        }
        return rows;
    }

    public static string Get(bool traditional, string key, object?[] args) =>
        LanguageLine.Format((traditional ? Traditional : Simplified)[key], args);
}
