using Game.Application;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Page99 = """
        [{"theme":"sale","page":"shop","version":"1.1","root":"book","nodes":{
          "book":{"kind":"column","children":["header","list","view","native","close"]},
          "header":{"kind":"rich","bind":{"label":{"if":"leaf:chosen","then":"leaf:title","else":"leaf:locked"}}},
          "list":{"kind":"collection"},
          "view":{"kind":"button","action":"open","bind":{"visible":"leaf:chosen",
            "enabled":{"if":"leaf:ready","then":true,"else":false},"reason":"leaf:locked",
            "hint":{"if":"leaf:ready","then":{"text":"leaf:help","delayMs":240},"else":null}}},
          "native":{"kind":"button","action":"native"},
          "close":{"kind":"button","action":"back"}}}]
        """;
    private const string Conditions99 = """
        [{"id":"chosen","contexts":["game"],"when":"input_bool('hasSelection')"},
         {"id":"ready","contexts":["game"],"when":"condition('leaf:chosen') and input_bool('canBuy')"}]
        """;
    private const string Texts99 = """
        [{"id":"title","contexts":["game"],"fallback":"商品","parts":[{"value":"input_text('selected')"}]},
         {"id":"locked","contexts":["game"],"fallback":"未开","parts":["暂不可用"]},
         {"id":"help","contexts":["game"],"fallback":"详情","parts":[{"text":"说明","term":"leaf:note:bill"}]},
         {"id":"explain","contexts":["game"],"defines":"note:bill","fallback":"查阅","parts":[{"value":"input_number('count')"}]}]
        """;

    private static ModContentInput PagePack99(string pages = Page99, string conditions = Conditions99, string texts = Texts99)
    {
        var pack = Pack98("leaf", pages);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "conditions.json"), conditions);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-texts.json"), texts);
        return pack with { EnablePageBindings = true, ConditionSource = new(true, [], new Dictionary<string, ReadingStateField>())
            { Buttons = true, Inspection = true, RichText = true } };
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void C19_PublicProjectionHasSeparateLabelsPermissionAndHints(bool selected, bool enabled)
    {
        var content = MediaContent(PagePack99());
        var session = new GameSession(new GameState(), content.Repository);
        var values = new Dictionary<string, ExpressionValue>
        {
            ["selected"] = ExpressionValue.FromString("[b]同名[/b]"),
            ["count"] = ExpressionValue.FromNumber(7),
            ["hasSelection"] = ExpressionValue.FromBoolean(selected),
            ["canBuy"] = ExpressionValue.FromBoolean(enabled)
        };
        var frame = session.Conditions.CapturePublicPage(values);
        values.Clear();
        var root = content.Themes.Page("sale","shop")!.Root.Children;
        var label = root[0].Binding!.Label!.Select(frame.Evaluate);
        Assert.Equal(selected ? "[b]同名[/b]" : "暂不可用", frame.BindText(label).Render(ReadingLayout.Body).PlainText);
        var button = root[2].Binding!;
        Assert.Equal(selected, button.Visible.Select(frame.Evaluate));
        Assert.Equal(enabled, button.Enabled.Select(frame.Evaluate));
        Assert.Equal("leaf:locked", button.Reason!.Select(frame.Evaluate));
        var hint = button.Hint!.Select(frame.Evaluate);
        if (!enabled) { Assert.Null(hint); return; }
        Assert.Equal(240, hint!.DelayMs);
        var help = (IInspectableText)frame.BindText(hint.Text);
        Assert.Equal("7", help.Describe(new("leaf","note","bill"))!.PlainText);
    }

    [Theory]
    [InlineData("input_number('price')")]
    [InlineData("input_text('count')")]
    [InlineData("input_number('attack')")]
    [InlineData("input_number('quantity')")]
    public void C19_NestedTermCannotReadPrivateOrWrongTypedFields(string expression)
    {
        var pack = PagePack99(texts: Texts99.Replace("input_number('count')", expression));
        Assert.Contains("ui-pages.json", Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }

    [Theory]
    [InlineData("has_input('price')")]
    [InlineData("input_bool('hidden')")]
    [InlineData("input_bool('selected')")]
    [InlineData("has_var('price')")]
    [InlineData("auto_save")]
    public void C19_RejectPrivateConditionsEvenBehindNestedFalseBranches(string expression)
    {
        var pack = PagePack99(conditions: Conditions99.Replace("input_bool('hasSelection')",expression));
        Assert.Contains("ui-pages.json",Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }

    [Theory]
    [InlineData("\"1.1\"","\"1.0\"")]
    [InlineData("\"native\"}","\"native\",\"bind\":{\"visible\":false}}")]
    [InlineData("\"back\"}","\"back\",\"bind\":{\"enabled\":false}}")]
    [InlineData("\"leaf:title\"","\"other:title\"")]
    [InlineData("\"leaf:help\"","\"leaf:missing\"")]
    [InlineData("\"delayMs\":240","\"price\":12")]
    [InlineData("\"delayMs\":240","\"delayMs\":-1")]
    [InlineData("\"visible\":","\"action\":\"pay\",\"visible\":")]
    [InlineData("\"visible\":","\"action\":{\"if\":\"leaf:ready\",\"then\":\"open\",\"else\":\"buy\"},\"visible\":")]
    [InlineData("\"visible\":","\"style\":\"price\",\"visible\":")]
    [InlineData("\"visible\":","\"preview\":\"price\",\"visible\":")]
    [InlineData("\"visible\":","\"enabled\":true,\"visible\":")]
    public void C19_InvalidBindingsCannotReplaceAPage(string before, string after)
    {
        var pack = PagePack99(Page99.Replace(before,after));
        Assert.Contains("ui-pages.json",Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
    }

    [Theory]
    [InlineData("buttons")]
    [InlineData("conditions")]
    [InlineData("text")]
    [InlineData("inspection")]
    [InlineData("version")]
    public void C19_BindingsRequireExplicitCapabilities(string missing)
    {
        var p = PagePack99();
        var addon = p with {EnablePageBindings = missing != "version", ConditionSource = p.ConditionSource! with
            { Required = missing != "conditions", RichText = missing != "text", Inspection = missing != "inspection",
                Buttons = missing != "buttons" }};
        Assert.Throws<ContentLoadException>(() => MediaContent(addon));
    }

    [Fact]
    public void C20_PublicFramesExpireWhenTheSessionRetires()
    {
        var c = MediaContent(PagePack99());
        var session = new GameSession(new GameState(), c.Repository);
        var frame = session.Conditions.CapturePublicPage(new Dictionary<string,ExpressionValue>
            { ["hasSelection"] = ExpressionValue.FromBoolean(true) });
        Assert.True(frame.Evaluate("leaf:chosen"));
        Assert.False(frame.TryEvaluate("leaf:ready",out _,out _));
        session.Retire();
        Assert.False(frame.IsCurrent);
        Assert.False(frame.TryEvaluate("leaf:chosen",out _,out _));
    }

    private static string Widget99(string extra) => Page99.Replace("\"header\",\"list\"","\"diagram\",\"list\"")
        .Replace("\"header\":{","\"diagram\":{\"kind\":\"widget\",\"capability\":\"meridian.drag\""+extra+"},\"header\":{");

    [Fact]
    public void C21_UnsupportedWidgetUsesValidatedLayoutAndReportsFallback()
    {
        var c = MediaContent(PagePack99(Widget99(",\"fallback\":\"header\"")));
        Assert.Equal("rich", c.Themes.Pages.Single().Root.Children[0].Kind);
        Assert.Contains(c.Report.Warnings,w=>w.Message.Contains("meridian.drag") && w.Message.Contains("header"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(",\"fallback\":\"missing\"")]
    [InlineData(",\"fallback\":\"diagram\"")]
    [InlineData(",\"fallback\":\"list\"")]
    [InlineData(",\"fallback\":\"header\",\"code\":\"run\"")]
    [InlineData(",\"fallback\":\"header\",\"action\":\"open\"")]
    public void C21_MissingCircularSharedAndExecutableFallbacksFail(string extra) =>
        Assert.Contains("ui-pages.json",Assert.Throws<ContentLoadException>(() => MediaContent(PagePack99(Widget99(extra)))).Message);
}
