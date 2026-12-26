namespace Game.Application.Mods;

// Only inspect declarations here. Disabled packages cannot contribute offers,
// artwork, layouts or styles until the user enables them in the mod manager.
public sealed record InactiveThemeProvider(ModContext Package, bool Compatible)
{
    public static IEnumerable<InactiveThemeProvider> Inspect(IReadOnlyList<ModContext> installed,
        ModLoadout active, string clientVersion)
    {
        var enabled = active.AddonMods.Select(m => m.ModId).ToArray();
        var resolver = new ModLoadoutResolver(installed);
        foreach (var mod in installed)
        {
            if (mod.Manifest.Type != ModType.Addon || enabled.Contains(mod.ModId) ||
                mod.Manifest.Capabilities?.Any(c => c is { Optional: false,
                    Id: ModCapabilities.ThemeResources or ModCapabilities.Pages or ModCapabilities.ThemeSelection }) != true)
                continue;
            bool compatible;
            try
            {
                var candidate = resolver.Resolve(active.ModsInLoadOrder[0].ModId, [.. enabled, mod.ModId]);
                candidate.ValidateClientVersion(clientVersion);
                compatible = true;
            }
            catch (Exception e) when (e is InvalidOperationException or ArgumentException or FormatException)
            {
                compatible = false;
            }
            yield return new(mod, compatible);
        }
    }
}
