namespace Game.Content.Loading;

public sealed class ExternalMediaCatalog
{
    private readonly List<(string ModId, Dictionary<string, string> Files)> _layers = [];

    public ExternalMediaCatalog(IEnumerable<string> modDirectoriesInLoadOrder)
        : this(modDirectoriesInLoadOrder.Select(dir => (Path.GetFileName(Path.TrimEndingDirectorySeparator(dir)), dir))) { }

    internal ExternalMediaCatalog(IEnumerable<(string ModId, string Directory)> mods)
    {
        var directories = new[]
        {
            (Name: "art", Extensions: MediaReferenceResolver.RasterTextureExtensions),
            (Name: "audio", Extensions: MediaReferenceResolver.AudioExtensions),
        };
        foreach (var (modId, modDirectory) in mods)
        {
            var files = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var (name, extensions) in directories)
            {
                var directory = Path.Combine(modDirectory, "assets", name);
                if (!Directory.Exists(directory))
                {
                    continue;
                }

                var options = new EnumerationOptions
                {
                    RecurseSubdirectories = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    IgnoreInaccessible = false,
                };
                foreach (var file in Directory.EnumerateFiles(directory, "*", options))
                {
                    if (extensions.Contains(Path.GetExtension(file), StringComparer.OrdinalIgnoreCase))
                    {
                        var relativePath = Path.GetRelativePath(directory, file).Replace('\\', '/');
                        files.Add($"{name}/{relativePath}", Path.GetFullPath(file));
                    }
                }
            }

            _layers.Add((modId, files));
        }
    }

    public string? Resolve(IReadOnlyList<string> candidateAssetPaths) =>
        Find(candidateAssetPaths).Select(match => match.Path).FirstOrDefault();

    internal IEnumerable<(string ModId, string AssetPath, string Path)> Find(IReadOnlyList<string> candidates, string? onlyMod = null)
    {
        for (var index = _layers.Count - 1; index >= 0; index--)
        {
            var layer = _layers[index];
            if (onlyMod != null && layer.ModId != onlyMod) continue;
            foreach (var candidate in candidates)
                if (layer.Files.TryGetValue(candidate, out var path))
                    yield return (layer.ModId, candidate, path);
        }
    }
}
