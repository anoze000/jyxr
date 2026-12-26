using System.Text.Json;
using Game.Core.Definitions;
using Game.Core.Serialization;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed class ReadingPreferencesTests
{
    [Fact]
    public void Preview69_OldAndPartialPreferencesInheritTheme()
    {
        var p = JsonSerializer.Deserialize<ReadingPreferences>("""{"Body":{"Size":36}}""", GameJson.Default)!.Normalize();
        Assert.Equal(new ReadingMetrics(36), p.Body);
        Assert.Equal(new ReadingMetrics(), p.Option);
        Assert.Equal(new ReadingMetrics(), p.Hint);
        Assert.Equal(CheckDisclosure.Band, p.Detail);
        Assert.Null(p.CharactersPerSecond);
        Assert.Equal(InspectionGesture.Pin, p.Match('T', false));
        Assert.Equal(InspectionGesture.Continuous, p.Match('T', true));
    }

    [Fact]
    public void Preview69_InvalidFieldsPreserveUnrelatedChoices()
    {
        var p = new ReadingPreferences
        {
            Body = null!, Option = new(90, 24), Hint = new(16, -7), DelayMs = -1,
            CharactersPerSecond = 1000, Palette = ReadingPalette.Contrast, Hover = (HoverTiming)19,
            Detail = (CheckDisclosure)12, Pin = null!
        }.Normalize();
        Assert.Equal(ReadingPreferences.Default with
        {
            Hint = new(16), Option = new(Gap: 24), Palette = ReadingPalette.Contrast
        }, p);
    }

    [Theory]
    [InlineData("Q","Q")]
    [InlineData("Shift+K","Shift+K")]
    [InlineData("Esc","S")]
    [InlineData("1","S")]
    [InlineData("Q","Alt+Q")]
    [InlineData("Q","Shift+")]
    public void Preview69_ConflictsDoNotStealNavigation(string pin, string mode)
    {
        var p = new ReadingPreferences { Pin = pin, Continuous = mode };
        Assert.False(p.KeysValid);
        Assert.Equal(InspectionGesture.None, p.Match('Q', false));
        Assert.Equal(ReadingPreferences.Default, p.Normalize());
    }

    [Fact]
    public void Preview69_ExactModifiersAndRoundTrip()
    {
        var p = new ReadingPreferences
        {
            Body = new(64, 0), Hint = new(24, 10), Option = new(32, 8), CharactersPerSecond = 1,
            Pin = "Shift+J", Continuous = "J", Hover = HoverTiming.Manual, Detail = CheckDisclosure.Exact
        };
        var json = JsonSerializer.Serialize(p, GameJson.Default);
        Assert.Equal(p, JsonSerializer.Deserialize<ReadingPreferences>(json, GameJson.Default)!.Normalize());
        Assert.Equal(InspectionGesture.Continuous, p.Match('J', false));
        Assert.Equal(InspectionGesture.Pin, p.Match('J', true));
        Assert.Equal(InspectionGesture.None, p.Match('T', true));
    }

    private static InspectionTarget Word(int? delay) => new(new("x", "word", "key"), null, "渡",
        new(delay), () => new(ReadingLayout.Hint, [new("渡船")], ""));

    [Theory]
    [InlineData(HoverTiming.Authored, 675, 675)]
    [InlineData(HoverTiming.Delayed, 0, 300)]
    [InlineData(HoverTiming.Immediate, 675, 0)]
    public void Preview69_AutomaticHoverThreshold(HoverTiming mode, int authored, int actual)
    {
        var state = new ReadingInspector();
        state.Configure(new() { Hover = mode, DelayMs = 300 });
        state.Hover(Word(authored));
        if (actual > 0) state.Advance(actual - 1);
        Assert.Empty(state.Layers);
        state.Advance(1);
        Assert.Single(state.Layers);
    }

    [Theory]
    [InlineData(HoverTiming.Immediate, null)]
    [InlineData(HoverTiming.Delayed, null)]
    [InlineData(HoverTiming.Manual, 0)]
    public void Preview69_ManualOnlyWinsAndKeepsPin(HoverTiming mode, int? authored)
    {
        var state = new ReadingInspector();
        var word = Word(authored);
        state.Hover(word);
        state.Configure(new() { Hover = mode });
        state.Hover(word);
        state.Advance(4000);
        Assert.Empty(state.Layers);
        state.Inspect(word, true);
        Assert.True(Assert.Single(state.Layers).Pinned);
    }

    [Theory]
    [InlineData("e\u0301", 2)]
    [InlineData("𠮷", 1)]
    [InlineData("👩‍🚀", 3)]
    [InlineData("🇨🇳", 2)]
    [InlineData("葛\U000E0100", 2)]
    public void Preview69_ClusterBoundariesAndIconAcrossPages(string name, int scalars)
    {
        var map = new ReadingPositions(new(ReadingLayout.Body, [new("船只", Icon: "art"), new(name), new("，“渡口”。")], "zh"));
        Assert.Equal(1, map.Reveal(0, 1));
        Assert.Equal(1, map.Boundary(scalars));
        Assert.Equal(1 + scalars, map.Reveal(1, 1));
        Assert.Equal(2, map.Count(0, 1 + scalars));
        Assert.Equal(2 + scalars, map.Reveal(1 + scalars, 1));
    }

    [Fact]
    public void Preview69_QuoteGuardsDoNotCostExtraTypewriterTicks()
    {
        var source = new ReadingLine(ReadingLayout.Body, [new("“船"), new("上”")], "zh");
        var map = new ReadingPositions(source);
        Assert.Equal(4, map.Count(0, map.Reveal(0, 4)));
        Assert.Equal(ReadingPositions.ForDisplay(source.PlainText).Length, map.Reveal(0, 4));
        Assert.Equal("“船上”", source.PlainText);
    }

    [Fact]
    public void Preview69_StyledFragmentsDoNotSplitAnAccent()
    {
        var map = new ReadingPositions(new(ReadingLayout.Body, [new("甲e"), new("\u0301", ReadingStyle.Emphasis), new("乙")], "zh"));
        Assert.Equal(1, map.Boundary(2));
        Assert.Equal(3, map.Reveal(1, 1));
        Assert.Equal(4, map.Reveal(3, 90));
    }
}
