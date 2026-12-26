namespace Game.Application.Mods;

// A pending structural change must not erase the last usable personal choice.
// No entry means follow the author's current default. "original" is an explicit choice.
public sealed record ThemePreference(string? Selected = null, string? Pending = null, string? RestartAfter = null)
{
    public const string Follow = "default";
    public ThemePreference Confirm() => Pending == null ? this : new(Pending == Follow ? null : Pending);
}

public sealed record ThemePreferences(ThemePreference? Launcher = null,
    IReadOnlyDictionary<string, ThemePreference>? Games = null)
{
    public ThemePreference For(string? game) =>
        (game == null ? Launcher : Games?.GetValueOrDefault(game)) ?? new();

    public ThemePreferences? With(string? game, ThemePreference choice)
    {
        var games = new Dictionary<string, ThemePreference>(Games ?? new Dictionary<string, ThemePreference>(), StringComparer.Ordinal);
        var launcher = Launcher;
        bool clear = choice is { Selected: null, Pending: null };
        if (game == null) launcher = clear ? null : choice;
        else if (clear) games.Remove(game);
        else games[game] = choice;
        return launcher == null && games.Count == 0 ? null : new(launcher, games.Count == 0 ? null : games);
    }
}
