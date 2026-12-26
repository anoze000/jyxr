using Game.Application.Mods;
using Game.Content.Loading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Fact]
    public void Publication_LocalPreviewCannotPromoteShadowedPortraitOrAlterGlobalWinner()
    {
        var index = MediaContent(MediaPack("day", null, "art/head/boat.png"),
            MediaPack("night", null, "art/head/boat.jpg")).BuildMediaIndex(_ => false);
        var local = index.PreviewTextures("day", ["head/boat", "head/boat"]);
        Assert.Equal("day", local.Lookup(index, "head/boat")!.ModId);
        Assert.False(local.CanApply(index, "head/boat"));
        Assert.Equal("night", index.Resolve(MediaAssetKind.Texture, "head/boat").Source!.ModId);
        Assert.True(index.PreviewTextures("night", ["head/boat"]).CanApply(index, "head/boat"));
        Assert.Empty(index.Entries);
    }

    [Theory]
    [InlineData("day", "head/other")]
    [InlineData("day", "head/fallback")]
    [InlineData("day", "head/unlisted")]
    [InlineData("day", "head/mounted")]
    [InlineData("other", "head/local")]
    [InlineData("day", "head/../local")]
    [InlineData("day", "head/local.jpg")]
    public void Publication_PreviewOnlyReadsExplicitKeysInTheSelectedLayer(string mod, string key)
    {
        var index = MediaContent(MediaPack("day",
            """[{"kind":"texture","key":"head/fallback","fallback":["head/local"]}]""",
            "art/head/local.png", "art/head/unlisted.png"), MediaPack("night", null, "art/head/other.png"))
            .BuildMediaIndex(path => path.EndsWith("head/mounted.png", StringComparison.Ordinal));
        var local = index.PreviewTextures(mod,
            ["head/local", "head/fallback", "head/other", "head/mounted", "head/../local", "head/local.jpg"]);
        Assert.Null(local.Lookup(index, key));
        Assert.False(local.CanApply(index, key));
        Assert.True(index.Resolve(MediaAssetKind.Texture, "head/mounted").Source!.Imported);
        Assert.Equal(1, index.Resolve(MediaAssetKind.Texture, "head/fallback").Source!.Candidate);
    }

    [Fact]
    public void Publication_RebuildingSameLayerInvalidatesOldRegistration()
    {
        var content = MediaContent(MediaPack("a", null, "art/head/hero.png"));
        var original = content.BuildMediaIndex(_ => false);
        var preview = original.PreviewTextures("a", ["head/hero"]);
        var next = content.BuildMediaIndex(_ => false);
        Assert.True(preview.CanApply(original, "head/hero"));
        Assert.Null(preview.Lookup(next, "head/hero"));
        Assert.False(preview.CanApply(next, "head/hero"));
        Assert.True(next.PreviewTextures("a", ["head/hero"]).CanApply(next, "head/hero"));
    }

    [Theory]
    [InlineData("change")]
    [InlineData("remove")]
    [InlineData("reorder")]
    [InlineData("origin")]
    public void Publication_PacksAreMountedOnceAndChangeRequiresRestart(string change)
    {
        var folder = CreateSparseAddonDirectory();
        var a = Path.Combine(folder, "a.pck");
        var b = Path.Combine(folder, "b.pck");
        File.WriteAllText(a, "aaa");
        File.WriteAllText(b, "bbb");
        var tracker = new ResourcePackMount();
        List<string> mounted = [];
        bool Mount(string file) { mounted.Add(file); return true; }
        tracker.Ensure([("one", a), ("two", b)], Mount);
        tracker.Ensure([("one", a), ("two", b)], Mount);
        tracker.Seal();
        if (change == "change")
        {
            var time = File.GetLastWriteTimeUtc(a);
            File.WriteAllText(a, "abc");
            File.SetLastWriteTimeUtc(a, time);
        }
        (string, string)[] replacement = change switch
        {
            "remove" => [("one", a)],
            "reorder" => [("two", b), ("one", a)],
            "origin" => [("other", a), ("two", b)],
            _ => [("one", a), ("two", b)]
        };
        Assert.Contains("重启", Assert.Throws<InvalidOperationException>(() => tracker.Ensure(replacement, Mount)).Message);
        Assert.Equal([a, b], mounted);
    }

    [Fact]
    public void Publication_EmptyPublishedMountCannotBeExtendedInPlace()
    {
        var tracker = new ResourcePackMount();
        var path = Path.Combine(CreateSparseAddonDirectory(), "extra.pck");
        File.WriteAllText(path, "data");
        tracker.Seal();
        Assert.Contains("重启", Assert.Throws<InvalidOperationException>(
            () => tracker.Ensure([("one", path)], _ => throw new Exception())).Message);
        tracker.Ensure([], _ => throw new Exception());
    }

    [Fact]
    public void Publication_PartialMountCannotBeRetriedOrBypassed()
    {
        var tracker = new ResourcePackMount();
        var path = Path.Combine(CreateSparseAddonDirectory(), "extra.pck");
        File.WriteAllText(path, "data");
        var calls = 0;
        void TryMount() => tracker.Ensure([("a", path), ("b", path)], _ => ++calls == 1);
        Assert.Contains("重启", Assert.Throws<InvalidOperationException>(TryMount).Message);
        Assert.Throws<InvalidOperationException>(TryMount);
        Assert.Throws<InvalidOperationException>(() => tracker.Ensure([], _ => true));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Publication_MissingSecondPackMakesNoIrreversibleChanges()
    {
        var tracker = new ResourcePackMount();
        var path = Path.Combine(CreateSparseAddonDirectory(), "first.pck");
        File.WriteAllText(path, "data");
        var calls = 0;
        Assert.Throws<FileNotFoundException>(() =>
            tracker.Ensure([("a", path), ("b", path + "2")], _ => { ++calls; return true; }));
        Assert.Equal(0, calls);
        tracker.Ensure([("a", path)], _ => { ++calls; return true; });
        Assert.Equal(1, calls);
    }
}
