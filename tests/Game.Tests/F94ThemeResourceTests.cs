using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string PaperIndex94 = """[{"kind":"texture","key":"ui/paper"}]""";
    private const string Paper94 = """
        "paper":{"kind":"image","key":"ui/paper"}
        """;

    private static ModContentInput Theme94(ModContentInput input, string slots)
    {
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "ui-themes.json"),
            """[{"id":"ink","kind":"advanced","version":"1.0","resources":{""" + slots + "}}]");
        return input with { EnableThemeResources = true, ModVersion = "1" };
    }

    [Fact]
    public void C06_OnlyEnabledLayersParticipateAndSlotHistoryFollowsTheLoadout()
    {
        var game = Theme94(new("test-base", CreateTestPrimaryModDirectory(), true),
            Paper94 + ""","stamp":{"kind":"icon","key":"ui/paper"}""") with { EnableMediaIndex = true };
        File.WriteAllText(Path.Combine(game.DataDirectoryPath, "media-index.json"), PaperIndex94);
        var dlc = Theme94(MediaPack("jade", """[{"kind":"texture","key":"ui/jade"}]""", "art/ui/jade.png"),
            """
            "paper":{"kind":"image","key":"ui/jade"}
            """) with { IsOfficialAddon = true, ThemeDependencies = ["test-base"], ModVersion = "1.4" };
        var mod = Theme94(MediaPack("silk", """[{"kind":"texture","key":"ui/silk"}]""", "art/ui/silk.png"),
            """
            "paper":{"kind":"image","key":"ui/silk"}
            """) with { ThemeDependencies = ["test-base"] };
        var supplier = MediaPack("paper-mill", null, "art/ui/silk.webp");
        LoadedModContent Load(params ModContentInput[] layers) =>
            new JsonContentLoader().LoadModContent([game, .. layers]);

        var full = Load(dlc, mod, supplier);
        ThemeResourceCatalog themes = full.Themes;
        Assert.Equal("ink", Assert.Single(themes.Ids));
        Assert.Equal(["test-base", "jade", "silk"], themes.Sources.Select(s => s.Owner));
        Assert.Equal(["game", "dlc", "mod"], themes.Sources.Select(s => s.Origin));
        Assert.All(themes.Sources, s => Assert.Equal("ink", s.Id));
        var middle = themes.Sources.Single(s => s.Owner == "jade");
        Assert.Equal("test-base", Assert.Single(middle.Dependencies));
        Assert.Equal("1.4", middle.Version);
        Assert.Equal(["test-base", "jade", "silk"], themes.History("ink", "paper").Select(r => r.Owner));
        Assert.Equal(["test-base", "jade", "silk"], full.Report.History("theme", "ink:paper").Select(r => r.ModId));
        Assert.Equal("test-base", themes.Find("ink", "stamp")!.Owner);
        var index = full.BuildMediaIndex(_ => false);
        var winner = index.Themes.Find("ink", "paper")!;
        Assert.Equal("silk", winner.Owner);
        var hit = index.Resolve(MediaAssetKind.Texture, winner.Key);
        Assert.Equal("silk", hit.DeclaredBy);
        Assert.Equal("paper-mill", hit.Source!.ModId);

        var reversed = Load(mod, dlc).BuildMediaIndex(_ => false);
        Assert.Equal("jade", reversed.Themes.Find("ink", "paper")!.Owner);
        Assert.Equal("jade", reversed.Resolve(MediaAssetKind.Texture, "ui/jade").Source!.ModId);
        var alone = Load().Themes;
        Assert.Equal("test-base", Assert.Single(alone.Sources).Owner);
        Assert.Equal("test-base", Assert.Single(alone.History("ink", "paper")).Owner);
        Assert.Equal("silk", index.Themes.Find("ink", "paper")!.Owner);
        Assert.Empty(MediaContent().Themes.Ids);
    }

    [Fact]
    public void C06_PublicImageNeedsTheMatchingGamePublicationAndAnExplicitOptIn()
    {
        var art = Theme94(MediaPack("linen", PaperIndex94, "art/ui/paper.png"), """
            "paper":{"kind":"image","key":"ui/paper","required":true,"expose":true}
            """);
        var hidden = Theme94(MediaPack("private"), """
            "paper":{"kind":"image","key":"ui/paper","required":true}
            """);
        var only = MediaContent(art).BuildMediaIndex(_ => false);
        var covered = MediaContent(art, hidden).BuildMediaIndex(_ => false);
        var removed = MediaContent().BuildMediaIndex(_ => false);
        var bytes = """
            {"kind":"simple","version":"1.0","scope":"game","id":"silk",
             "styles":{"title.start":{"normal":{"texture":"theme:ink:paper"}}}}
            """u8.ToArray();
        var imported = new SimpleThemeImporter(ThemeScope.Game, only).Import(bytes, "silk.json");
        Assert.True(imported.TryGet("title.start", "normal", "texture", out var alias));
        Assert.Equal("linen", only.Themes.PublicTextures[alias.GetString()!].Owner);
        foreach (var inactive in new MediaIndex?[] { covered, removed, null })
            Assert.Throws<InvalidDataException>(() => new SimpleThemeImporter(ThemeScope.Game, inactive)
                .Import(bytes, "silk.json"));
        var library = System.Text.Encoding.UTF8.GetBytes("""
            {"kind":"simple","version":"1.0","scope":"launcher","id":"silk",
             "styles":{"launcher.seal":{"normal":{"texture":"theme:ink:paper"}}}}
            """);
        Assert.Throws<InvalidDataException>(() => new SimpleThemeImporter(ThemeScope.Launcher, only)
            .Import(library, "library.json"));
    }

    [Fact]
    public void C06_F50_RequiresCompatibleEnabledDependenciesWithoutGameplayPrivileges()
    {
        var root = CreateTempProjectDataRoot();
        var main = CreateContext(root, "game", ModType.Game);
        var art = CreateContext(root, "art", ModType.Addon, ["game"], SaveImpact.None);
        var skin = CreateContext(root, "skin", ModType.Addon, ["art"], SaveImpact.None);
        ModContext Request(string version) => skin with
        {
            Manifest = skin.Manifest with { Capabilities = [new(ModCapabilities.ThemeResources, version)] }
        };
        var good = Request("1.0");
        var catalog = new ModLoadoutResolver([main, art, good]);
        Assert.False(catalog.Resolve("game", []).Capabilities.Supports(ModCapabilities.ThemeResources));
        var active = catalog.Resolve("game", ["skin"]);
        Assert.Equal(["art", "skin"], active.AddonMods.Select(m => m.ModId));
        Assert.True(active.Capabilities.Supports("ui.theme-resources", "1.0"));
        Assert.False(active.Capabilities.Supports("ui.theme-code"));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(main, [good]));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(main, [art, Request("2.0")]));
        var pinned = good with { Manifest = good.Manifest with
            { DependencyVersions = new Dictionary<string, string> { ["art"] = "2" } } };
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(main, [art, pinned]));
        Assert.Equal("skin", active.AddonMods.Last().ModId);
    }

    [Fact]
    public void C06_NoBorrowedCapabilityOrDuplicateThemeInOnePack()
    {
        var a = Theme94(MediaPack("base-art", PaperIndex94), Paper94);
        var b = Theme94(MediaPack("untrusted"), Paper94);
        var denied = Assert.Throws<ContentLoadException>(() => MediaContent(a, b with { EnableThemeResources = false }));
        Assert.Contains("ui.theme-resources", denied.Message);
        var path = Path.Combine(a.DataDirectoryPath, "ui-themes.json");
        var row = File.ReadAllText(path)[1..^1];
        File.WriteAllText(path, "[" + row + "," + row + "]");
        Assert.Throws<ContentLoadException>(() => MediaContent(a));
    }

    [Theory]
    [InlineData("icon", true)]
    [InlineData("image", false)]
    public void C06_OverlaysCannotChangeKindOrWeakenARequiredSlot(string kind, bool required)
    {
        var first = Theme94(MediaPack("base-art", PaperIndex94, "art/ui/paper.png"),
            """
            "paper":{"kind":"image","key":"ui/paper","required":true}
            """);
        var next = Theme94(MediaPack("overlay"),
            $"\"paper\":{{\"kind\":\"{kind}\",\"key\":\"ui/paper\",\"required\":{(required ? "true" : "false")}}}");
        Assert.Throws<ContentLoadException>(() => MediaContent(first, next));
        Assert.True(MediaContent(first).Themes.Find("ink", "paper")!.Required);
    }

    [Theory]
    [InlineData("version", "1.0", "2.0")]
    [InlineData("kind", "advanced", "simple")]
    [InlineData("id", "ink", "../ink")]
    public void C06_RejectsIncompatibleDocuments(string field, string oldValue, string replacement)
    {
        var pack = Theme94(MediaPack("invalid", PaperIndex94), Paper94);
        var path = Path.Combine(pack.DataDirectoryPath, "ui-themes.json");
        string json = File.ReadAllText(path);
        File.WriteAllText(path, json.Replace($"\"{field}\":\"{oldValue}\"", $"\"{field}\":\"{replacement}\""));
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("ui-themes.json", error.Message);
    }

    [Fact]
    public void C07_MixedMediaUsesExistingLocaleFallbackAndFrameTiming()
    {
        var pack = Theme94(MediaPack("jade", """
            [{"kind":"texture","key":"ui/paper"},
             {"kind":"texture","key":"ui/label","fallback":["ui/paper"],
              "locales":{"zh-Hant":"ui/sign","zh-Hant-TW":"ui/missing"}},
             {"kind":"frames","key":"spark","action":"glow","direction":"n","frames":[
                {"image":"ui/paper","ms":40},{"image":"ui/sign","ms":75}]},
             {"kind":"audio","key":"audio/bell"}]
            """, "art/ui/paper.png", "art/ui/sign.png", "audio/bell.wav"), """
            "paper":{"kind":"image","key":"ui/paper","required":true},
            "frame":{"kind":"ninePatch","key":"ui/paper","borders":[3,4,3,4]},
            "tile":{"kind":"tile","key":"ui/paper"},
            "icon":{"kind":"icon","key":"ui/paper"},
            "label":{"kind":"image","key":"ui/label","containsText":true},
            "anim":{"kind":"animation","key":"spark","action":"glow","direction":"n","loop":true},
            "bell":{"kind":"sound","key":"audio/bell"}
            """) with { EnableMediaLocales = true };
        var index = MediaContent(pack).BuildMediaIndex(_ => false);
        var themes = index.Themes;
        Assert.True(themes.Find("ink", "paper")!.Required);
        Assert.Equal("ninePatch", themes.Find("ink", "frame")!.Kind);
        Assert.Equal("tile", themes.Find("ink", "tile")!.Kind);
        Assert.Equal("icon", themes.Find("ink", "icon")!.Kind);
        Assert.False(themes.Find("ink", "icon")!.ContainsText);
        var label = themes.Find("ink", "label")!;
        Assert.True(label.ContainsText);
        var traditional = index.Resolve(MediaAssetKind.Texture, label.Key, "zh-Hant-TW");
        Assert.Equal("zh-Hant", traditional.Locale);
        Assert.Equal("art/ui/sign.png", traditional.Source!.AssetPath);
        var original = index.Resolve(MediaAssetKind.Texture, label.Key, "zh-Hans");
        Assert.Null(original.Locale);
        Assert.Equal(1, original.Source!.Candidate);
        Assert.Equal("art/ui/paper.png", original.Source.AssetPath);
        var animation = themes.Find("ink", "anim")!;
        Assert.True(animation.Loop);
        Assert.Equal([40, 75], index.Frames(animation.Key, "glow", "n").Select(r => r.Milliseconds));
        var bell = themes.Find("ink", "bell")!;
        Assert.Equal("audio/bell.wav", index.Resolve(MediaAssetKind.Audio, bell.Key).Source!.AssetPath);
    }

    [Theory]
    [InlineData("""{"kind":"image","key":"ui/other"}""")]
    [InlineData("""{"kind":"image","key":"audio/bell"}""")]
    [InlineData("""{"kind":"sound","key":"ui/paper"}""")]
    [InlineData("""{"kind":"image","key":"ui/paper","script":"custom.cs"}""")]
    [InlineData("""{"kind":"image","key":"ui/paper","expose":true}""")]
    [InlineData("""{"kind":"image","key":"ui/paper","required":true,"containsText":true,"expose":true}""")]
    [InlineData("""{"kind":"tile","key":"ui/paper","required":true,"expose":true}""")]
    [InlineData("""{"kind":"image","key":"ui/paper","key":"ui/paper"}""")]
    [InlineData("""{"kind":"image","key":"ui/paper","borders":[1,2,3,4]}""")]
    [InlineData("""{"kind":"ninePatch","key":"ui/paper"}""")]
    [InlineData("""{"kind":"ninePatch","key":"ui/paper","borders":[1,2,3]}""")]
    [InlineData("""{"kind":"ninePatch","key":"ui/paper","borders":[1,2,-1,4]}""")]
    [InlineData("""{"kind":"animation","key":"spark","action":"glow","direction":"s"}""")]
    [InlineData("""{"kind":"animation","key":"spark","action":"glow"}""")]
    [InlineData("""{"kind":"unknown","key":"ui/paper"}""")]
    public void C07_RejectsInvalidOrUndeclaredBindingsEvenWhenTheFileExists(string definition)
    {
        var pack = Theme94(MediaPack("broken", """
            [{"kind":"texture","key":"ui/paper"},{"kind":"audio","key":"audio/bell"},
             {"kind":"frames","key":"spark","action":"glow","direction":"n",
              "frames":[{"image":"ui/paper","ms":40}]}]
            """, "art/ui/paper.png", "art/ui/other.png", "audio/bell.wav"), "\"mark\":" + definition);
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("ui-themes.json", error.Message);
    }

    [Fact]
    public void C07_OptionalMissWarnsButLocalizedOnlyHitDoesNotMeetRequiredDefault()
    {
        var pack = Theme94(MediaPack("jade", """
            [{"kind":"texture","key":"ui/paper","locales":{"zh-Hant":"ui/translated"}}]
            """, "art/ui/translated.png"), Paper94) with { EnableMediaLocales = true };
        var index = MediaContent(pack).BuildMediaIndex(_ => false);
        var label = index.Themes.Find("ink", "paper")!;
        Assert.False(label.Required);
        var miss = index.Resolve(MediaAssetKind.Texture, label.Key);
        Assert.Null(miss.Source);
        Assert.Contains("ui/paper", miss.Diagnostic);
        Assert.NotNull(index.Resolve(MediaAssetKind.Texture, label.Key, "zh-Hant").Source);

        var required = Theme94(pack, """
            "paper":{"kind":"image","key":"ui/paper","required":true}
            """);
        Assert.Throws<ContentLoadException>(() => MediaContent(required).BuildMediaIndex(_ => false));
    }

    [Fact]
    public void C08_SamePathRebuildRechecksFailedCandidateAndRetiresOnlyItsLayer()
    {
        var lower = Theme94(MediaPack("linen", PaperIndex94, "art/ui/paper.png"), Paper94);
        var upper = Theme94(MediaPack("silk", null, "art/ui/paper.png"), """
            "paper":{"kind":"image","key":"ui/paper","required":true}
            """) with { ThemeDependencies = ["linen"] };
        var upperPath = Path.Combine(upper.ModDirectoryPath, "assets", "art", "ui", "paper.png");
        var candidate = MediaContent(lower, upper);
        MediaIndex Rebuild() => candidate.BuildMediaIndex(_ => false, (_, path) => File.ReadAllText(path) != "bad");
        MediaSelection Select(MediaIndex index) => index.Resolve(MediaAssetKind.Texture,
            index.Themes.Find("ink", "paper")!.Key);
        var original = Rebuild();
        Assert.Equal("silk", Select(original).Source!.ModId);
        File.WriteAllText(upperPath, "bad");
        var fallback = Rebuild();
        Assert.Equal("silk", fallback.Themes.Find("ink", "paper")!.Owner);
        Assert.Equal("linen", Select(fallback).Source!.ModId);
        Assert.Contains("silk/art/ui/paper.png", Select(fallback).Diagnostic);
        File.WriteAllText(upperPath, "new");
        var repaired = Rebuild();
        Assert.Equal("silk", Select(repaired).Source!.ModId);
        Assert.Null(Select(repaired).Diagnostic);
        var disabled = MediaContent(lower).BuildMediaIndex(_ => false);
        Assert.Equal("linen", disabled.Themes.Find("ink", "paper")!.Owner);
        Assert.Equal("linen", Select(disabled).Source!.ModId);
        Assert.Equal("silk", Select(repaired).Source!.ModId);
        Assert.Equal("linen", Select(fallback).Source!.ModId);
    }

    [Theory]
    [InlineData("sound")]
    [InlineData("animation")]
    public void C08_RequiredSlotFailureLeavesPublishedIndexUsable(string kind)
    {
        var pack = Theme94(MediaPack("linen", PaperIndex94, "art/ui/paper.png"), Paper94);
        var previous = MediaContent(pack).BuildMediaIndex(_ => false);
        var broken = Theme94(MediaPack("broken", """
            [{"kind":"audio","key":"audio/chime"},{"kind":"frames","key":"spark","action":"glow","direction":"n",
             "frames":[{"image":"ui/paper","ms":40},{"image":"ui/missing","ms":75}]}]
            """), kind == "sound" ? """
            "alert":{"kind":"sound","key":"audio/chime","required":true}
            """ : """
            "alert":{"kind":"animation","key":"spark","action":"glow","direction":"n","required":true}
            """);
        var badCandidate = MediaContent(pack, broken);
        Assert.Throws<ContentLoadException>(() => badCandidate.BuildMediaIndex(_ => false));
        Assert.Null(previous.Themes.Find("ink", "alert"));
        Assert.Equal("linen", previous.Themes.Find("ink", "paper")!.Owner);
        Assert.Equal("linen", previous.Resolve(MediaAssetKind.Texture, "ui/paper").Source!.ModId);
    }

    [Fact]
    public void C08_MountedTextureOnlyBecomesAvailableAfterRestartWithTheNewPack()
    {
        var skin = Theme94(MediaPack("ink", PaperIndex94), """
            "paper":{"kind":"image","key":"ui/paper","required":true}
            """);
        var candidate = MediaContent(skin);
        var file = Path.Combine(skin.ModDirectoryPath, "skin.pck");
        File.WriteAllText(file, "sample");
        var running = new ResourcePackMount();
        running.Seal();
        var mounted = false;
        bool Mount(string path) => mounted = path == file;
        MediaIndex Publish() => candidate.BuildMediaIndex(path => mounted && path == "res://assets/art/ui/paper.png");
        Assert.Contains("重启", Assert.Throws<InvalidOperationException>(
            () => running.Ensure([("ink", file)], Mount)).Message);
        Assert.False(mounted);
        Assert.Throws<ContentLoadException>(Publish);
        var restarted = new ResourcePackMount();
        restarted.Ensure([("ink", file)], Mount);
        restarted.Seal();
        var selected = Publish();
        Assert.Equal("ink", selected.Themes.Find("ink", "paper")!.Owner);
        var source = selected.Resolve(MediaAssetKind.Texture, "ui/paper").Source!;
        Assert.True(source.Imported);
        Assert.Null(source.ModId);
        Assert.Equal("res://assets/art/ui/paper.png", source.Path);
        Assert.Throws<InvalidOperationException>(() => restarted.Ensure([], Mount));
    }
}
