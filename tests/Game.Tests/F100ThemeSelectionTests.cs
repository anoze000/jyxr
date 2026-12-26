using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Ink100 = """{"version":"1.0","kind":"simple","id":"ink","scope":"game","styles":{"global":{"normal":{"fontSize":28}}}}""";

    private static ModContentInput Offer100(ModContentInput input, string json)
    {
        File.WriteAllText(Path.Combine(input.DataDirectoryPath,"ui-theme-selection.json"), json);
        return input with { EnableThemeSelection = true, ThemeParameterVersion = new(1,1) };
    }

    private static ThemeChoices Choices100(string policy, params ModContentInput[] layers)
    {
        var input = Offer100(new("book", CreateTestPrimaryModDirectory(), true),
            """{"version":"1.0","themes":[""" + Ink100 + "],\"policy\":" + policy + "}");
        var loaded = new JsonContentLoader().LoadModContent([input, ..layers]);
        return loaded.ThemeOffers.Assemble(loaded.BuildMediaIndex(_ => false));
    }

    [Fact]
    public void C22_OldLauncherFormatWithoutThemeStillFollowsAuthor()
    {
        var plain = MediaContent();
        var choices = plain.ThemeOffers.Assemble(plain.BuildMediaIndex(_=>false));
        Assert.Equal("original", choices.Resolve(null).Effective.Key);
        var book = Choices100("""{"default":"simple:book:ink"}""");
        Assert.Equal(ThemeMode.Free,book.Policy.Mode);
        Assert.Equal("simple:book:ink", book.Resolve(null).Effective.Key);
        Assert.Equal("original", book.Resolve("original").Effective.Key);
        Assert.Equal("simple:book:ink", book.Resolve("local:retired").Effective.Key);
        Assert.Equal("local:retired", book.Resolve("local:retired").Rejected);
    }

    [Fact]
    public void C22_LauncherAndGamesRoundTripSeparateFromLanguageAndLoadOrder()
    {
        var root = CreateTempProjectDataRoot();
        var store = new LauncherSettingsStore(root.LauncherSettingsPath);
        var old = new LauncherSettingsRecord(3,"book",["addon"]) { Languages = LauncherLanguages.Empty.Apply("zh-Hant",null,null) };
        store.Save(old);
        Assert.Null(store.LoadForUpdate().Themes);
        var choices = new ThemePreferences().With(null,new("local:mist"))!
            .With("book",new("original"))!.With("other",new("simple:set:ink","advanced:set:sky","session"))!;
        store.Save(old with { Themes = choices });
        var read = new LauncherSettingsStore(root.LauncherSettingsPath).LoadForUpdate();
        Assert.Equal("zh-Hant", read.Languages!.Global);
        Assert.Equal(["addon"], read.GetOrders()["book"]);
        Assert.Equal("local:mist", read.Themes!.For(null).Selected);
        Assert.Equal("original", read.Themes.For("book").Selected);
        Assert.Null(read.Themes.For("Book").Selected);
        Assert.Equal(new ThemePreference("simple:set:ink","advanced:set:sky","session"),read.Themes.For("other"));
        Assert.Null(read.Themes.With("book",new())!.With(null,new())!.With("other",new()));
    }

    [Fact]
    public void C22_SameNamedThemesRetainTheRightProviderOnReorderAndDisable()
    {
        var file = """{"version":"1.0","themes":["""+Ink100+"]}";
        var a = Offer100(MediaPack("a"),file);
        var b = Offer100(MediaPack("b"),file.Replace("28","32"));
        foreach (var assembled in new[]{MediaContent(a,b), MediaContent(b,a)})
        {
            var choices = assembled.ThemeOffers.Assemble(assembled.BuildMediaIndex(_=>false));
            Assert.Equal("a", choices.Require("simple:a:ink").Owner);
            Assert.Equal("b", choices.Require("simple:b:ink").Owner);
            Assert.Equal("original", choices.Resolve(null).Effective.Key);
            Assert.Single(assembled.Report.History("theme-selection","simple:b:ink"));
        }
        var one = MediaContent(b);
        Assert.Equal("original", one.ThemeOffers.Assemble(one.BuildMediaIndex(_=>false)).Resolve("simple:a:ink").Effective.Key);
    }

    [Fact]
    public void C23_LocalDirectoryRejectsWrongScopeBrokenAndMismatchedFilesIndividually()
    {
        var root = CreateTempProjectDataRoot();
        var dir = Directory.CreateDirectory(root.ThemeDirectory(true)).FullName;
        File.WriteAllText(Path.Combine(dir,"ink.json"), Ink100.Replace("game","launcher"));
        File.WriteAllText(Path.Combine(dir,"other.json"), Ink100.Replace("game","launcher"));
        File.WriteAllText(Path.Combine(dir,"wrong.json"), Ink100.Replace("ink","wrong"));
        File.WriteAllText(Path.Combine(dir,"bad.json"), "{");
        var launcher = ThemeChoices.Launcher(dir);
        Assert.Equal(3, launcher.Issues.Count);
        Assert.Equal("local:ink", launcher.Resolve("local:ink").Effective.Key);
        Assert.Throws<ThemeUnavailableException>(()=>launcher.Require("local:bad"));
        var content = MediaContent();
        Assert.False(content.ThemeOffers.Assemble(content.BuildMediaIndex(_=>false),root.ThemeDirectory(false)).CanSelect("local:ink"));
    }

    [Theory]
    [InlineData("free",true)]
    [InlineData("forced",false)]
    [InlineData(null,false)]
    public void C23_AdvancedBindingIsLockedUnlessAuthorOptsOut(string? mode,bool open)
    {
        var choices = Choices100("{\"default\":\"advanced:set:folio\"" + (mode == null ? "" : ",\"mode\":\""+mode+"\"")+"}",Pack98("set",Layout98));
        Assert.Equal(open,choices.CanSelect("original"));
        Assert.Equal("folio", choices.Resolve(null).Effective.Layout);
        Assert.Equal(open?"original":"advanced:set:folio",choices.Resolve("original").Effective.Key);
        Assert.Equal(open,choices.CanSelect("simple:book:ink"));
    }

    [Fact]
    public void C23_LimitedFallbackNeverEscapesToSystem()
    {
        var choices = Choices100("""{"default":"advanced:set:folio","mode":"limited","allowed":["advanced:set:folio","simple:book:ink"]}""");
        Assert.Equal("simple:book:ink", choices.Resolve("original").Effective.Key);
        Assert.Throws<ThemeUnavailableException>(()=>choices.Require("original"));
        Assert.Throws<ThemeUnavailableException>(()=>Choices100("""{"default":"advanced:set:folio","mode":"limited","allowed":["advanced:set:folio"]}""").Resolve(null));
    }

    [Fact]
    public void C23_MissingBoundOwnerCannotBeImpersonatedByLayoutId()
    {
        var choices = Choices100("""{"default":"advanced:set:folio"}""",Pack98("another",Layout98));
        Assert.Equal("advanced:set:folio", Assert.Throws<ThemeUnavailableException>(()=>choices.Resolve("advanced:another:folio")).Key);
    }

    [Fact]
    public void C23_BrokenCompanionStyleCannotSatisfyLockedAdvancedTheme()
    {
        var pack = Offer100(Pack98("set",Layout98),"""{"version":"1.0","themes":["""+
            Ink100.Replace("ink","folio").Replace("28","-100")+"]}");
        var choices = Choices100("""{"default":"advanced:set:folio"}""",pack);
        Assert.Equal(2, choices.Issues.Count);
        Assert.Throws<ThemeUnavailableException>(()=>choices.Resolve(null));
    }

    [Theory]
    [InlineData("""{"default":"original","mode":"hidden"}""")]
    [InlineData("""{"default":"original","mode":"limited"}""")]
    [InlineData("""{"default":"original","mode":"limited","allowed":["simple:book:ink"]}""")]
    [InlineData("""{"default":"original","mode":"limited","allowed":["original","original"]}""")]
    [InlineData("""{"default":"original","allowed":["original"]}""")]
    [InlineData("""{"default":"local:ink"}""")]
    [InlineData("""{"default":"simple:book:../ink"}""")]
    [InlineData("""{"default":"original","default":"original"}""")]
    [InlineData("""{"default":"original","script":"no"}""")]
    public void C23_StrictPolicyRejectsInvalidInput(string policy) =>
        Assert.Contains("ui-theme-selection.json", Assert.Throws<ContentLoadException>(()=>Choices100(policy)).Message);

    [Fact]
    public void C23_AddonCannotSetPolicyEvenWhenUnlocked()
    {
        var pack = Offer100(MediaPack("addon"),"""{"version":"1.0","policy":{"default":"original","mode":"free"}}""");
        Assert.Contains("主游戏",Assert.Throws<ContentLoadException>(()=>MediaContent(pack)).Message);
    }

    [Fact]
    public void C23_ProviderRequiresOwnParameterAndSelectionCapabilities()
    {
        var pack = Offer100(MediaPack("addon"),"""{"version":"1.0","themes":["""+Ink100.Replace("1.0","1.1")+"]}");
        Assert.Throws<ContentLoadException>(()=>MediaContent(pack with { EnableThemeSelection = false }));
        Assert.Throws<ContentLoadException>(()=>MediaContent(pack with { ThemeParameterVersion = null }));
        Assert.Throws<ContentLoadException>(()=>MediaContent(pack with { ThemeParameterVersion = new(1,0) }));
        Assert.Single(MediaContent(pack).Report.History("theme-selection","simple:addon:ink"));
    }

    [Theory]
    [InlineData("default",null)]
    [InlineData("original","original")]
    [InlineData("advanced:book:folio","advanced:book:folio")]
    public void C24_CommitPendingOnlyAfterSuccessfulActivation(string key,string? expected)
    {
        var old = new ThemePreference("local:mist",key,"session");
        var next = old.Confirm();
        Assert.Equal("local:mist",old.Selected);
        Assert.Equal(new ThemePreference(expected),next);
        Assert.Same(next,next.Confirm());
    }

    [Fact]
    public void C24_RepageDuringPunctuationKeepsClockAndFutureGlyphs()
    {
        var clock = new DialogueRhythm(ReadingPositions.FromParsed("甲，乙丁戊己"), true);
        clock.Begin(0,4,10,true);
        clock.Advance(.28);
        Assert.Equal(2,clock.Visible);
        double age=clock.Age(1);
        clock.Repage(1,3,10);
        clock.Repage(0,6,10);
        Assert.Equal(age,clock.Age(1));
        clock.Advance(.13);
        Assert.Equal(2,clock.Visible);
        clock.Advance(.02);
        Assert.Equal(3,clock.Visible);
        clock.Advance(.31);
        Assert.True(clock.Complete);
        Assert.Equal(6,clock.Visible);
        Assert.Throws<ArgumentOutOfRangeException>(()=>clock.Repage(0,4,10));
    }
}
