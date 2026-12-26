using Game.Core.Definitions;

namespace Game.Presentation.Reading;

// Motion is strictly visual. There is no random source, layout mutation or gameplay callback.
public sealed record ReadingMotion
{
    public const double FadeSeconds = .28;
    public bool Typewriter { get; init; } = true;
    public bool Punctuation { get; init; } = true;
    public bool Fade { get; init; } = true;
    public bool Tremble { get; init; } = true;
    public bool Sway { get; init; } = true;
    public bool Whisper { get; init; } = true;
    public bool Reduced { get; init; }

    public bool Enabled(GlyphMotion kind) => kind switch
    {
        GlyphMotion.Fade => Fade,
        GlyphMotion.Tremble => Tremble,
        GlyphMotion.Sway => Sway,
        GlyphMotion.Whisper => Whisper,
        _ => false
    };

    public GlyphPose Sample(GlyphMotion kind, double seconds, int position)
    {
        if (!Enabled(kind)) return GlyphPose.Still;
        float t = (float)Math.Max(seconds, 0);
        float scale = Reduced ? 0.2f : 1;
        return kind switch
        {
            GlyphMotion.Fade => new(0, 0, 1 - (Reduced ? .15f : .76f) * Math.Max(0, 1 - t / (float)FadeSeconds)),
            GlyphMotion.Tremble => new(scale * .85f * MathF.Sin(31 * t + position * 1.7f),
                scale * 1.25f * MathF.Sin(37 * t + position), 1),
            GlyphMotion.Sway => new(scale * 1.6f * MathF.Sin(2 * t + position * .23f),
                scale * 2.6f * MathF.Sin(2.6f * t + position * .41f), 1),
            GlyphMotion.Whisper => new(0, 0, 1, scale * (.32f + .18f * MathF.Cos(3 * t - position * .45f))),
            _ => GlyphPose.Still
        };
    }
}

public readonly record struct GlyphPose(float X, float Y, float Opacity, float Glow = 0)
{
    public static GlyphPose Still => new(0, 0, 1);
}
