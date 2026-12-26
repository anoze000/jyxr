using System.Text;
using System.Text.Json;
using Game.Application.Mods;
using Game.Content.Themes;
using Game.Tools;

namespace Game.Tests;

public sealed class ThemeParameterTests
{
    private static string Example(string name) => Path.Combine(AppContext.BaseDirectory, "ThemeExamples", name + ".json");
    private const string Header = """{"kind":"simple","version":"1.0","id":"ink","scope":"game","styles":""";
    private static byte[] Wrap(string styles) => Encoding.UTF8.GetBytes(Header + styles + "}");

    [Theory]
    [InlineData("one-button", "game", "ink.start", 1)]
    [InlineData("reading", "game", "ink.reading", 8)]
    [InlineData("builtins", "game", "ink.brush", 4)]
    [InlineData("launcher", "launcher", "ink.library", 4)]
    public void C04_CheckRealFiles(string file, string scope, string id, int count)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, ThemeCheck.Run(["check", scope, Example(file)], output, error));
        Assert.Equal("", error.ToString());
        Assert.Contains($"simple 1.0 {scope} {id}：{count} 项参数", output.ToString());
    }

    [Fact]
    public void C04_OverridesAreSparseStableAndReplaceable()
    {
        var game = new SimpleThemeImporter(ThemeScope.Game);
        var launcher = new SimpleThemeImporter(ThemeScope.Launcher);
        var first = game.ImportFile(Example("one-button"));
        var library = launcher.ImportFile(Example("launcher"));
        Assert.True(first.TryGet("title.start", "normal", "fontSize", out var size));
        Assert.Equal(56, size.GetInt32());
        Assert.False(first.TryGet("title.load", "normal", "fontSize", out _));
        Assert.False(first.TryGet("title.start", "hover", "fontSize", out _));
        Assert.Throws<InvalidDataException>(() => launcher.ImportFile(Example("one-button")));
        var second = game.ImportFile(Example("reading"));
        Assert.False(second.TryGet("title.start", "normal", "fontSize", out _));
        Assert.True(second.TryGet("inspector.card", "pinned", "borderColor", out var color));
        Assert.Equal("#F1BE64", color.GetString());
        Assert.True(second.TryGet("inventory.grid", "normal", "rowHeight", out var height));
        Assert.Equal(196, height.GetInt32());
        Assert.True(second.TryGet("choice:ink-button", "disabled", "textColor", out _));
        var independent = Encoding.UTF8.GetPreamble().Concat(Wrap(
            """{"title.load":{"normal":{"fontSize":48}},"title.start":{"normal":{"fontSize":56}}}""")).ToArray();
        var third = game.Import(independent, "reordered.json");
        Array.Clear(independent);
        Assert.True(third.TryGet("title.start", "normal", "fontSize", out var stable));
        Assert.Equal(size.GetInt32(), stable.GetInt32());
        Assert.Equal("ink.start", first.Id);
        game.Reset();
        Assert.Null(game.Current);
        Assert.Same(library, launcher.Current);
    }

    [Fact]
    public void C04_CatalogAndLookupMatchTheEmbeddedContract()
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        Assert.Equal(0, ThemeCheck.Run(["catalog"], output, error));
        using var json = JsonDocument.Parse(output.ToString());
        Assert.True(JsonElement.DeepEquals(ThemeCatalog.Document, json.RootElement));
        output.GetStringBuilder().Clear();
        Assert.Equal(0, ThemeCheck.Run(["show", "game", "title.start"], output, error));
        using var show = JsonDocument.Parse(output.ToString());
        var item = show.RootElement;
        Assert.Equal(60, item.GetProperty("target").GetProperty("baseline").GetProperty("fontSize").GetInt32());
        Assert.Equal("inherit", item.GetProperty("fallback").GetString());
        Assert.Equal("texture", item.GetProperty("resources").GetProperty("builtin.ink").GetString());
        Assert.False(item.GetProperty("resources").TryGetProperty("builtin.seal", out _));
        Assert.Equal(1, ThemeCheck.Run(["show", "launcher", "title.start"], output, error));
        Assert.Equal(1, ThemeCheck.Run(["check", "game", Example("launcher")], output, error));
        Assert.Contains("$.scope", error.ToString());
        Assert.Equal(2, ThemeCheck.Run(["check", "shared", Example("launcher")], output, error));
    }

    [Fact]
    public void C04_EveryPublishedSelectorAndBaselineIsImportableInItsScope()
    {
        var catalog = ThemeCatalog.Document;
        var targets = catalog.GetProperty("targets");
        foreach (var scope in new[] { ThemeScope.Launcher, ThemeScope.Game })
        {
            var importer = new SimpleThemeImporter(scope);
            var styles = new Dictionary<string, object>();
            foreach (var item in targets.EnumerateObject())
            {
                var owner = item.Value.GetProperty("scope").GetString();
                Assert.Contains(owner, new[] { "shared", "launcher", "game" });
                if (owner != "shared" && owner != ThemeCatalog.ScopeName(scope)) continue;
                var level = item.Value.GetProperty("level").GetString();
                Assert.Contains(level, new[] { "global", "component", "page", "pageComponent", "control" });
                if (level is "control" or "pageComponent")
                {
                    var parts = item.Name.Split(level == "control" ? '.' : ':');
                    Assert.True(ThemeCatalog.TryTarget(parts[0], scope, out var page));
                    Assert.Equal("page", page.GetProperty("level").GetString());
                    if (level == "pageComponent")
                    {
                        Assert.True(ThemeCatalog.TryTarget("component." + parts[1], scope, out var component));
                        Assert.Equal(component.GetProperty("profile").GetString(), item.Value.GetProperty("profile").GetString());
                    }
                }
                var states = new Dictionary<string, Dictionary<string, object>>();
                foreach (var state in ThemeCatalog.States(item.Value).EnumerateObject())
                {
                    var values = new Dictionary<string, object>();
                    foreach (var key in state.Value.EnumerateArray())
                    {
                        var rule = catalog.GetProperty("parameters").GetProperty(key.GetString()!);
                        values.Add(key.GetString()!, rule.GetProperty("type").GetString() switch
                        {
                            "font" => "builtin.ui",
                            "texture" => scope == ThemeScope.Game ? "builtin.ink" : "builtin.seal",
                            "integer" => rule.GetProperty("min").GetInt32(),
                            "color" => "#aABB55CC",
                            _ => throw new InvalidDataException(key.GetString())
                        });
                    }
                    states.Add(state.Name, values);
                }
                if (item.Value.TryGetProperty("baseline", out var baseline))
                    foreach (var pair in baseline.EnumerateObject())
                        states["normal"][pair.Name] = pair.Value;
                styles.Add(item.Name, states);
            }
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new { version = "1.0", id = "all", kind = "simple",
                scope = ThemeCatalog.ScopeName(scope), styles });
            var snapshot = importer.Import(bytes, "catalog.json");
            Assert.Equal(styles.Count, snapshot.Document.GetProperty("styles").EnumerateObject().Count());
        }
    }

    [Fact]
    public void C04_NumericRangesAreInclusiveAndRejectAdjacentIntegers()
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        foreach (var rule in ThemeCatalog.Document.GetProperty("parameters").EnumerateObject())
        {
            if (!rule.Value.GetProperty("type").ValueEquals("integer")) continue;
            var target = ThemeCatalog.Document.GetProperty("targets").EnumerateObject().First(t =>
                !t.Value.GetProperty("scope").ValueEquals("launcher") &&
                ThemeCatalog.States(t.Value).GetProperty("normal").EnumerateArray().Any(p => p.ValueEquals(rule.Name)));
            byte[] Input(int n) => Wrap("{\"" + target.Name + "\":{\"normal\":{\"" + rule.Name + "\":" + n + "}}}");
            int min = rule.Value.GetProperty("min").GetInt32(), max = rule.Value.GetProperty("max").GetInt32();
            importer.Import(Input(min), "min");
            var valid = importer.Import(Input(max), "max");
            Assert.Throws<InvalidDataException>(() => importer.Import(Input(min - 1), "small"));
            Assert.Throws<InvalidDataException>(() => importer.Import(Input(max + 1), "large"));
            Assert.Same(valid, importer.Current);
        }
    }

    [Theory]
    [InlineData("""{"fontSize":101}""", "整数")]
    [InlineData("""{"fontSize":"60"}""", "整数")]
    [InlineData("""{"fontSize":60.5}""", "整数")]
    [InlineData("""{"fontSize":true}""", "整数")]
    [InlineData("""{"fontSize":null}""", "整数")]
    [InlineData("""{"fontSize":50,"font\u0053ize":60}""", "重复字段")]
    [InlineData("""{"textColor":"#0ZZ001"}""", "颜色")]
    [InlineData("""{"FontSize":36}""", "未开放")]
    [InlineData("""{"rowHeight":100}""", "未开放")]
    public void C04_InvalidLastValuePreservesTheWholePreviousDocument(string fields, string reason)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var ok = importer.ImportFile(Example("builtins"));
        var bytes = Wrap("""{"title.music":{"normal":{"fontSize":38}},"title.start":{"normal":""" + fields + "}}");
        var ex = Assert.Throws<InvalidDataException>(() => importer.Import(bytes, "bad.json"));
        Assert.Contains("bad.json $.styles['title.start'].normal", ex.Message);
        Assert.Contains(reason, ex.Message);
        Assert.Same(ok, importer.Current);
    }

    [Theory]
    [InlineData("""{"version":"1.1","kind":"simple","id":"x","scope":"game","styles":{}}""", "$.version")]
    [InlineData("""{"version":"1.0","version":"1.0"}""", "重复字段")]
    [InlineData("""{"version":"1.0","kind":"simple","scope":"game","id":"../bad"}""", "$.id")]
    [InlineData("""{"version":"1.0","kind":"simple","scope":"game","id":"good"}""", "$.styles")]
    [InlineData("""{"version":"1.0","kind":"simple","scope":"game","id":"good","styles":{}}""", "不能为空")]
    [InlineData("""{"kind":"simple",}""", "JSON")]
    [InlineData("""{}{}""", "JSON")]
    [InlineData("[]", "对象")]
    public void C04_RejectsInvalidDocument(string input, string diagnostic)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var valid = importer.ImportFile(Example("one-button"));
        var ex = Assert.Throws<InvalidDataException>(() => importer.Import(Encoding.UTF8.GetBytes(input), "broken"));
        Assert.Contains(diagnostic, ex.Message);
        Assert.Same(valid, importer.Current);
    }

    [Theory]
    [InlineData("""{"启程":{"normal":{"fontSize":40}}}""", "未公开")]
    [InlineData("""{"啟程":{"normal":{"fontSize":40}}}""", "未公开")]
    [InlineData("""{"VBoxContainer/StartButton":{"normal":{"fontSize":40}}}""", "未公开")]
    [InlineData("""{"launcher.start":{"normal":{"fontSize":40}}}""", "未公开")]
    [InlineData("""{"title.start":{},"title.start":{}}""", "不能为空")]
    [InlineData("""{"title.start":{"normal":{"fontSize":40},"normal":{}}}""", "重复字段")]
    [InlineData("""{"title.start":{"normal":{"fontSize":40}},"title.start":{}}""", "重复字段")]
    [InlineData("""{"inspector.card":{"hover":{"padding":3}}}""", "没有此状态")]
    [InlineData("""{"inspector.card":{"pinned":{"padding":3}}}""", "未开放")]
    public void C04_SelectorsAreScopedAndNeverLookedUpByCaptionOrPath(string input, string diagnostic)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var ex = Assert.Throws<InvalidDataException>(() => importer.Import(Wrap(input), "selector"));
        Assert.Contains(diagnostic, ex.Message);
        Assert.Null(importer.Current);
    }

    [Theory]
    [InlineData("""{"texture":"art/new.png"}""", "texture")]
    [InlineData("""{"texture":"res://assets/art/misc/moji2.png"}""", "texture")]
    [InlineData("""{"texture":"builtin.private"}""", "texture")]
    [InlineData("""{"texture":"builtin.seal"}""", "texture")]
    [InlineData("""{"texture":"builtin.ui"}""", "texture")]
    [InlineData("""{"texture":{"file":"art/other.png"}}""", "texture")]
    [InlineData("""{"font":"display.ttf"}""", "font")]
    [InlineData("""{"font":"builtin.ink"}""", "font")]
    [InlineData("""{"font":{"source":"builtin.ui","script":"custom"}}""", "font")]
    [InlineData("""{"layout":{"children":[]}}""", "layout")]
    [InlineData("""{"action":"start"}""", "action")]
    [InlineData("""{"script":"custom.cs"}""", "script")]
    [InlineData("""{"if":"true"}""", "if")]
    [InlineData("""{"textColor":"run()"}""", "textColor")]
    public void C05_RejectsStructuralAndResourcePayloadsInsideSimpleParameters(string fields, string key)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var ok = importer.ImportFile(Example("builtins"));
        var ex = Assert.Throws<InvalidDataException>(() => importer.Import(
            Wrap("""{"title.music":{"normal":""" + fields + "}}"), "mixed.json"));
        Assert.Contains("mixed.json $.styles['title.music'].normal." + key, ex.Message);
        Assert.Same(ok, importer.Current);
    }

    [Theory]
    [InlineData("""{"kind":"advanced","version":"1.0"}""", "simple")]
    [InlineData("""{"kind":"simple","files":["font.otf"]}""", "files")]
    [InlineData("""{"kind":"simple","packs":["skin.pck"]}""", "packs")]
    [InlineData("""{"kind":"simple","assemblies":["custom.dll"]}""", "assemblies")]
    [InlineData("""{"kind":"simple","resources":{"builtin.ink":"fake"}}""", "resources")]
    [InlineData("""{"kind":"simple","capabilities":["ui.code"]}""", "capabilities")]
    public void C05_NoPackageOrTypeEscalation(string input, string reason)
    {
        var importer = new SimpleThemeImporter(ThemeScope.Launcher);
        var ex = Assert.Throws<InvalidDataException>(() => importer.Import(Encoding.UTF8.GetBytes(input), "package"));
        Assert.Contains(reason, ex.Message);
        Assert.Contains("MOD", ex.Message);
        Assert.Null(importer.Current);
    }

    [Fact]
    public void C05_FailedReadCannotReplaceAValidTheme()
    {
        var importer = new SimpleThemeImporter(ThemeScope.Game);
        var ok = importer.ImportFile(Example("one-button"));
        Assert.Throws<InvalidDataException>(() => importer.Import(new byte[256 * 1024 + 1], "oversized"));
        Assert.Throws<InvalidDataException>(() => importer.Import(new byte[] { 0xff, 0x00 }, "invalid"));
        Assert.Throws<FileNotFoundException>(() => importer.ImportFile(Example("does-not-exist")));
        Assert.Same(ok, importer.Current);
    }

    [Fact]
    public void C05_F50NegotiatesOnlyTheParameterContractAndRetainsLegacyTitleStyle()
    {
        var root = new ProjectDataRoot(AppContext.BaseDirectory);
        var main = new ModContext(root, "main", new("main", "main", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
            { TitleStyle = new() { FontSize = 47 } });
        main.Manifest.Validate();
        var old = new ModLoadout(main, []);
        Assert.False(old.Capabilities.Supports(ModCapabilities.ThemeParameters));
        Assert.Equal(ModCapabilities.ThemeParameters, ThemeCatalog.Document.GetProperty("capability").GetString());
        ModLoadout With(string key, string version, bool optional = false)
        {
            var pack = new ModContext(root, "skin", new("skin", "skin", "1", ModType.Addon, SaveImpact.None, Dependencies: ["main"])
                { Capabilities = [new(key, version, optional)] });
            pack.Manifest.Validate();
            return new ModLoadout(main, [pack]);
        }
        var selection = With(ModCapabilities.ThemeParameters, ThemeCatalog.Version);
        Assert.True(selection.Capabilities.Supports(ModCapabilities.ThemeParameters, ThemeCatalog.Version));
        Assert.Same(old.TitleStyle, selection.TitleStyle);
        Assert.Null(selection.TitleMenu);
        Assert.Throws<InvalidOperationException>(() => With(ModCapabilities.ThemeParameters, "2.0"));
        Assert.Throws<InvalidOperationException>(() => With("ui.theme-code", "1.0"));
        var skipped = With("ui.theme-code", "1.0", true);
        Assert.Single(skipped.Capabilities.Warnings);
        Assert.False(skipped.Capabilities.Supports("ui.theme-code"));
    }
}
