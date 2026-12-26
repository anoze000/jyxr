using Game.Content.Loading;

namespace Game.Content.Themes;

public sealed record ThemeDecision(ThemeOffer Effective, string? Rejected = null);

/// <summary>One immutable environment at a time. Reassemble when the loadout changes.</summary>
public sealed class ThemeChoices
{
    private readonly Dictionary<string, ThemeOffer> _offers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _issues = new(StringComparer.Ordinal);
    private readonly SimpleThemeImporter _reader;
    public ThemePolicy Policy { get; }
    public ThemeScope Scope { get; }
    public MediaIndex? Media { get; }
    public IReadOnlyCollection<ThemeOffer> Available => _offers.Values;
    public IReadOnlyDictionary<string, string> Issues => _issues;

    internal ThemeChoices(ThemePolicy policy, ThemeScope scope, MediaIndex? media)
    {
        Policy = policy;
        Scope = scope;
        Media = media;
        _reader = new(scope, media);
        Add(new(ThemePolicy.Original, null));
    }

    public static ThemeChoices Launcher(string directory)
    {
        var result = new ThemeChoices(ThemePolicy.Free, ThemeScope.Launcher, null);
        result.AddLocal(directory);
        return result;
    }

    internal void Add(ThemeOffer item)
    {
        if (item.Layout != null)
        {
            string style = $"simple:{item.Owner}:{item.Layout}";
            if (_issues.TryGetValue(style, out var issue)) { _issues[item.Key] = issue; return; }
            if (_offers.TryGetValue(style, out var pair)) item = item with { Style = pair.Style };
        }
        _offers.Add(item.Key, item);
    }

    internal void AddSimple(string key, string? owner, Func<SimpleThemeImporter, SimpleTheme> read)
    {
        try
        {
            var theme = read(_reader);
            if (owner == null && key != $"local:{theme.Id}") throw new InvalidDataException("文件名和主题 ID 不一致。");
            Add(new(key, owner, theme));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            _issues[key] = ex.Message;
        }
    }

    internal void AddLocal(string directory)
    {
        if (!Directory.Exists(directory)) return;
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory, "*.json",
                new EnumerationOptions { AttributesToSkip = FileAttributes.ReparsePoint, RecurseSubdirectories = false }))
            {
                var id = Path.GetFileNameWithoutExtension(file);
                if (!ThemeLibrary.IsFileId(id)) { _issues[file] = "文件名需要有效主题 ID。"; continue; }
                if (_offers.ContainsKey("local:" + id) || _issues.ContainsKey("local:" + id))
                {
                    _offers.Remove("local:" + id);
                    _issues["local:" + id] = "本地主题 ID 重复。";
                    continue;
                }
                AddSimple("local:" + id, null, r => r.ImportFile(file));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { _issues[directory] = ex.Message; }
    }

    public bool CanSelect(string key) => Policy.Permits(key) && _offers.ContainsKey(key);

    public ThemeOffer? Find(string key) => _offers.GetValueOrDefault(key);

    public MediaSource? Preview(string key, string? locale = null)
    {
        if (Media == null || Find(key)?.Layout is not { } theme ||
            Media.Themes.Find(theme, "preview") is not { Kind: "image" } slot) return null;
        return Media.Resolve(MediaAssetKind.Texture, slot.Key, locale).Source;
    }

    // Reading an old preference may fall back; a new explicit request must never silently do so.
    public ThemeOffer Require(string key) => CanSelect(key) ? _offers[key] : throw new ThemeUnavailableException(key);

    public ThemeDecision Resolve(string? personal)
    {
        if (personal != null && CanSelect(personal)) return new(_offers[personal]);
        if (CanSelect(Policy.Default)) return new(_offers[Policy.Default], personal);
        var key = Policy.Mode switch
        {
            ThemeMode.Free => ThemePolicy.Original,
            ThemeMode.Limited => Policy.Allowed.FirstOrDefault(CanSelect),
            _ => null
        };
        if (key == null) throw new ThemeUnavailableException(Policy.Default);
        return new(_offers[key], personal ?? Policy.Default);
    }
}
