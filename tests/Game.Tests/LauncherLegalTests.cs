using System.Security.Cryptography;
using Game.Application.Mods;
using Game.Content.Loading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("zh-Hans", "不得用于商业用途")]
    [InlineData("zh-Hant", "不得用於商業用途")]
    [InlineData("en", "non-commercial")]
    public void R01_EngineTermsAreIndependentOfPackages(string lang, string forbidden)
    {
        var book = ClientText.ForLauncher(lang);
        Assert.Equal("JYXR", book["launcher.heading"]);
        var footer = book["code.modlauncherpanel_0002", "1", "Author"];
        Assert.Contains("Author", footer);
        Assert.Contains("GPLv3", footer);
        Assert.DoesNotContain(forbidden, footer);
        Assert.Contains("github.com/jyx-remake/jyxr", book["legal.about", "1", "Author"]);
    }

    [Theory]
    [InlineData("zh-Hant-TW", "繁體")]
    [InlineData("en-US", "English")]
    [InlineData("ja", "default")]
    public void R02_SelectOnePackageAndLanguageWithoutChangingLoadOrder(string lang, string expected)
    {
        var root = CreateTempProjectDataRoot();
        var primary = CreateContext(root, "one", ModType.Game, saveImpact: SaveImpact.Structural);
        var addon = CreateContext(root, "two", ModType.Addon);
        File.WriteAllText(Path.Combine(addon.ModDirectoryPath, "legal.json"),
            """{"notice":"default","translations":{"traditional_chinese":"繁體","en":"English"},"copyright":"someone"}""");
        var resolver = new ModLoadoutResolver([primary, addon]);
        var before = resolver.Resolve("one", ["two"]);
        Assert.Equal(NoticeSource.Missing, ModLegalNotice.Read(primary, lang).Source);
        var notice = ModLegalNotice.Read(addon, lang);
        Assert.Equal(NoticeSource.Package, notice.Source);
        Assert.Equal("someone", notice.Copyright);
        Assert.Equal(expected, notice.Notice);
        Assert.Equal(before.ModsInLoadOrder.ToArray(), resolver.Resolve("one", ["two"]).ModsInLoadOrder.ToArray());
    }

    [Fact]
    public void R02_SeparateTermsMatchOnlyTheFrozenManifestAndNeverOverrideInternalTerms()
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "frozen", ModType.Game);
        string manifest = Path.Combine(mod.ModDirectoryPath, "mod.json");
        File.WriteAllText(manifest, """{"version":"1"}""");
        var hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(manifest)));
        File.WriteAllText(mod.ModDirectoryPath + ".legal.json",
            $$"""{"manifestSha256":"{{hash}}","notice":"A"}""");
        Assert.Equal(NoticeSource.Companion, ModLegalNotice.Read(mod, "en").Source);
        File.WriteAllText(manifest, """{"version":"2"}""");
        var stale = ModLegalNotice.Read(mod, "en");
        Assert.Equal(NoticeSource.Mismatch, stale.Source);
        Assert.Null(stale.Notice);
        File.WriteAllText(Path.Combine(mod.ModDirectoryPath, "legal.json"), """{"notice":"B"}""");
        Assert.Equal("B", ModLegalNotice.Read(mod, "en").Notice);
    }

    [Theory]
    [InlineData("""{}""")]
    [InlineData("""{"notice":"a","notice":"b"}""")]
    [InlineData("""{"notice":" " }""")]
    [InlineData("""{"notice":"false\nengine"}""")]
    [InlineData("""{"notice":"bad\u202E"}""")]
    [InlineData("""{"notice":"x","translations":{"zh_CN":"one","zh-cn":"two"}}""")]
    [InlineData("""{"notice":"x","translations":{"en":null}}""")]
    [InlineData("""{"notice":"x","licenseFile":"../notice.txt"}""")]
    [InlineData("""{"notice":"x","creditsFile":"C:\\test.txt"}""")]
    [InlineData("""{"notice":"x","licenseFile":"aux.txt"}""")]
    [InlineData("""{"notice":"x","licenseFile":"terms.html"}""")]
    [InlineData("""{"notice":"x","engine":"override"}""")]
    public void R02_InvalidOrAmbiguousTermsDoNotInvalidateTheGame(string text)
    {
        var root = CreateTempProjectDataRoot();
        string dir = Path.Combine(root.ModsDirectoryPath, "fixture");
        Directory.CreateDirectory(Path.Combine(dir, "data"));
        File.WriteAllText(Path.Combine(dir, "mod.json"),
            """{"id":"game","name":"Test","version":"1","type":"game","dependencies":[],"saveImpact":"structural"}""");
        File.WriteAllText(Path.Combine(dir, "legal.json"), text);
        var game = Assert.Single(new ModRegistry(root).DiscoverMods());
        var terms = ModLegalNotice.Read(game, "zh-Hans");
        Assert.Equal(NoticeSource.Invalid, terms.Source);
        Assert.Null(terms.Notice);
    }

    [Fact]
    public void R02_OnlyBoundedPlainTextAttachmentsMayBeRead()
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "texts", ModType.Addon);
        string Local(string f) => Path.Combine(mod.ModDirectoryPath, f);
        File.WriteAllText(Local("legal.json"),
            """{"notice":"A","licenseFile":"LICENSE.txt","creditsFile":"署名.txt"}""");
        var terms = ModLegalNotice.Read(mod, "en");
        Assert.Null(terms.ReadAttachment(mod, true));
        File.WriteAllText(Local("署名.txt"), "[i]B[/i]\nC");
        Assert.Equal("[i]B[/i]\nC", terms.ReadAttachment(mod, true));
        File.WriteAllBytes(Local("LICENSE.txt"), [0xff, 0xfe, 0xff]);
        Assert.Null(terms.ReadAttachment(mod, false));
        File.WriteAllText(Local("LICENSE.txt"), new string('X', 512 * 1024 + 1));
        Assert.Null(terms.ReadAttachment(mod, false));
        Assert.Equal("A", terms.Notice);
        File.WriteAllText(Local("legal.json"), new string(' ', 32768) + """{"notice":"X"}""");
        Assert.Equal(NoticeSource.Invalid, ModLegalNotice.Read(mod, "en").Source);
    }
}
