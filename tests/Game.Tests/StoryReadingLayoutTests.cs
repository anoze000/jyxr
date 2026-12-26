using Game.Presentation.Reading;

namespace Game.Tests;

public sealed class StoryReadingLayoutTests
{
    [Theory]
    [InlineData(false, 0, 164, 302, 564)]
    [InlineData(true, 0, 79, 219, 623)]
    [InlineData(true, 170, 182, 322, 520)]
    [InlineData(false, 240, 252, 390, 476)]
    [InlineData(false, int.MaxValue, 300, 438, 428)]
    [InlineData(true, 1896, 300, 440, 402)]
    public void C35_PromptAndScrollingChoicesNeverOverlap(bool bold, int height, int prompt, int top, int room)
    {
        Assert.Equal((prompt, top, room), StoryReadingLayout.Choice(height, bold));
    }

    [Theory]
    [InlineData(0, 0, 0, 1, 1)]
    [InlineData(36, 400, 400, 1, 1)]
    [InlineData(-1, 401, 400, 1, 2)]
    [InlineData(1, 401, 400, 2, 2)]
    [InlineData(514, 1300, 607, 1, 3)]
    [InlineData(515, 1300, 607, 2, 3)]
    [InlineData(693, 1300, 607, 3, 3)]
    [InlineData(680, 1080, 400, 3, 3)]
    public void C37_PageNumbersIncludeOnlyReachableStops(int scroll, int content, int viewport, int page, int total)
    {
        Assert.Equal((page, total), StoryReadingLayout.Leaves(scroll, content, viewport));
    }

    [Theory]
    // 607 * 85 / 100 truncates to 515; the last 178 pixels form a short leaf.
    [InlineData(0, 515, 0)]
    [InlineData(142, 515, 0)]
    [InlineData(515, 693, 0)]
    [InlineData(681, 693, 515)]
    [InlineData(693, 693, 515)]
    public void C37_ShortFinalLeafReturnsToPreviousStop(int scroll, int next, int previous)
    {
        Assert.Equal(next, StoryReadingLayout.Turn(scroll, 1300, 607, true));
        Assert.Equal(previous, StoryReadingLayout.Turn(scroll, 1300, 607, false));
    }

    [Fact]
    public void C37_LongestViewportDoesNotOverflow()
    {
        Assert.Equal((int.MaxValue, int.MaxValue), StoryReadingLayout.Leaves(int.MaxValue, int.MaxValue, 1));
        Assert.Equal(int.MaxValue - 1, StoryReadingLayout.Turn(int.MaxValue, int.MaxValue, 1, true));
        Assert.Equal(0, StoryReadingLayout.Turn(0, 50, int.MaxValue, true));
    }
}
