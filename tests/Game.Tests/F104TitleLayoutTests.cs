using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Tools;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Layout104 = """
        [{"theme":"river","page":"title","version":"1.2","root":"main","nodes":{
          "main":{"kind":"column","children":["entries","restore"]},
          "entries":{"kind":"menu"},
          "restore":{"kind":"button","action":"native"}}}]
        """;

    [Theory]
    [InlineData("builtin.river", "river.jpg")]
    [InlineData("builtin.stamp", "stamp.png")]
    [InlineData("builtin.library", "laucher_background.jpg")]
    [InlineData("builtin.seal", "laucher_cross.png")]
    public void C32_LauncherArtIsLocalToTheLauncher(string key, string file)
    {
        Assert.True(ThemeCatalog.TryResource(key, ThemeScope.Launcher, "texture", out var source));
        Assert.Equal("res://assets/launcher_art/" + file, source);
        Assert.False(ThemeCatalog.TryResource(key, ThemeScope.Game, "texture", out _));
    }

    [Fact]
    public void C33_OnlyAnExplicitAuthorPreviewCanRestyleTheTitle()
    {
        var original = new PreviewShot("title").Validate();
        Assert.Equal("original", original.Sample);
        Assert.Throws<InvalidDataException>(() => (original with { Layout = "river" }).Validate());
        Assert.Throws<InvalidDataException>(() => (original with { Theme = "amber.json" }).Validate());
        var author = original with { Sample = "author", Layout = "river", Theme = "amber.json" };
        Assert.Equal(author, author.Validate());
    }

    [Fact]
    public void C34_TitleCapabilityMustBelongToTheDeclaringPack()
    {
        Assert.True(ModCapabilities.IsSupportedVersion(ModCapabilities.Pages, "1.2"));
        Assert.False(ModCapabilities.IsSupportedVersion(ModCapabilities.Pages, "1.3"));
        var current = Pack98("first", Layout104) with { EnableTitlePage = true };
        var previous = Pack98("old", Layout104) with { EnablePageBindings = true };
        Assert.Contains("ui.pages 1.2", Assert.Throws<ContentLoadException>(() => MediaContent(current, previous)).Message);
        Assert.Single(MediaContent(Pack98("compatible", Layout98) with { EnableTitlePage = true }).Themes.Pages);
    }

    [Fact]
    public void C34_TitleReplacesOnePageAndKeepsItsOrigin()
    {
        var left = Pack98("a", Layout104) with { EnableTitlePage = true };
        var right = Pack98("b", Layout104.Replace("column", "row")) with { EnableTitlePage = true };
        var active = MediaContent(left, right);
        var page = active.Themes.Page("river", "title")!;
        Assert.Equal("b", page.Owner);
        Assert.Equal("1.2", page.Version);
        Assert.Equal("row", page.Root.Kind);
        Assert.Equal("menu", page.Root.Children[0].Kind);
        Assert.Equal("native", page.Root.Children[1].Action);
        Assert.Equal(["a","b"], active.Report.History("page", "river:title").Select(x => x.ModId));
        Assert.Equal("column", MediaContent(left).Themes.Page("river", "title")!.Root.Kind);
        Assert.Null(MediaContent().Themes.Page("river", "title"));
    }

    [Theory]
    [InlineData("1.2", "1.1")]
    [InlineData("title", "shop")]
    [InlineData("title", "roster")]
    [InlineData("menu", "collection")]
    [InlineData("\"menu\"", "\"menu\",\"action\":\"start\"")]
    [InlineData("\"menu\"", "\"menu\",\"bind\":{}")]
    [InlineData("\"menu\"", "\"menu\",\"field\":\"hp\"")]
    [InlineData("\"native\"", "\"native\",\"bind\":{}")]
    [InlineData("native", "back")]
    [InlineData("native", "start")]
    [InlineData("button", "hotspot")]
    [InlineData("\"column\"", "\"canvas\",\"size\":[900,600]")]
    [InlineData("\"button\",\"action\":\"native\"", "\"image\",\"slot\":\"missing\"")]
    public void C34_LayoutCannotAcquireActionsOrReadGameState(string from, string to)
    {
        var input = Pack98("invalid", Layout104.Replace(from, to)) with { EnableTitlePage = true, EnablePageBindings = true };
        Assert.Contains("ui-pages.json", Assert.Throws<ContentLoadException>(() => MediaContent(input)).Message);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(2, 1)]
    [InlineData(1, 2)]
    public void C34_RequiresOneLiveMenuAndOneUnconditionalExit(int menus, int exits)
    {
        var nodes = new Dictionary<string, object>();
        for (int i = 0; i < menus; i++) nodes["menu" + i] = new { kind = "menu" };
        for (int i = 0; i < exits; i++) nodes["exit" + i] = new { kind = "button", action = "native" };
        nodes["box"] = new { kind = "column", children = nodes.Keys.ToArray() };
        var json = System.Text.Json.JsonSerializer.Serialize(new[] {
            new { theme = "river", page = "title", version = "1.2", root = "box", nodes }
        });
        var input = Pack98("invalid", json) with { EnableTitlePage = true };
        Assert.Contains("ui-pages.json", Assert.Throws<ContentLoadException>(() => MediaContent(input)).Message);
    }
}
