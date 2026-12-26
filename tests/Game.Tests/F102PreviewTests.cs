using System.Text.Json;
using Game.Tools;

namespace Game.Tests;

public sealed class F102PreviewTests
{
    [Fact]
    public void C27_DefaultsAreExplicitAndBatchOrderIsPreserved()
    {
        var rows = PreviewShot.Parse("""
            [{"page":"inventory"},{"page":"themes","locale":"en"},
             {"page":"inventory","layout":"ledger","control":"SafeArea/inspect","state":"focus",
              "locale":"zh-Hant","width":1280,"height":720,"sample":"full","theme":"ink.json"}]
            """);
        Assert.Equal(new PreviewShot("inventory", "empty"), rows[0]);
        Assert.True(rows[1].Front);
        Assert.Equal("launcher", rows[1].Sample);
        Assert.Equal(new PreviewShot("inventory", "full", "zh-Hant", 1280, 720, "ledger", "SafeArea/inspect",
            "focus", "ink.json"), rows[2]);
        Assert.False(rows[2].Front);
    }

    [Theory]
    [InlineData("""[{}]""")]
    [InlineData("""[{"page":"title","page":"battle"}]""")]
    [InlineData("""[{"page":"inventory","click":true}]""")]
    [InlineData("""[{"page":"battle","state":null}]""")]
    public void C27_InvalidDocumentRejected(string json) =>
        Assert.Throws<JsonException>(() => PreviewShot.Parse(json));

    [Theory]
    [InlineData("normal", "SkipButton")]
    [InlineData("focus", " ")]
    [InlineData("hover", null)]
    [InlineData("focus", "../Header")]
    [InlineData("disabled", "/root/Panel")]
    [InlineData("pressed", "Apply")]
    public void C27_OnlyRelativePassiveStates(string state, string? control) =>
        Assert.Throws<InvalidDataException>(() => new PreviewShot("dialogue", State: state, Control: control).Validate());

    [Theory]
    [InlineData(639, 1080)]
    [InlineData(640, 479)]
    [InlineData(4097, 1080)]
    [InlineData(4096, 2401)]
    public void C27_RejectInvalidSurface(int w, int h) =>
        Assert.Throws<InvalidDataException>(() => new PreviewShot("title", Width: w, Height: h).Validate());

    [Fact]
    public void C28_LimitAppliesToEntirePlan()
    {
        static string Plan(int count) => "[" + string.Join(",", Enumerable.Repeat("""{"page":"title"}""", count)) + "]";
        Assert.Equal(64, PreviewShot.Parse(Plan(64)).Length);
        foreach (var json in new[] { Plan(0), Plan(65), "[null]", "null" })
            Assert.Throws<InvalidDataException>(() => PreviewShot.Parse(json));
    }

    [Fact]
    public void C28_EachSampleHasOnePageAndSupportedLocale()
    {
        foreach (var (page, samples) in PreviewShot.Samples)
        foreach (var sample in samples)
        {
            var shot = new PreviewShot(page, sample, "zh-Hant", 640, 480);
            Assert.Equal(shot, shot.Validate());
            Assert.Equal(sample, (shot with { Width = 4096, Height = 2400 }).Validate().Sample);
        }
    }

    [Theory]
    [InlineData("res://custom.tscn", null, "zh-Hans", null, null)]
    [InlineData("inventory", "mixed", "zh-Hans", null, null)]
    [InlineData("inspector", null, "en", null, null)]
    [InlineData("launcher", null, "zh-Hant", "atlas", null)]
    [InlineData("title", null, "zh-Hans", null, "ink.json")]
    [InlineData("battle", null, "zh-Hans", null, " ")]
    public void C28_RejectUnsupportedCombinations(string page, string? sample, string locale, string? layout, string? theme) =>
        Assert.Throws<InvalidDataException>(() => new PreviewShot(page, sample, locale, Layout: layout, Theme: theme).Validate());

    [Fact]
    public void C29_ClipIntersectsAllAncestors()
    {
        var item = new PixelBox(-12, 60, 200, 100);
        var visible = item.Clip(new(0, 0, 640, 480)).Clip(new(50, 20, 300, 110));
        Assert.Equal(new PixelBox(50, 60, 138, 70), visible);
        Assert.False(item.Fits(visible));
        Assert.True(visible.Fits(item));
        Assert.False(item.Clip(new(188, 60, 20, 90)).HasArea);
    }

    [Fact]
    public void C29_RoundingToleranceIsOnePixel()
    {
        var screen = new PixelBox(0, 0, 800, 480);
        Assert.True(new PixelBox(-1, 0, 802, 480).Fits(screen));
        Assert.False(new PixelBox(0, 0, 802, 480).Fits(screen));
        Assert.False(PreviewRules.Overflows(121, 120));
        Assert.True(PreviewRules.Overflows(121.5f, 120));
    }

    [Fact]
    public void C29_TabWalkStopsAtCycleOrBrokenDestination()
    {
        var next = new Dictionary<string, string?> { ["first"] = "text", ["text"] = "last", ["last"] = "first", ["lost"] = null };
        Assert.Equal(["lost"], PreviewRules.Unreachable(next, "first"));
        next["text"] = "external";
        Assert.Equal(["last", "lost"], PreviewRules.Unreachable(next, "first"));
        next["last"] = "lost";
        next["text"] = "last";
        Assert.Empty(PreviewRules.Unreachable(next, "first"));
    }
}
