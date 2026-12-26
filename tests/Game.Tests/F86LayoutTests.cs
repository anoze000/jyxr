using Game.Core.Definitions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed class F86LayoutTests
{
    [Theory]
    [InlineData("e\u0301", 2)]
    [InlineData("𠮷", 1)]
    [InlineData("旅\U000E0100", 2)]
    [InlineData("👩‍🚀", 3)]
    [InlineData("は\u3099", 2)]
    public void F86_ParsedDialogueHasNoExtraQuotePositions(string cluster, int scalars)
    {
        var map = ReadingPositions.FromParsed("“" + cluster + "”");
        Assert.Equal(scalars + 2, map.Length);
        Assert.Equal(3, map.Count(0, map.Length));
        Assert.Equal(1, map.Boundary(scalars));
        Assert.Equal(scalars + 1, map.Reveal(1, 1));
        Assert.Equal(map.Length, map.Reveal(scalars + 1, 1));
    }

    [Fact]
    public void F86_InspectionDepthSummaryDoesNotCutAnAccent()
    {
        var state = new ReadingInspector();
        var prefix = new string('風', 35) + "e\u0301";
        for (int n = 0; n <= ReadingInspector.Limit; n++)
            state.Inspect(new(new("test", "note", n.ToString()), null, "詞", new(null),
                () => new(ReadingLayout.Hint, [new(prefix + "船")], ""), state.Layers.LastOrDefault()));
        Assert.Equal(prefix, state.SummaryText);
        Assert.Equal(ReadingInspector.Limit, state.Layers.Count);
    }

    [Fact]
    public void F86_FocusColumnKeepsOriginalOriginAndCornerExitClear()
    {
        Assert.Equal(new InspectionBox(612,421,700,659), ReadingMenuBounds.Fit(1920,1080,962,421,700));
        Assert.Equal(new InspectionBox(1295,455,530,513), ReadingMenuBounds.Fit(1920,1080,1560,455,530));
        Assert.Equal(new InspectionBox(935,421,700,659), ReadingMenuBounds.Fit(2566,1080,962,421,700));
    }

    [Theory]
    [InlineData(960,540,1560,455,530)]
    [InlineData(1280,720,960,985,1920)]
    [InlineData(800,500,120,0,200)]
    public void F86_SmallCanvasKeepsMenuInside(int w, int h, int center, int top, int desired)
    {
        var menu = ReadingMenuBounds.Fit(w,h,center,top,desired);
        Assert.InRange(menu.Width, 1, w);
        Assert.InRange(menu.Height, 1, h);
        Assert.InRange(menu.X, 0, w - menu.Width);
        Assert.InRange(menu.Y, 0, h - menu.Height);
        Assert.False(menu.Overlaps(new(w-254,h-112,206,68)));
    }

    [Fact]
    public void F86_LargeHintReservesSpaceAndCompactsBeforeOverlapping()
    {
        var anchor = new InspectionBox(940, 518, 12, 20);
        var normal = InspectionLayout.Place(960, 500, anchor, false, [], out _);
        var large = InspectionLayout.Place(960, 500, anchor, false, [], out _, 44, 16);
        Assert.True(large.Width > normal.Width && large.Height > normal.Height);
        var next = InspectionLayout.Place(960, 500, anchor, false, [large], out var single, 44, 16);
        Assert.True(single);
        Assert.InRange(next.Right, 1, 960);
        Assert.InRange(next.Bottom, 1, 500);
    }
}
