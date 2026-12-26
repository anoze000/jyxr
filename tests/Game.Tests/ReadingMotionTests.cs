using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Serialization;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModManifest MotionManifest() => ReadingManifest() with
    {
        Capabilities = [new("ui.rich-text", "1.0"), new("ui.conditions", "1.0"),
            new("state.scoped", "1.0"), new("ui.text-motion", "1.0")]
    };

    private const string MotionRow = """
        {"id":"call","contexts":["title","game"],"punctuation":true,"fallback":"问路","parts":[
          {"if":"leaf:open","then":[{"text":"船家，","motion":"tremble","style":"warning"}],"else":["走吧。"]},
          {"value":"input_text('name')","motion":"sway"},
          {"term":"leaf:place:bank","text":"岸","motion":"whisper","optional":true},
          {"text":"到了。","motion":"fade"}],
          "locales":{"en":[{"text":"Stop.","motion":"fade"}]}}
        """;

    [Theory]
    [InlineData(ReadingLayout.Body, true)]
    [InlineData(ReadingLayout.Hint, false)]
    [InlineData(ReadingLayout.Label, false)]
    public void Motion70_OnlyBodyWaitsAndInputCannotRequestEffects(ReadingLayout layout, bool waits)
    {
        var s = ReadSession(RichPack(MotionRow, manifest: MotionManifest()));
        var args = new Dictionary<string, ExpressionValue> { ["name"] = ExpressionValue.FromString("[shake]客[/shake]") };
        var binding = s.Conditions.Capture(ReadingContext.Game, args).BindText("leaf:call");
        var line = binding.Render(layout, "zh_CN");
        Assert.Equal("船家，[shake]客[/shake]岸到了。", line.PlainText);
        Assert.Equal(waits, line.Punctuation);
        Assert.Equal(ReadingStyle.Warning, line.Runs[0].Style);
        Assert.Equal(new[] { GlyphMotion.Tremble, GlyphMotion.Sway, GlyphMotion.Whisper, GlyphMotion.Fade },
            line.Runs.Select(r => r.Motion));
        Assert.Null(line.Runs[2].Term);
        Assert.Equal(GlyphMotion.Fade, Assert.Single(binding.Render(layout, "en-US").Runs).Motion);
    }

    [Fact]
    public void Motion70_FallbackAndOmittedFieldsStayStatic()
    {
        var s = ReadSession(RichPack(MotionRow, manifest: MotionManifest()));
        var line = s.Conditions.Capture(ReadingContext.Title).BindText("leaf:call").Render(ReadingLayout.Body);
        Assert.NotNull(line.Diagnostic);
        Assert.Equal("问路", line.PlainText);
        Assert.False(line.Punctuation);
        Assert.Equal(GlyphMotion.None, Assert.Single(line.Runs).Motion);
        var old = ReadSession(RichPack(Invitation)).Conditions.Capture(ReadingContext.Title)
            .BindText("leaf:pierInfo").Render(ReadingLayout.Body);
        Assert.False(old.Punctuation);
        Assert.Equal(GlyphMotion.None, Assert.Single(old.Runs).Motion);
    }

    [Theory]
    [InlineData("""{"motion":"script","text":"客"}""")]
    [InlineData("""{"motion":"sway","br":true}""")]
    [InlineData("""{"motion":"fade","text":"舟","icon":"boat","optional":true}""")]
    [InlineData("""{"motion":"fade","motion":"sway","text":"客"}""")]
    [InlineData("""{"motion":123,"text":"客"}""")]
    [InlineData("""{"if":"leaf:open","then":["客"],"else":[{"text":"？","motion":"unknown"}]}""")]
    public void Motion70_InvalidAndUnreachablePartsRejectPack(string part)
    {
        var row = $$$"""
            {"id":"bad","contexts":["game"],"fallback":"客","parts":["好"],"locales":{"en":[{{{part}}}]}}
            """;
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(RichPack(row, manifest: MotionManifest())));
        Assert.Contains("leaf/data/reading-texts.json", error.Message);
        Assert.Contains("locales", error.Message);
    }

    [Theory]
    [InlineData("""{"id":"x","contexts":["game"],"fallback":"客","parts":[{"text":"客","motion":"sway"}]}""")]
    [InlineData("""{"id":"x","contexts":["game"],"fallback":"客","parts":["客"],"punctuation":true}""")]
    public void Motion70_OnlyRequiredLocalDeclarationGrantsPermission(string row)
    {
        var optional = MotionManifest() with
        {
            Capabilities = [new("ui.rich-text","1.0"), new("ui.conditions","1.0"), new("state.scoped","1.0"),
                new("ui.text-motion","1.0",true)]
        };
        Assert.Contains("ui.text-motion", Assert.Throws<ContentLoadException>(() => MediaContent(RichPack(row))).Message);
        Assert.Contains("ui.text-motion", Assert.Throws<ContentLoadException>(() =>
            MediaContent(RichPack(row, manifest: optional))).Message);
    }

    [Fact]
    public void Motion70_PunctuationMustBeBoolean()
    {
        var bad = RichPack(MotionRow.Replace("true", "10"), manifest: MotionManifest());
        Assert.Contains("punctuation", Assert.Throws<ContentLoadException>(() => MediaContent(bad)).Message);
    }
}

public sealed class ReadingMotionTests
{
    private static DialogueRhythm Start(string text, bool punctuation = true)
    {
        var positions = new ReadingPositions(new(ReadingLayout.Body, [new(text)], "zh"));
        var clock = new DialogueRhythm(positions, punctuation);
        clock.Begin(0, positions.Length, 10, true);
        return clock;
    }

