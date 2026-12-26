using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ThemeImportResult Import101(ProjectDataRoot root, string body, string file = "download.json")
    {
        var path = Path.Combine(root.Path, file);
        File.WriteAllText(path, body);
        var dir = root.ThemeDirectory(true);
        return ThemeLibrary.Install(ThemeChoices.Launcher(dir), dir, path);
    }

    private static string Front101 => Ink100.Replace("game", "launcher");

    [Fact]
    public void C25_InstallCopiesByIdAndOnlyExplicitSelectionChangesTheDefault()
    {
        var root = CreateTempProjectDataRoot();
        var result = Import101(root, Front101);
        Assert.Equal(ThemeImportStatus.Installed, result.Status);
        Assert.Equal("local:ink", result.Key);
        var dir = root.ThemeDirectory(true);
        Assert.Equal("ink.json", Path.GetFileName(Assert.Single(Directory.GetFiles(dir))));
        File.WriteAllText(Path.Combine(root.Path, "download.json"), "broken");
        var library = ThemeChoices.Launcher(dir);
        Assert.Equal("original", library.Resolve(null).Effective.Key);
        Assert.Equal(28, new ThemeCascade(library.Require(result.Key!).Style!).Resolve("launcher","label").Number("fontSize"));
        Assert.False(File.Exists(root.LauncherSettingsPath));
        Assert.False(Directory.Exists(root.ThemeDirectory(false)));
    }

    [Theory]
    [InlineData("ink")]
    [InlineData("INK")]
    public void C25_DuplicateDoesNotReplaceEvenOnCaseInsensitiveStorage(string id)
    {
        var root = CreateTempProjectDataRoot();
        Assert.Equal(ThemeImportStatus.Installed, Import101(root, Front101).Status);
        var second = Import101(root, Front101.Replace("ink", id).Replace("28", "61"));
        Assert.Equal(ThemeImportStatus.Duplicate, second.Status);
        Assert.Equal(Front101, File.ReadAllText(Assert.Single(Directory.GetFiles(root.ThemeDirectory(true)))));
    }

    [Theory]
    [InlineData("{", ThemeImportStatus.Invalid)]
    [InlineData("null", ThemeImportStatus.Invalid)]
    [InlineData(Ink100, ThemeImportStatus.WrongScope)]
    [InlineData("""{"kind":"advanced"}""", ThemeImportStatus.RequiresMod)]
    [InlineData("""{"kind":"simple","resources":{}}""", ThemeImportStatus.RequiresMod)]
    [InlineData("""{"pages":[]}""", ThemeImportStatus.RequiresMod)]
    [InlineData("""[{"kind":"advanced","resources":{}}]""", ThemeImportStatus.RequiresMod)]
    public void C25_InvalidImportsLeaveNothingInstalled(string body, ThemeImportStatus expected)
    {
        var root = CreateTempProjectDataRoot();
        Assert.Equal(expected, Import101(root, body).Status);
        Assert.False(Directory.Exists(root.ThemeDirectory(true)));
    }

    [Theory]
    [InlineData("../x")]
    [InlineData("CON")]
    [InlineData("com1.book")]
    [InlineData("LPT2")]
    [InlineData("nul.json")]
    public void C25_OnlySafeDocumentIdsMayBecomeFilenames(string id)
    {
        var root = CreateTempProjectDataRoot();
        Assert.Equal(ThemeImportStatus.Invalid, Import101(root, Front101.Replace("ink", id)).Status);
        Assert.False(Directory.Exists(root.ThemeDirectory(true)));
    }

    [Fact]
    public void C25_MissingPathOversizedFileZipAndBlockedDestination()
    {
        var root = CreateTempProjectDataRoot();
        var dir = root.ThemeDirectory(true);
        Assert.Equal(ThemeImportStatus.StorageError, ThemeLibrary.Install(ThemeChoices.Launcher(dir), dir,
            Path.Combine(root.Path, "absent.json")).Status);
        Assert.Equal(ThemeImportStatus.Invalid, Import101(root, new string(' ', 1024 * 1024)).Status);
        Assert.Equal(ThemeImportStatus.RequiresMod, Import101(root, Front101,"pack.zip").Status);
        Assert.Equal(ThemeImportStatus.Invalid, Import101(root, Front101,"not-a-theme.txt").Status);
        Directory.CreateDirectory(Path.GetDirectoryName(dir)!);
        File.WriteAllText(dir, "busy");
        Assert.Equal(ThemeImportStatus.StorageError, Import101(root, Front101).Status);
        Assert.Equal("busy", File.ReadAllText(dir));
    }

    [Fact]
    public void C25_ImportDoesNotOverwriteAnExistingBrokenFile()
    {
        var root = CreateTempProjectDataRoot();
        var dir = Directory.CreateDirectory(root.ThemeDirectory(true));
        var bad = Path.Combine(dir.FullName, "ink.json");
        File.WriteAllText(bad, "{");
        Assert.Equal(ThemeImportStatus.Duplicate, Import101(root, Front101).Status);
        var choices = ThemeChoices.Launcher(dir.FullName);
        Assert.Contains("local:ink", choices.Issues.Keys);
        Assert.Null(choices.Find("local:ink"));
        Assert.Equal("{", File.ReadAllText(bad));
    }

    [Fact]
    public void C26_PreviewIsScopedToAnAdvancedOfferAndFollowsMediaReplacement()
    {
        var layer = Theme94(MediaPack("set", PaperIndex94, "art/ui/paper.png"),
            """
            "preview":{"kind":"image","key":"ui/paper"}
            """);
        var loaded = MediaContent(layer, MediaPack("over", null, "art/ui/paper.webp"));
        var library = loaded.ThemeOffers.Assemble(loaded.BuildMediaIndex(_ => false));
        Assert.Equal("set", library.Find("advanced:set:ink")!.Owner);
        Assert.Equal("over", library.Preview("advanced:set:ink")!.ModId);
        Assert.Null(library.Preview("simple:set:ink"));
        Assert.Null(library.Preview("original"));
        Assert.Null(library.Preview("advanced:over:ink"));
        Assert.Null(ThemeChoices.Launcher(CreateTempProjectDataRoot().ThemeDirectory(true)).Preview("advanced:set:ink"));
    }

    [Fact]
    public void C26_NonImageSlotAndMissingPreviewCannotSupplyArt()
    {
        foreach (var slot in new[] { Paper94, Paper94.Replace("paper\":", "preview\":").Replace("image","icon") })
        {
            var content = MediaContent(Theme94(MediaPack("set", PaperIndex94, "art/ui/paper.png"), slot));
            var library = content.ThemeOffers.Assemble(content.BuildMediaIndex(_=>false));
            Assert.Null(library.Preview("advanced:set:ink"));
            Assert.True(library.CanSelect("advanced:set:ink"));
        }
    }

    [Fact]
    public void C26_InactiveProvidersRespectCurrentPrimaryDependenciesAndVersion()
    {
        var root = CreateTempProjectDataRoot();
        var game = CreateContext(root, "book", ModType.Game);
        var other = CreateContext(root, "other", ModType.Game);
        ModContext Add(string id, string dependency, string cap, bool optional = false, string? client = null)
        {
            var mod = CreateContext(root, id, ModType.Addon, [dependency]);
            return mod with { Manifest = mod.Manifest with {
                Capabilities = [new(cap,"1.0", optional)], MinClientVersion = client } };
        }
        ModContext[] installed = [game, other, Add("style", "book", ModCapabilities.Pages),
            Add("otherstyle", "other", ModCapabilities.ThemeResources), Add("future", "book", ModCapabilities.ThemeSelection, client:"9.8.7"),
            Add("absent", "missing", ModCapabilities.Pages), Add("opt", "book", ModCapabilities.Pages, true),
            Add("art", "book", ModCapabilities.MediaIndex), Add("dep", "style", ModCapabilities.ThemeResources)];
        var resolver = new ModLoadoutResolver(installed);
        Dictionary<string,bool> Check(string id, params string[] enabled) =>
            InactiveThemeProvider.Inspect(installed, resolver.Resolve(id, enabled), "1.2.0")
                .ToDictionary(r => r.Package.ModId, r => r.Compatible);
        var first = Check("book");
        Assert.Equal(5, first.Count);
        Assert.True(first["style"]);
        Assert.True(first["dep"]);
        Assert.False(first["otherstyle"]);
        Assert.False(first["absent"]);
        Assert.False(first["future"]);
        Assert.True(Check("other")["otherstyle"]);
        var enabled = Check("book", "dep");
        Assert.DoesNotContain("style", enabled.Keys);
        Assert.DoesNotContain("dep", enabled.Keys);
    }
}
