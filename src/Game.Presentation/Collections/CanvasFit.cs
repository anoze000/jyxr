namespace Game.Presentation.Collections;

/// <summary>Uniform transform of a design plane inside a clipped viewport.</summary>
public readonly record struct CanvasFit
{
    public float Scale { get; }
    public float X { get; }
    public float Y { get; }
    public CanvasFit(float width, float height, int designWidth, int designHeight, bool cover)
    {
        if (!(width > 0 && height > 0 && float.IsFinite(width) && float.IsFinite(height)
              && designWidth > 0 && designHeight > 0)) throw new ArgumentOutOfRangeException(nameof(width));
        float sx = width / designWidth, sy = height / designHeight;
        Scale = cover ? Math.Max(sx, sy) : Math.Min(sx, sy);
        X = (width - designWidth * Scale) / 2;
        Y = (height - designHeight * Scale) / 2;
    }
}