    [Theory]
    [InlineData("好，走", .42)]
    [InlineData("好。走", .6)]
    [InlineData("好……？！走", .9)]
    [InlineData("好。”走", .7)]
    [InlineData("好\n走", .6)]
    [InlineData("3.5", .3)]
    [InlineData("1,2", .3)]
    [InlineData("𠮷e\u0301好", .3)]
    public void Motion70_OnePausePerGroupAndNoExtraTickForQuotes(string text, double end)
    {
        var clock = Start(text);
        clock.Advance(end - .001);
        Assert.False(clock.Complete);
        clock.Advance(.002);
        Assert.True(clock.Complete);
        Assert.Equal(ReadingPositions.ForDisplay(text).EnumerateRunes().Count(), clock.Visible);
    }

    [Fact]
    public void Motion70_FinishOnlyCurrentPageAndRebaseFade()
    {
        var clock = Start("甲，乙丙丁。");
        clock.Begin(0, 3, 10, true);
        clock.Advance(.201);
        Assert.Equal(2, clock.Visible);
        clock.Finish();
        Assert.Equal(3, clock.Visible);
        Assert.True(clock.Age(2) > .28);
        clock.Begin(3, 6, 10, true);
        Assert.Equal(3, clock.Visible);
        clock.Advance(.01);
        Assert.Equal(4, clock.Visible);
        Assert.True(clock.Age(3) < .28);
        clock.Advance(100);
        Assert.True(clock.Complete);
    }

    [Fact]
    public void Motion70_ReflowKeepsReadTextAndDoesNotReplayIt()
    {
        var clock = Start("甲乙。丙丁");
        clock.Advance(.31);
        int shown = clock.Visible;
        Assert.Equal(3, shown);
        clock.Begin(1, 5, 5, true, shown);
        Assert.Equal(3, clock.Visible);
        Assert.True(clock.Age(2) >= .28);
        clock.Advance(.19);
        Assert.Equal(3, clock.Visible);
        clock.Advance(.02);
        Assert.Equal(4, clock.Visible);
        clock.Begin(1, 5, 5, false);
        Assert.True(clock.Complete);
        Assert.Equal(5, clock.Visible);
    }

    [Fact]
    public void Motion70_DisablePauseAndFrameRateIndependence()
    {
        var plain = Start("甲。乙", false);
        plain.Advance(.31);
        Assert.True(plain.Complete);
        var fast = Start("甲。乙");
        var slow = Start("甲。乙");
        for (int i = 0; i < 31; i++) fast.Advance(.01);
        slow.Advance(.31);
        Assert.Equal(2, slow.Visible);
        Assert.Equal(slow.Visible, fast.Visible);
        slow.Advance(double.NaN);
        slow.Advance(-1);
        Assert.Equal(2, slow.Visible);
    }

    [Theory]
    [InlineData(GlyphMotion.Tremble)]
    [InlineData(GlyphMotion.Sway)]
    [InlineData(GlyphMotion.Fade)]
    [InlineData(GlyphMotion.Whisper)]
    public void Motion70_PerEffectMuteReductionAndDeterminism(GlyphMotion kind)
    {
        var normal = new ReadingMotion();
        var reduced = normal with { Reduced = true };
        var off = normal with { Fade = false, Tremble = false, Sway = false, Whisper = false };
        var pose = normal.Sample(kind, .071, 4);
        Assert.Equal(pose, normal.Sample(kind, .071, 4));
        Assert.Equal(GlyphPose.Still, off.Sample(kind, .071, 4));
        static float Strength(GlyphPose p) => Math.Abs(p.X) + Math.Abs(p.Y) + 1 - p.Opacity + p.Glow;
        Assert.True(Strength(reduced.Sample(kind, .071, 4)) < Strength(pose));
        Assert.InRange(pose.Opacity, .2f, 1);
        Assert.InRange(Math.Abs(pose.Y), 0, 3);
    }

    [Fact]
    public void Motion70_AutoWaitsForLastFadeOnThisPageOnly()
    {
        var line = new ReadingLine(ReadingLayout.Body, [new("好", Motion: GlyphMotion.Fade), new("了"),
            new("。"), new("𠮷", Motion: GlyphMotion.Fade)], "zh");
        var clock = new DialogueRhythm(new ReadingPositions(line), false);
        clock.Begin(0, 1, 10, false);
        clock.Advance(.1);
        Assert.InRange(clock.RemainingFadeMs, 179, 181);
        clock.Begin(1, 3, 10, false);
        Assert.Equal(0, clock.RemainingFadeMs);
        clock.Begin(3, 4, 10, true);
        clock.Finish();
        Assert.Equal(0, clock.RemainingFadeMs);
    }

    [Fact]
    public void Motion70_OldSettingsAndIndependentOverridesRoundTrip()
    {
        var old = JsonSerializer.Deserialize<ReadingPreferences>("""{"DelayMs":750}""", GameJson.Default)!.Normalize();
        Assert.Equal(new ReadingMotion(), old.Motion);
        var current = old with { Motion = new() { Reduced = true, Fade = false, Punctuation = false } };
        var saved = JsonSerializer.Serialize(current, GameJson.Default);
        Assert.Equal(current, JsonSerializer.Deserialize<ReadingPreferences>(saved, GameJson.Default)!.Normalize());
        Assert.True(current.Motion.Enabled(GlyphMotion.Sway));
        Assert.False(current.Motion.Enabled(GlyphMotion.Fade));
    }
}
