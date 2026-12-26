namespace Game.Application.Mods;

// The same order check applies to the launcher and to callers that supply a ready-made loadout.
internal sealed class ModDependencies
{
    private readonly Dictionary<string, List<string>> _consumers = new(StringComparer.Ordinal);
    private readonly ModContext _primary;

    internal ModDependencies(IReadOnlyList<ModContext> ordered)
    {
        _primary = ordered[0];
        var loaded = new Dictionary<string, ModContext>(StringComparer.Ordinal);
        foreach (var mod in ordered)
        {
            var manifest = mod.Manifest;
            manifest.ValidateDependencies();
            if (loaded.ContainsKey(mod.ModId))
                throw new InvalidOperationException($"Mod id '{mod.ModId}' is duplicated in loadout.");
            foreach (var id in manifest.ResolvedDependencies)
            {
                if (!loaded.ContainsKey(id))
                    throw new InvalidOperationException(
                        $"主包「{_primary.ModId}」：{mod.ModId}.dependencies 要求先装配「{id}」。");
                if (ModCapabilities.TranslationDependency(loaded[id].Manifest) != null)
                    throw ModDiagnostic.Attach(new InvalidOperationException($"{mod.ModId} 不能依赖独立译包「{id}」。"), "translation_link", mod.ModId, id);
                if (!_consumers.TryGetValue(id, out var parents))
                    _consumers.Add(id, parents = []);
                parents.Add(mod.ModId);
            }
            loaded.Add(mod.ModId, mod);
        }

        foreach (var mod in ordered)
        {
            if (mod.Manifest.DependencyVersions is not { } pins) continue;
            foreach (var (id, expected) in pins)
            {
                var actual = loaded[id].Manifest.Version;
                if (!string.Equals(actual, expected, StringComparison.Ordinal))
                    throw ModDiagnostic.Attach(new InvalidOperationException(
                        $"{Describe(mod)} dependencyVersions.{id} 要求版本「{expected}」，实际「{actual}」。"), "pin", mod.ModId, id, expected, actual);
            }
        }
    }

    // Show a witness for every incoming edge, without expanding exponentially many diamond paths.
    internal string Describe(ModContext mod)
    {
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var pending = new Queue<(string Id, string Path)>();
        pending.Enqueue((mod.ModId, mod.ModId));
        while (pending.TryDequeue(out var next))
        {
            if (!seen.Add(next.Id) || !_consumers.TryGetValue(next.Id, out var parents))
            {
                paths.Add(next.Path);
                continue;
            }
            foreach (var parent in parents)
                pending.Enqueue((parent, parent + " → " + next.Path));
        }
        return $"主包「{_primary.ModId}」；依赖链：{string.Join("；", paths)}；MOD「{mod.ModId}」版本 {mod.Manifest.Version}";
    }
}
