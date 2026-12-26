using Game.Application.Mods;
using Game.Content.Loading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput MediaPack(string id, string? json = null, params string[] files)
    {
        var folder = CreateSparseAddonDirectory();
        if (json != null) File.WriteAllText(Path.Combine(folder, "data", "media-index.json"), json);
        foreach (var relative in files)
        {
            var file = Path.Combine(folder, "assets", relative);
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, id);
        }
        return new(id, folder, false) { EnableMediaIndex = json != null };
    }

    private static LoadedModContent MediaContent(params ModContentInput[] addons) =>
        new JsonContentLoader().LoadModContent([new("test-base", PrimaryModDirectoryPath, true), .. addons]);

    [Fact]
    public void MediaIndex_SharedKeyChoosesLaterLayerBeforeExtensionAndRestoresBase()
    {
        var a = MediaPack("a", """[{"kind":"texture","key":"head/river","required":true}]""",
            "art/head/river.png", "audio/bell.ogg");
        var b = MediaPack("b", null, "art/head/river.webp", "audio/bell.mp3", "audio/bell.wav");
        var both = MediaContent(a, b).BuildMediaIndex(_ => true);
        var source = both.Resolve(MediaAssetKind.Texture, "head/river");
        Assert.Equal("a", source.DeclaredBy);
        Assert.Equal("b", source.Source!.ModId);
        Assert.Equal("art/head/river.webp", source.Source.AssetPath);
        Assert.Equal("audio/bell.mp3", both.Resolve(MediaAssetKind.Audio, "audio/bell").Source!.AssetPath);
        Assert.Equal("a", both.Resolve(MediaAssetKind.Texture, "head/river.png").Source!.ModId);
        var first = MediaContent(a).BuildMediaIndex(_ => false);
        Assert.Equal("a", first.Resolve(MediaAssetKind.Texture, "head/river").Source!.ModId);
        Assert.Equal("b", both.Resolve(MediaAssetKind.Texture, "head/river").Source!.ModId);
    }

    [Fact]
    public void MediaIndex_BadOverrideTriesLowerLayerBeforeExplicitFallback()
    {
        var a = MediaPack("first", """[{"kind":"audio","key":"audio/bell","fallback":["audio/spare"]}]""",
            "audio/bell.wav");
        var b = MediaPack("second", null, "audio/bell.ogg", "audio/spare.wav");
        var index = MediaContent(a, b).BuildMediaIndex(_ => false, (_, path) => path.EndsWith(".wav", StringComparison.Ordinal));
        var choice = Assert.Single(index.Entries);
        Assert.Equal("first", choice.Source!.ModId);
        Assert.Contains("second/audio/bell.ogg", choice.Diagnostic);
        Assert.Equal(0, choice.Source.Candidate);
    }

    [Fact]
    public void MediaIndex_PreservesFramePositionsDurationAndDirectionWhenImageIsMissing()
    {
        var addon = MediaPack("river", """
            [{"kind":"frames","key":"bird","action":"fly","direction":"left","frames":[
              {"image":"bird/wing","ms":70},{"image":"bird/gap","ms":45,"x":-2,"y":6},
              {"image":"bird/open","fallback":["bird/wing"],"ms":120},{"image":"bird/wing","ms":80}]},
             {"kind":"frames","key":"bird","action":"fly","direction":"right",
              "frames":[{"image":"bird/other","ms":88}]}]
            """, "art/bird/wing.png", "art/bird/other.png");
        var checks = 0;
        var index = MediaContent(addon).BuildMediaIndex(_ => false, (_, _) => { checks++; return true; });
        var frames = index.Frames("bird", "fly", "left");
        Assert.Equal([1, 2, 3, 4], frames.Select(f => f.Frame));
        Assert.Equal([70, 45, 120, 80], frames.Select(f => f.Milliseconds));
        Assert.Equal((-2, 6), (frames[1].AnchorX, frames[1].AnchorY));
        Assert.Null(frames[1].Source);
        Assert.Contains("第 2 帧", frames[1].Diagnostic);
        Assert.Contains("bird/gap", frames[1].Diagnostic);
        Assert.Equal(1, frames[2].Source!.Candidate);
        Assert.Equal(frames[0].Source!.Path, frames[2].Source!.Path);
        Assert.Equal(frames[0].Source, frames[3].Source);
        Assert.Equal(88, Assert.Single(index.Frames("bird", "fly", "right")).Milliseconds);
        Assert.Empty(index.Frames("bird", "idle", "left"));
        Assert.Equal(2, checks);
    }

    [Fact]
    public void MediaIndex_RequiredSequenceFailsWithPositionEvenWhenOtherDirectionsExist()
    {
        var pack = MediaPack("ferry", """
            [{"kind":"frames","key":"boat","action":"sail","direction":"left","required":true,
              "frames":[{"image":"boat/one","ms":100},{"image":"boat/two","ms":80,"fallback":["boat/last"]}]},
             {"kind":"frames","key":"boat","action":"sail","direction":"right",
              "frames":[{"image":"boat/one","ms":20}]}]
            """, "art/boat/one.png");
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack).BuildMediaIndex(_ => false));
        foreach (var part in new[] { "必需", "ferry", "boat/sail/left", "第 2 帧", "boat/two", "boat/last" })
            Assert.Contains(part, error.Message);
    }

    [Theory]
    [InlineData("texture", "head/hero", "art/head/hero.png")]
    [InlineData("video", "video/intro", "video/intro.ogv")]
    [InlineData("audio", "audio/river", "audio/river.wav")]
    [InlineData("combatant", "sailor", "animation/combatant/sailor.res")]
    [InlineData("skill", "sailor", "animation/skill/sailor.tres")]
    public void MediaIndex_ImportedTypedSourcesAndUnreadableRequiredFailure(string kind, string key, string asset)
    {
        var content = MediaContent(MediaPack("ship", $$"""[{"kind":"{{kind}}","key":"{{key}}","required":true}]"""));
        bool Has(string path) => path == "res://assets/" + asset;
        var choice = Assert.Single(content.BuildMediaIndex(Has).Entries);
        Assert.True(choice.Source!.Imported);
        Assert.Null(choice.Source.ModId);
        Assert.Equal(asset, choice.Source.AssetPath);
        Assert.Contains("无法解码", Assert.Throws<ContentLoadException>(
            () => content.BuildMediaIndex(Has, (_, _) => false)).Message);
    }

    [Fact]
    public void MediaIndex_ReplacesWholeSequenceWithoutSplicingOldTailAndKeepsBothOrigins()
    {
        var a = MediaPack("a", """
            [{"kind":"frames","key":"bird","action":"fly","direction":"n",
              "frames":[{"image":"bird/a","ms":30},{"image":"bird/b","ms":31}]}]
            """);
        var b = MediaPack("b", """
            [{"kind":"frames","key":"bird","action":"fly","direction":"n","frames":[{"image":"bird/new","ms":80}]}]
            ""","art/bird/new.png");
        var loaded = MediaContent(a, b);
        var item = Assert.Single(loaded.BuildMediaIndex(_ => false).Frames("bird", "fly", "n"));
        Assert.Equal(80, item.Milliseconds);
        Assert.Equal("b", item.DeclaredBy);
        var warning = Assert.Single(loaded.Report.Warnings);
        Assert.Equal(("a", "b"), (warning.PreviousModId, warning.CurrentModId));
        Assert.Equal(["a", "b"], loaded.Report.History("media", "frames:bird/fly/n").Select(o => o.ModId));
    }

    [Fact]
    public void MediaIndex_SameNameAcrossPurposesDoesNotCrossFallbackChains()
    {
        var input = MediaPack("birds", """
            [{"kind":"skill","key":"raven","fallback":["wing"]},{"kind":"combatant","key":"raven"}]
            """);
        var index = MediaContent(input).BuildMediaIndex(s => s == "res://assets/animation/skill/wing.tres");
        Assert.Null(index.Resolve(MediaAssetKind.Combatant, "raven").Source);
        Assert.Equal(1, index.Resolve(MediaAssetKind.Skill, "raven").Source!.Candidate);
    }

    [Fact]
    public void MediaIndex_ResourceIdsFollowEffectiveValueAfterPatch()
    {
        var a = MediaPack("baseart", """[{"kind":"texture","key":"dock.banner","required":true}]""");
        File.WriteAllText(Path.Combine(a.DataDirectoryPath, "resources.json"),
            """[{"id":"dock.banner","value":"banner/old"}]""");
        var b = MediaPack("holiday", null, "art/banner/festival.png");
        WritePatch(b.ModDirectoryPath, """
            {"format":2,"operations":[{"op":"set","target":{"kind":"resource","id":"dock.banner"},
              "path":["value"],"value":"banner/festival"}]}
            """);
        var loaded = MediaContent(a, b);
        var item = loaded.BuildMediaIndex(_ => false).Resolve(MediaAssetKind.Texture, "dock.banner");
        Assert.Equal("baseart", item.DeclaredBy);
        Assert.Equal("holiday", item.Source!.ModId);
        Assert.Equal("art/banner/festival.png", item.Source.AssetPath);
        Assert.Equal(["baseart", "holiday"], loaded.Report.History("resource", "dock.banner").Select(o => o.ModId));
    }

    [Fact]
    public void MediaIndex_IndependentPermissionAndRequiredContract()
    {
        var a = MediaPack("first", """[{"kind":"texture","key":"head/test","required":true}]""");
        var b = MediaPack("second", """[{"kind":"texture","key":"head/test"}]""");
        Assert.Contains("降级", Assert.Throws<ContentLoadException>(() => MediaContent(a, b)).Message);
        Assert.Contains("media.index", Assert.Throws<ContentLoadException>(
            () => MediaContent(a, b with { EnableMediaIndex = false })).Message);
        var root = CreateTempProjectDataRoot();
        var addon = CreateContext(root, "first", ModType.Addon, saveImpact:SaveImpact.None);
        var game = CreateContext(root, "game", ModType.Game);
        ModLoadout Select(string id) => new(game, [addon with { Manifest = addon.Manifest with
            { Capabilities = [new(id, "1.0")] } }]);
        Assert.True(Select("media.index").Capabilities.Supports("media.index"));
        Assert.Throws<InvalidOperationException>(() => Select("data.constants"));
    }

    [Theory]
    [InlineData("""[{"kind":"texture","key":"missing-id"}]""")]
    [InlineData("""[{"kind":"texture","key":"head/x","key":"head/y"}]""")]
    [InlineData("""[{"kind":"texture","key":"head/x","require":true}]""")]
    [InlineData("""[{"kind":"audio","key":"head/icon"}]""")]
    [InlineData("""[{"kind":"video","key":"video/x.mp4"}]""")]
    [InlineData("""[{"kind":"combatant","key":"../secret"}]""")]
    [InlineData("""[{"kind":"skill","key":"res://other"}]""")]
    [InlineData("""[{"kind":"texture","key":"head/x","fallback":["head/../bad"]}]""")]
    [InlineData("""[{"kind":"audio","key":"audio/x","fallback":["audio/x"]}]""")]
    [InlineData("""[{"kind":"texture","key":"head/x"},{"kind":"texture","key":"head/x"}]""")]
    [InlineData("""[{"kind":"frames","key":"fish","action":"move","direction":"n","frames":[]}]""")]
    [InlineData("""[{"kind":"frames","key":"fish","action":"move","direction":"n","frames":[{"image":"fish/a","ms":0}]}]""")]
    [InlineData("""[{"kind":"frames","key":"fish","action":"move","frames":[{"image":"fish/a","ms":1}]}]""")]
    [InlineData("""[{"kind":"frames","key":"fish","action":"move/slow","direction":"n","frames":[{"image":"fish/a","ms":1}]}]""")]
    public void MediaIndex_MalformedDeclarationsAreNotOptional(string json)
    {
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(MediaPack("invalid", json)));
        Assert.Contains("media-index.json", error.Message);
    }
}
