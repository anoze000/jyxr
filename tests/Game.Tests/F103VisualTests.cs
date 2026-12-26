using System.Security.Cryptography;
using Game.Presentation.Reading;

namespace Game.Tests;

internal static class TestProjectPaths
{
    internal static string Host { get; } = FindHost();

    private static string FindHost()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "engine-free-rpg.slnx")))
                return Path.Combine(dir.FullName, "src", "Game.Godot");
        }
        throw new DirectoryNotFoundException("Run Game.Tests with its output under the JYXR repository.");
    }
}

public sealed class F103VisualTests
{

    [Theory]
    [InlineData(VisualArea.Launcher, VisualFace.Sans, VisualFace.Serif, 28, 8, false, false)]
    [InlineData(VisualArea.Dialogue, VisualFace.Kai, VisualFace.Brush, 38, 12, true, false)]
    [InlineData(VisualArea.Term, VisualFace.Kai, VisualFace.Brush, 28, 8, false, true)]
    [InlineData(VisualArea.Battle, VisualFace.Sans, VisualFace.Brush, 28, 6, true, false)]
    [InlineData(VisualArea.Document, VisualFace.Kai, VisualFace.Brush, 34, 10, false, true)]
    public void C30_AreaDefaults(VisualArea area, VisualFace body, VisualFace title,
        int size, int gap, bool stroke, bool inline)
    {
        var s = DefaultVisual.Select(area)!;
        Assert.Equal((body, title, size, gap), (s.Body, s.Heading, s.Size, s.Gap));
        Assert.Equal((stroke, inline), (s.InkButton, s.InlineAction));
        Assert.Equal(s, DefaultVisual.Select(area, ReadingPreferences.Default));
    }

    [Theory]
    [InlineData(VisualArea.Journal)]
    [InlineData(VisualArea.Character)]
    [InlineData(VisualArea.Item)]
    public void C30_DetailUsesBookPaperWithInkActions(VisualArea area)
    {
        var book = DefaultVisual.Select(VisualArea.Document)!;
        Assert.Equal(book with { InkButton = true, InlineAction = false }, DefaultVisual.Select(area));
        Assert.Equal("F0DFBB", book.Paper);
        Assert.True(DefaultVisual.ActionGap >= 18 && DefaultVisual.Inset >= 24);
    }

    [Fact]
    public void C30_TitleHasNoDefaultReplacement()
    {
        Assert.Null(DefaultVisual.Select(VisualArea.Title));
        Assert.Null(DefaultVisual.Select(VisualArea.Title, new() { Palette = ReadingPalette.Night }));
        Assert.Throws<ArgumentOutOfRangeException>(() => DefaultVisual.Select((VisualArea)999));
    }

    [Fact]
    public void C31_PersonalMetricsDoNotLeakBetweenPages()
    {
        var p = new ReadingPreferences { Body = new(52, 15), Hint = new(42, 0), ReadableFont = true };
        var d = DefaultVisual.Select(VisualArea.Dialogue, p)!;
        var t = DefaultVisual.Select(VisualArea.Term, p)!;
        Assert.Equal((52, 15, VisualFace.Sans), (d.Size, d.Gap, d.Body));
        Assert.Equal((42, 0, VisualFace.Sans), (t.Size, t.Gap, t.Body));
        Assert.Equal(VisualFace.Kai, DefaultVisual.Select(VisualArea.Dialogue)!.Body);
        foreach (var area in new[] { VisualArea.Launcher, VisualArea.Battle })
            Assert.Equal(DefaultVisual.Select(area), DefaultVisual.Select(area, p));
    }

    [Theory]
    [InlineData(ReadingPalette.Night, "191C21", "EDD9B1")]
    [InlineData(ReadingPalette.Contrast, "000000", "FFFFFF")]
    public void C31_DecorationDoesNotOverrideReadingPalette(ReadingPalette palette, string paper, string ink)
    {
        foreach (var area in new[] { VisualArea.Term, VisualArea.Character, VisualArea.Document, VisualArea.Dialogue })
        {
            var s = DefaultVisual.Select(area, new() { Palette = palette })!;
            Assert.False(s.InkButton || s.InlineAction);
            Assert.Equal((paper, ink), (s.Paper, s.Ink));
        }
    }

