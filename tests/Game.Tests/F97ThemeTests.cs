using System.Text;
using Game.Content.Themes;
using Game.Tools;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Base97 = """
        {"global":{"normal":{"font":"builtin.ui","fontSize":24,"textColor":"#010101","background":"#102030","spacing":9}},
         "component.button":{"normal":{"fontSize":32},"hover":{"textColor":"#222222"},"pressed":{"textColor":"#333333"},
         "focus":{"borderWidth":3},"disabled":{"textColor":"#444444"}},
         "dialogue":{"normal":{"fontSize":34}},
         "dialogue.skip":{"normal":{"fontSize":35},"disabled":{"textColor":"#555555"}},
         "inventory:tab":{"selected":{"textColor":"#eeee00"},"hover":{"textColor":"#eeeeee"}},
         "inventory.grid":{"normal":{"rowHeight":225}},
         "inspector.card":{"pinned":{"borderWidth":6}}}
        """;

    private static byte[] Json97(string extra, string styles = Base97, string version = "1.1") =>
        Encoding.UTF8.GetBytes("{\"version\":\"" + version + "\",\"kind\":\"simple\",\"id\":\"paper\",\"scope\":\"game\",\"styles\":" +
            styles + (extra == "" ? "" : "," + extra) + "}");

    private static ThemeCascade Cascade97(string extra = "\"inheritance\":{\"gallery\":\"none\",\"battle\":[\"font\",\"textColor\"]}") =>
        new(new SimpleThemeImporter(ThemeScope.Game).Import(Json97(extra), "book.json"));

    [Fact]
    public void C13_BasicThemeIsSparseAndSourceIsTraceable()
    {
        var basic = new SimpleThemeImporter(ThemeScope.Game).Import(Json97("", version: "1.0"), "first");
        var rules = new ThemeCascade(basic);
        var style = rules.Resolve("inventory", "label");
        Assert.Equal(24, style.Number("fontSize"));
        Assert.Equal("first", style.Values["font"].Source);
        Assert.Equal("global", style.Values["font"].Target);
        Assert.Null(style.Number("spacing"));
        Assert.Null(style.Text("background"));
        Assert.Null(rules.Resolve("inventory", "grid").Number("rowHeight"));
        Assert.Equal(9, rules.Resolve("inventory", "grid").Number("spacing"));
        Assert.Equal(32, rules.Resolve("gallery", "button").Number("fontSize"));
    }

    [Theory]
    [InlineData("inventory", "button", "dialogue.skip")]
    [InlineData("inventory", "button", "inventory.grid")]
    [InlineData("launcher", "label", null)]
    [InlineData("global", "label", null)]
    [InlineData("gallery", "unknown", null)]
    [InlineData("inventory", "tab", "inventory:tab")]
    public void C13_RejectsMismatchedTargets(string page, string role, string? id) =>
        Assert.Throws<ArgumentException>(() => Cascade97().Resolve(page, role, id));

    [Fact]
    public void C14_PageInheritsOnlySelectedFieldsAndStillAcceptsLocalValues()
    {
        var theme = Cascade97();
        Assert.Empty(theme.Resolve("gallery", "button", state: VisualState.Hover).Values);
        var battle = theme.Resolve("battle", "button");
        Assert.Equal(["font", "textColor"], battle.Values.Keys.Order().ToArray());
        var grid = theme.Resolve("inventory", "grid", "inventory.grid");
        Assert.Equal(225, grid.Number("rowHeight"));
        Assert.Equal(9, grid.Number("spacing"));
        var local = Cascade97("\"inheritance\":{\"inventory\":\"none\"}").Resolve("inventory", "grid", "inventory.grid");
        Assert.Null(local.Number("spacing"));
        Assert.Equal(225, local.Number("rowHeight"));
    }

    [Fact]
    public void C14_RemovingOneLayerFallsBackByField()
    {
        var theme = Cascade97();
        Assert.Equal(35, theme.Resolve("dialogue", "button", "dialogue.skip").Number("fontSize"));
        Assert.Equal(34, theme.Resolve("dialogue", "button").Number("fontSize"));
        Assert.Equal(32, theme.Resolve("inventory", "button").Number("fontSize"));
        Assert.Equal(24, theme.Resolve("inventory", "label").Number("fontSize"));
        Assert.Equal("inventory:tab", theme.Resolve("inventory", "tab", state: VisualState.Selected).Values["textColor"].Target);
        Assert.Equal(6, theme.Resolve("inspector", "panel", "inspector.card", VisualState.Pinned).Number("borderWidth"));
    }

    [Theory]
    [InlineData("\"inheritance\":{\"library\":\"all\"}")]
    [InlineData("\"inheritance\":{\"global\":\"none\"}")]
    [InlineData("\"inheritance\":{\"inventory\":[]}")]
    [InlineData("\"inheritance\":{\"gallery\":[\"font\",\"font\"]}")]
    [InlineData("\"inheritance\":{\"inventory\":[\"private\"]}")]
    [InlineData("\"inheritance\":{\"inventory\":\"all\",\"inventory\":\"none\"}")]
    [InlineData("\"conditions\":{\"hp()<30\":{}}")]
    [InlineData("\"conditions\":{\"attention\":{\"global\":{\"normal\":{\"action\":\"pay\"}}}}")]
    [InlineData("\"feedback\":{\"global\":{\"normal\":{\"transitionMs\":1001}}}")]
    [InlineData("\"feedback\":{\"global\":{\"normal\":{\"transitionMs\":-1}}}")]
    [InlineData("\"feedback\":{\"global\":{\"normal\":{\"transitionMs\":2.5}}}")]
    [InlineData("\"feedback\":{\"component.button\":{\"hover\":{\"sound\":\"file.wav\"}}}")]
    public void C14_InvalidCascadeRetainsLastSnapshot(string extra)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var first = importer.Import(Json97("", version: "1.0"), "old");
        Assert.Throws<InvalidDataException>(() => importer.Import(Json97(extra), "bad"));
        Assert.Same(first, importer.Current);
    }

    [Fact]
    public void C14_ExtendedDocumentRequires11AndCanBeCheckedByAuthors()
    {
        var reader = new SimpleThemeImporter(ThemeScope.Game);
        Assert.Throws<InvalidDataException>(() => reader.Import(Json97("\"inheritance\":{\"inventory\":\"all\"}", version: "1.0"), "bad"));
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, ThemeCheck.Run(["check", "game", Path.Combine(AppContext.BaseDirectory, "ThemeExamples", "cascade.json")], output, error));
        Assert.Contains("simple 1.1 game paper", output.ToString());
    }

    [Fact]
    public void C15_StatePrecedenceIsIndependentOfJsonOrder()
    {
        var theme = Cascade97();
        var held = VisualState.Hover | VisualState.Pressed | VisualState.Focus;
        var active = theme.Resolve("dialogue", "button", "dialogue.skip", held);
        Assert.Equal("#333333", active.Text("textColor"));
        Assert.Equal(3, active.Number("borderWidth"));
        var disabled = theme.Resolve("dialogue", "button", "dialogue.skip", held | VisualState.Disabled);
        Assert.Equal(VisualState.Disabled, disabled.State);
        Assert.Equal("#555555", disabled.Text("textColor"));
        Assert.Null(disabled.Number("borderWidth"));
        var tab = theme.Resolve("inventory", "tab", state: VisualState.Selected | VisualState.Hover);
        Assert.Equal("#eeeeee", tab.Text("textColor"));
    }

    [Fact]
    public void C15_FlagsAreOrderedRevocableAndMotionIsOptional()
    {
        var theme = Cascade97("""
            "feedback":{"global":{"normal":{"transitionMs":200}}},
            "conditions":{"attention":{"battle:unit-bar":{"normal":{"tint":"#777777"}}},
               "low-health":{"battle:unit-bar":{"normal":{"tint":"#ee0000"}}}}
            """);
        var bar = theme.Resolve("battle", "unit-bar", flags: new HashSet<string> { "attention", "low-health" });
        Assert.Equal("attention", bar.Values["tint"].Condition);
        Assert.Equal("#777777", bar.Text("tint"));
        Assert.Equal(200, bar.Duration);
        Assert.Null(theme.Resolve("battle", "unit-bar").Text("tint"));
        Assert.Equal(0, theme.Resolve("battle", "unit-bar", reduceMotion: true).Duration);
        Assert.Equal(0, theme.Resolve("battle", "unit-bar", contrast: true).Duration);
    }

    [Fact]
    public void C15_CuePlaysOnlyOnEntryEvenWhenFocusIsAlreadyHeld()
    {
        var pack = Theme94(MediaPack("sound", """[{"kind":"audio","key":"audio/bell"},{"kind":"texture","key":"ui/paper"}]""",
            "audio/bell.wav", "art/ui/paper.png"), """
            "bell":{"kind":"sound","required":true,"expose":true,"key":"audio/bell"},
            "paper":{"kind":"image","required":true,"expose":true,"key":"ui/paper"}
            """);
        var index = MediaContent(pack).BuildMediaIndex(_ => false);
        var importer = new SimpleThemeImporter(ThemeScope.Game, index);
        const string feedback = """
            "feedback":{"component.button":{"focus":{"sound":"theme:ink:bell"},"pressed":{"sound":"theme:ink:bell"}}}
            """;
        var rules = new ThemeCascade(importer.Import(Json97(feedback), "cues"));
        var state = VisualState.Focus | VisualState.Pressed;
        var style = rules.Resolve("dialogue", "button", state: state);
        Assert.Equal("theme:ink:bell", style.EnterSound(VisualState.Focus));
        Assert.Null(style.EnterSound(state));
        Assert.Null(rules.Resolve("dialogue", "button", state: VisualState.Focus).EnterSound(state));
        Assert.Throws<InvalidDataException>(() => importer.Import(Json97(feedback.Replace(":bell", ":paper")), "bad"));
        Assert.Throws<InvalidDataException>(() => importer.Import(Json97(feedback.Replace("focus", "normal")), "bad"));
        Assert.Throws<InvalidDataException>(() => importer.Import(Json97(feedback,
            """{"component.avatar":{"normal":{"texture":"theme:ink:bell"}}}"""), "bad"));
        Assert.Same(rules.Theme, importer.Current);
    }
}
