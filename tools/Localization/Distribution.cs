using System.Text.Json;
using Game.Application.Mods;
using Game.Content.Loading;

// Same declarations and language reader as the launcher. No installation side effects
// here: the CLI commits a verified staging directory only after this request succeeds.
internal static class Distribution
{
    internal static object Execute(JsonElement request)
    {
        string Field(string name) => request.GetProperty(name).GetString()!;
        string? Optional(string name) => request.TryGetProperty(name, out var field) ? field.GetString() : null;
        var keys = Optional("keys");
        string action = Field("action");
        if (action == "keygen")
        {
            LanguageBundle.GenerateKey(Field("keys"), Field("id"));
            return new { generated = true };
        }
        if (action == "inspect") return Inspect(Field("root"), request);

        var root = ProjectDataRoot.FromPath(Optional("root") ?? Field("dir"));
        var mod = ModRegistry.LoadMod(root, Optional("owner") ?? Field("dir"));
        if (Optional("owner") != null)
            mod = mod with { ModDirectoryPath = Path.GetFullPath(Field("dir")) };
        var input = Input(mod, keys);
        LanguagePack? target = null;
        if (input.TranslationDependency is { } pin)
        {
            if (action == "install")
            {
                var all = new ModRegistry(root).DiscoverMods();
                if (all.Any(m => m.ModId.Equals(mod.ModId, StringComparison.OrdinalIgnoreCase)))
                    throw new InvalidOperationException($"已安装 {mod.ModId}，请先停用并移出旧版。");
                var targets = all.Where(m => m.ModId == pin.Target).ToArray();
                if (targets.Length != 1)
                    throw new InvalidOperationException($"需要唯一的目标包 {pin.Target}@{pin.Version}。");
                target = ReadTarget(targets[0], pin, keys);
            }
            else if (Optional("template") is { } template)
            {
                target = LanguagePackLoader.Read(pin.Target, template);
                if (target.Version != pin.Version)
                    throw new InvalidOperationException("公开模板与依赖版本不一致。");
            }
            else if (Optional("target") is { } location)
                target = ReadTarget(ModRegistry.LoadMod(root, location), pin, keys);
            else throw new InvalidOperationException("独立译包需指定目标包或公开模板。");
        }
        else if (action == "install")
            throw new InvalidOperationException("只可导入独立译包。内容包的 language 目录随内容包发布。");

        var book = LanguagePackLoader.ReadPackage(input, target);
        int stale = book.Entries.Values.Count(e => e.Stale);
        if (action == "publish")
        {
            if (stale != 0) throw new InvalidOperationException($"有 {stale} 条译文过期，请先校对指纹。");
            string format = Field("format");
            if (format is not ("plain" or "packed" or "encrypted"))
                throw new InvalidOperationException("未知发布格式。");
            if (format != "plain")
            {
                var bytes = LanguagePackLoader.Publish(input, target, format == "encrypted" ? Field("keys") : null);
                using var stream = new FileStream(Field("output"), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(bytes);
            }
        }
        else if (action != "install" && action != "validate")
            throw new InvalidOperationException("未知发布操作。");
        return new { id = mod.ModId, version = input.ModVersion, target = book.Target,
            translation = book.IsTranslation, entries = book.Entries.Count, stale, file = book.SourceFile };
    }

    private static LanguagePack ReadTarget(ModContext target, (string Target, string Version) expected, string? keys)
    {
        if (target.ModId != expected.Target || target.Manifest.Version != expected.Version)
            throw new InvalidOperationException($"需要 {expected.Target}@{expected.Version}，当前为 {target.ModId}@{target.Manifest.Version}。");
        return LanguagePackLoader.ReadPackage(Input(target, keys));
    }

    internal static ModContentInput Input(ModContext mod, string? keys)
    {
        foreach (var request in mod.Manifest.Capabilities ?? [])
            if (!request.Optional && request.Id is ModCapabilities.Translation or ModCapabilities.Languages
                or ModCapabilities.MediaIndex or ModCapabilities.ThemeResources or ModCapabilities.Fonts &&
                !ModCapabilities.IsSupportedVersion(request.Id, request.MinVersion))
                throw new InvalidOperationException($"{mod.ModId}: 不支持 {request.Id} {request.MinVersion}，请核对引擎版本。");
        var reading = ModStateDeclaration.ReadingSource(mod.Manifest);
        var media = mod.Manifest.Capabilities?.FirstOrDefault(c => c.Id == ModCapabilities.MediaIndex && !c.Optional);
        return new(mod.ModId, mod.ModDirectoryPath, mod.Manifest.Type == ModType.Game)
        {
            EnableLanguages = reading.Languages,
            EnableMediaIndex = media != null,
            EnableMediaLocales = media != null && Version.Parse(media.MinVersion) >= new Version(1, 1),
            EnableThemeResources = mod.Manifest.Capabilities?.Any(c => c.Id == ModCapabilities.ThemeResources && !c.Optional) == true,
            EnableFonts = mod.Manifest.Capabilities?.Any(c => c.Id == ModCapabilities.Fonts && !c.Optional) == true,
            ThemeDependencies = mod.Manifest.ResolvedDependencies,
            ConditionSource = reading,
            ListingName = mod.Manifest.NameKey is { } name ? (name, mod.Manifest.Name) : null,
            ListingDescription = mod.Manifest.DescriptionKey is { } desc ? (desc, mod.Manifest.Description!) : null,
            ModVersion = mod.Manifest.Version,
            TranslationDependency = ModCapabilities.TranslationDependency(mod.Manifest),
            LanguageKeyDirectory = keys
        };
    }

    private static object Inspect(string path, JsonElement request)
    {
        var root = ProjectDataRoot.FromPath(path);
        var registry = new ModRegistry(root);
        var loadout = new ModLoadoutResolver(registry.DiscoverMods()).Resolve(
            request.GetProperty("primary").GetString()!,
            request.GetProperty("addons").EnumerateArray().Select(x => x.GetString()!).ToArray());
        var inputs = loadout.ModsInLoadOrder.Select(m => Input(m, root.LanguageKeyDirectory) with
        {
            IsOfficialAddon = loadout.PrimaryMod.Manifest.OfficialAddons?.Contains(m.ModId) == true
        }).ToArray();
        var preview = LanguageAvailability.Inspect(inputs);
        var loaded = new JsonContentLoader().LoadModContent(inputs);
        string target = request.GetProperty("target").GetString()!;
        string tag = request.GetProperty("tag").GetString()!;
        var catalog = loaded.Repository.Languages ?? throw new InvalidOperationException("没有可用语言目录。");
        var matches = request.GetProperty("names").EnumerateArray()
            .Select(k => catalog.Resolve(target, k.GetString()!, tag)).ToArray();
        return new { matches, choices = preview.Primary.Choices, coverage = preview.For(tag),
            warnings = loaded.Report.Warnings, stale = preview.StaleCount };
    }
}