    [Theory]
    [InlineData("zh-Hant-TW")]
    [InlineData("zh_HK")]
    [InlineData("traditional_chinese")]
    public void C31_TraditionalCaptionsUseOneFace(string locale)
    {
        var s = DefaultVisual.Select(VisualArea.Battle, locale: locale)!;
        Assert.Equal((VisualFace.Kai, VisualFace.Kai, VisualFace.Sans), (s.Heading, s.Action, s.Body));
        Assert.Equal(VisualFace.Serif, DefaultVisual.Select(VisualArea.Launcher, locale: locale)!.Heading);
        Assert.Equal(VisualFace.Brush, DefaultVisual.Select(VisualArea.Battle, locale: "zh-Hans")!.Heading);
    }

    [Fact]
    public void C31_RejectInvalidMetricsPerField()
    {
        var s = DefaultVisual.Select(VisualArea.Document,
            new() { Body = new(65, 0), Palette = (ReadingPalette)42 })!;
        Assert.Equal(DefaultVisual.Select(VisualArea.Document)! with { Gap = 0 }, s);
        Assert.Equal(DefaultVisual.Select(VisualArea.Term),
            DefaultVisual.Select(VisualArea.Term, new() { Hint = new(15, 25) }));
    }

    [Theory]
    [InlineData("NotoSansCJKsc-Regular.otf", "2c76254f6fc379fddfce0a7e84fb5385bb135d3e399294f6eeb6680d0365b74b")]
    [InlineData("Kai/LXGWWenKai-Regular.ttf", "2d73eea94ad808999d90c0000c239a84a33b09d4bc6ab6c5b8bbf1eda8a7fc8b")]
    [InlineData("Brush/MaShanZheng-Regular.ttf", "6d2546bb189c732a8ca29af9e22457b152387d158aa459e4ac2ce1e51788b7fb")]
    [InlineData("Serif/NotoSerifCJKsc-Regular.otf", "2a2eae2628df83556c54018c41e20fa532c1b862c5256ae8b3f23feb918d12ca")]
    public void C31_BundledFacesKeepSourcesLicensesAndLocalGlyphs(string name, string hash)
    {
        var path = Path.Combine(TestProjectPaths.Host, "Resources/Fonts/Bundled", name);
        var dir = Path.GetDirectoryName(path)!;
        using var data = File.OpenRead(path);
        Assert.Equal(hash, Convert.ToHexStringLower(SHA256.HashData(data)));
        Assert.Contains("allow_system_fallback=false", File.ReadAllText(path + ".import"));
        Assert.Contains("SIL OPEN FONT LICENSE Version 1.1", File.ReadAllText(Path.Combine(dir, "OFL.txt")));
        var notice = File.ReadAllText(Path.Combine(dir, "NOTICE.txt"));
        Assert.Contains("OFL.txt", notice);
        Assert.Contains("https://", notice);
    }

    [Fact]
    public void C31_ExportPresetsFilterLegacyFontsAndRetainLicenseFiles()
    {
        var lines = File.ReadAllLines(Path.Combine(TestProjectPaths.Host, "export_presets.cfg"));
        var excludes = lines.Where(x => x.StartsWith("exclude_filter=", StringComparison.Ordinal)).ToArray();
        Assert.Equal(3, excludes.Length);
        Assert.All(excludes, x => Assert.Contains("assets/font/*", x));
        Assert.Equal(2, lines.Count(x => x.StartsWith("include_filter=", StringComparison.Ordinal)
            && x.Contains("Resources/Fonts/Bundled/*.txt") && x.Contains("Resources/Fonts/Bundled/*/*.txt")));
    }
}
