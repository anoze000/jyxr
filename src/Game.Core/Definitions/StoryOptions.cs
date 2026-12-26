using System.Collections.Frozen;

namespace Game.Core.Definitions;

public sealed class StoryOptionCatalog(IEnumerable<string> packages,
    IReadOnlyDictionary<(string Owner, string Result, string Key), string> menus)
{
    public static StoryOptionCatalog Empty { get; } = new([], new Dictionary<(string, string, string), string>());
    private readonly FrozenSet<string> _packages = packages.ToFrozenSet(StringComparer.Ordinal);
    private readonly FrozenDictionary<(string, string, string), string> _menus = menus.ToFrozenDictionary();

    public bool Enabled(string? script) => script != null && _packages.Contains(script.Split('/')[0]);

    // Only authored option lines are parsed. Interpolated labels and menu values are never code.
    public static string? Reference(string source) => source.StartsWith("@option(", StringComparison.Ordinal)
        ? source.EndsWith(')') ? source[8..^1] : string.Empty
        : null;

    public string? MenuButton(string script, string result, string key) =>
        _menus.GetValueOrDefault((script.Split('/')[0], result, key));
}
