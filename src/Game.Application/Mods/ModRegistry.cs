using System.Text.Json;
using Game.Core.Serialization;

namespace Game.Application.Mods;

public sealed class ModRegistry
{
    private static readonly HashSet<string> AllowedManifestFields =
    [
        "id",
        "name",
        "nameKey",
        "descriptionKey",
        "version",
        "date",
        "description",
        "author",
        "packs",
        "assemblies",
        "minClientVersion",
        "dependencyVersions",
        "capabilities",
        "states",
        "saves",
        "npcMemories",
        "legendRolls",
        "officialAddons",
        "titleMenu",
        "titleNavigation",
        "titleStyle",
        "type",
        "dependencies",
        "saveImpact",
    ];
    private static readonly string[] RequiredManifestFields =
    [
        "id",
        "name",
        "version",
        "type",
        "dependencies",
        "saveImpact",
    ];

    private readonly ProjectDataRoot _projectDataRoot;

    public ModRegistry(ProjectDataRoot projectDataRoot)
    {
        _projectDataRoot = projectDataRoot;
    }

    public IReadOnlyList<ModContext> DiscoverMods(Action<string>? reportProblem = null, Action<string>? rejectedFolder = null)
    {
        if (!Directory.Exists(_projectDataRoot.ModsDirectoryPath))
        {
            return [];
        }

        var mods = new List<ModContext>();
        foreach (var modDirectoryPath in Directory.EnumerateDirectories(_projectDataRoot.ModsDirectoryPath)
                     .OrderBy(path => path, StringComparer.OrdinalIgnoreCase))
        {
            if (TryLoadMod(modDirectoryPath, out var context, reportProblem))
            {
                mods.Add(context);
            }
            else if (rejectedFolder != null && File.Exists(Path.Combine(modDirectoryPath, ModManifest.FileName)))
                rejectedFolder(Path.GetFileName(modDirectoryPath));
        }

        return mods;
    }

    public ModContext LoadRequired(string modId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        foreach (var context in DiscoverMods())
        {
            if (string.Equals(context.ModId, modId.Trim(), StringComparison.Ordinal))
            {
                return context;
            }
        }

        throw new InvalidOperationException($"Mod '{modId}' was not found under '{_projectDataRoot.ModsDirectoryPath}'.");
    }

    public static ModContext LoadMod(ProjectDataRoot projectDataRoot, string modDirectoryPath)
    {
        var manifestPath = Path.Combine(modDirectoryPath, ModManifest.FileName);
        if (!File.Exists(manifestPath))
        {
            throw new FileNotFoundException($"Mod manifest was not found: {manifestPath}", manifestPath);
        }

        var json = File.ReadAllText(manifestPath);
        ValidateManifestFields(json, manifestPath);
        var manifest = JsonSerializer.Deserialize<ModManifest>(json, GameJson.Default)
            ?? throw new InvalidOperationException($"Unable to deserialize mod manifest: {manifestPath}");
        manifest.Validate();

        var context = new ModContext(projectDataRoot, Path.GetFullPath(modDirectoryPath), manifest);
        if (manifest.Type == ModType.Game && !Directory.Exists(context.DataDirectoryPath))
        {
            throw new DirectoryNotFoundException($"Mod data directory was not found: {context.DataDirectoryPath}");
        }

        ValidatePackFiles(context);
        return context;
    }

    private bool TryLoadMod(string modDirectoryPath, out ModContext context, Action<string>? reportProblem)
    {
        try
        {
            context = LoadMod(_projectDataRoot, modDirectoryPath);
            return true;
        }
        catch (Exception exception)
        {
            if (File.Exists(Path.Combine(modDirectoryPath, ModManifest.FileName)))
                reportProblem?.Invoke($"MOD「{Path.GetFileName(modDirectoryPath)}」：{exception.Message}");
            context = null!;
            return false;
        }
    }

