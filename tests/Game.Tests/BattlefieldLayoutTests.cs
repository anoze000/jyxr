using Game.Core.Model;
using Game.Presentation.Battle;

namespace Game.Tests;

public sealed class BattlefieldLayoutTests
{
    [Theory]
    [InlineData(1920,1080,false)]
    [InlineData(1920,1080,true)]
    [InlineData(2560,1080,true)]
    [InlineData(1920,1440,false)]
    [InlineData(1920,1200,true)]
    [InlineData(1280,720,true)]
    public void EveryCellAndReadoutStaysOutsideTheChrome(int width, int height, bool log)
    {
        var cells = new CellLayout(11, 4, 144, 144, 6);
        var field = BattlefieldLayout.Fit(width,height,cells.Width,cells.Height,log);
        Assert.InRange(field.Zoom, 0.001f, 1f);
        Assert.True(field.Left >= (log ? BattlefieldLayout.LogWidth : BattlefieldLayout.LogTab) - .001f);
        Assert.True(field.Left + field.Zoom * cells.Width <= width - BattlefieldLayout.LogTab + .001f);
        Assert.True(field.Top - field.Zoom * BattlefieldLayout.Headroom >= BattlefieldLayout.Header - .001f);
        Assert.True(field.Top + field.Zoom * (cells.Height + BattlefieldLayout.Footroom) <= height - BattlefieldLayout.Actions + .001f);
        for (var x = 0; x < cells.Columns; x++)
        for (var y = 0; y < cells.Rows; y++)
        {
            var px = field.Left + (cells.Left(x) + cells.CellWidth / 2) * field.Zoom;
            var py = field.Top + (cells.Top(y) + cells.CellHeight / 2) * field.Zoom;
            Assert.True(cells.TryHit((px-field.Left)/field.Zoom, (py-field.Top)/field.Zoom, out var hit));
            Assert.Equal(new GridPosition(x,y),hit);
        }
    }

    [Theory]
    [InlineData(-0.0001f, 0)]
    [InlineData(-0.01f, 0)]
    [InlineData(0, -0.01f)]
    [InlineData(31, 0)]
    [InlineData(34.9f, 0)]
    [InlineData(0, 19)]
    [InlineData(35, 22.9f)]
    [InlineData(66, 0)]
    [InlineData(0, 42)]
    [InlineData(float.NaN, 0)]
    [InlineData(0, float.PositiveInfinity)]
    public void MarginsAndGuttersDoNotActivateAnAdjacentSquare(float x, float y) =>
        Assert.False(new CellLayout(2, 2, 31, 19, 4).TryHit(x, y, out _));

    [Theory]
    [InlineData(0, 0, 0, 0)]
    [InlineData(30.99f, 18.99f, 0, 0)]
    [InlineData(35, 0, 1, 0)]
    [InlineData(0, 23, 0, 1)]
    [InlineData(65.99f, 41.99f, 1, 1)]
    public void RectangularTilesUseHalfOpenBounds(float x, float y, int column, int row)
    {
        var cells = new CellLayout(2,2,31,19,4);
        Assert.Equal(66,cells.Width);
        Assert.Equal(42,cells.Height);
        Assert.True(cells.TryHit(x,y,out var hit));
        Assert.Equal(new GridPosition(column,row),hit);
    }

    [Fact]
    public void InverseCanvasRoundingCannotTurnTheRightEdgeIntoAClick()
    {
        var cells = new CellLayout(11,4,144,144,6);
        Assert.False(cells.TryHit(1643.9999f,593,out _));
        Assert.False(cells.TryHit(MathF.BitDecrement(144),72,out _));
        Assert.True(cells.TryHit(MathF.BitDecrement(150),72,out var hit));
        Assert.Equal(new GridPosition(1,0),hit);
        Assert.True(cells.TryHit(1643.9f,593.9f,out _));
    }

    [Fact]
    public void ZeroGapSeamBelongsToTheFollowingCell()
    {
        Assert.True(new CellLayout(3,3,40,32,0).TryHit(40,64,out var hit));
        Assert.Equal(new GridPosition(1,2),hit);
    }

    [Theory]
    [InlineData(552, 1080, 10, 10)]
    [InlineData(1920, 336, 10, 10)]
    [InlineData(1920, 1080, 0, 10)]
    [InlineData(1920, 1080, 10, -1)]
    [InlineData(1920, 1080, float.PositiveInfinity, 10)]
    [InlineData(float.NaN, 1080, 10, 10)]
    public void NoTransformForAnInvalidPlayArea(float w, float h, float boardWidth, float boardHeight) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => BattlefieldLayout.Fit(w,h,boardWidth,boardHeight,true));
}