    private static void ValidateManifestFields(string json, string manifestPath)
    {
        using var document = GameJson.ParseDocument(json);
        if (document.RootElement.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidOperationException($"Mod manifest root must be a JSON object: {manifestPath}");
        }

        var manifestFields = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in document.RootElement.EnumerateObject())
        {
            if (!manifestFields.Add(property.Name))
                throw new InvalidOperationException($"重复的 mod.json 字段 {property.Name}：{manifestPath}");
            if (property.Name == "dependencyVersions" &&
                (property.Value.ValueKind != JsonValueKind.Object ||
                 property.Value.EnumerateObject().Any(pair => pair.Value.ValueKind != JsonValueKind.String) ||
                 property.Value.EnumerateObject().GroupBy(pair => pair.Name, StringComparer.Ordinal).Any(g => g.Count() > 1)))
                throw new InvalidOperationException($"dependencyVersions 必须为无重复包名的版本字符串表：{manifestPath}");
            if (property.Name == "titleStyle" &&
                (property.Value.ValueKind != JsonValueKind.Object ||
                 property.Value.EnumerateObject().GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1)))
                throw new InvalidOperationException($"titleStyle 必须为字段不重复的对象：{manifestPath}");
            if (property.Name is "titleNavigation" or "npcMemories" or "saves")
            {
                static bool Unique(JsonElement node) => node.ValueKind switch
                {
                    JsonValueKind.Array => node.EnumerateArray().All(Unique),
                    JsonValueKind.Object => node.EnumerateObject().GroupBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
                        .All(g => g.Count() == 1 && Unique(g.First().Value)),
                    _ => true
                };
                var expected = property.Name == "npcMemories" ? JsonValueKind.Array : JsonValueKind.Object;
                if (property.Value.ValueKind != expected || !Unique(property.Value))
                    throw new InvalidOperationException($"{property.Name} 需要字段无重复的 {expected}：{manifestPath}");
            }
            if (property.Name == "titleMenu")
            {
                if (property.Value.ValueKind != JsonValueKind.Array ||
                    property.Value.EnumerateArray().Any(entry => entry.ValueKind != JsonValueKind.Object ||
                        entry.EnumerateObject().Any(f => f.Name is not ("action" or "label" or "images")) ||
                        entry.EnumerateObject().GroupBy(f => f.Name).Any(g => g.Count() > 1)))
                    throw new InvalidOperationException($"titleMenu 条目字段未知或重复：{manifestPath}");
            }
            if (property.Name == "legendRolls")
            {
                if (property.Value.ValueKind != JsonValueKind.Object ||
                    property.Value.EnumerateObject().GroupBy(r => r.Name, StringComparer.Ordinal).Any(g => g.Count() > 1))
                    throw new InvalidOperationException($"legendRolls 必须是无重复键的对象：{manifestPath}");
                foreach (var rule in property.Value.EnumerateObject())
                    if (rule.Value.ValueKind != JsonValueKind.Object ||
                        rule.Value.EnumerateObject().GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                        throw new InvalidOperationException($"legendRolls.{rule.Name} 无效或重复：{manifestPath}");
            }
            if (property.Name == "states")
            {
                if (property.Value.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException($"字段 states 必须是唯一的数组：{manifestPath}");
                foreach (var item in property.Value.EnumerateArray())
                {
                    if (item.ValueKind != JsonValueKind.Object ||
                        item.EnumerateObject().GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase).Any(g => g.Count() > 1))
                        throw new InvalidOperationException($"states 声明格式错误或字段重复：{manifestPath}");
                }
            }
            if (property.Name == "capabilities")
            {
                if (property.Value.ValueKind != JsonValueKind.Array)
                    throw new InvalidOperationException($"字段 capabilities 必须是唯一的数组：{manifestPath}");
                var index = 0;
                foreach (var request in property.Value.EnumerateArray())
                {
                    if (request.ValueKind != JsonValueKind.Object)
                        throw new InvalidOperationException($"capabilities[{index}] 必须是对象：{manifestPath}");
                    var fields = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var field in request.EnumerateObject())
                    {
                        if (field.Name is not ("id" or "minVersion" or "optional" or "exclusiveGroup") ||
                            !fields.Add(field.Name))
                            throw new InvalidOperationException($"capabilities[{index}].{field.Name} 未知或重复：{manifestPath}");
                    }
                    index++;
                }
            }
            if (!AllowedManifestFields.Contains(property.Name))
            {
                throw new InvalidOperationException(
                    $"Unsupported mod manifest field '{property.Name}' in '{manifestPath}'.");
            }
        }

        foreach (var fieldName in RequiredManifestFields)
        {
            if (!document.RootElement.TryGetProperty(fieldName, out _))
            {
                throw new InvalidOperationException(
                    $"Required mod manifest field '{fieldName}' is missing in '{manifestPath}'.");
            }
        }
    }

    private static void ValidatePackFiles(ModContext context)
    {
        foreach (var packFilePath in context.PackFilePaths)
        {
            if (!File.Exists(packFilePath))
            {
                throw new FileNotFoundException($"Mod PCK file was not found: {packFilePath}", packFilePath);
            }

            var extension = Path.GetExtension(packFilePath);
            if (!string.Equals(extension, ".pck", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException($"Mod pack must be a .pck file: {packFilePath}");
            }
        }
    }
}
