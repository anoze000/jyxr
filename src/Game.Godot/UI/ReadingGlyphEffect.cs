using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// Draw-time only: keep the label, line layout, metadata and button hit boxes stationary.
internal sealed partial class ReadingGlyphEffect : RichTextEffect
{
	internal GlyphMotion Kind { get; init; }
	internal ReadingMotion Options { get; init; } = new();
	internal DialogueRhythm? Rhythm { get; init; }
	internal ReadingPositions? Gradient { get; init; }
	internal Color EndColor { get; init; }
	internal int Start { get; init; }
	internal int PointSize { get; init; }
	internal RichTextLabel? Label { get; init; }
	internal Vector2 ShadowOffset { get; init; }
	internal Color ShadowColor { get; init; }
	private int _frame;
	private HashSet<(Vector2I, Vector2, uint)>? _shadows;

	public override bool _ProcessCustomFX(CharFXTransform glyph)
	{
		int index = glyph.Range.X;
		if (Gradient != null && !glyph.Outline)
			glyph.Color = glyph.Color.Lerp(EndColor, Gradient.Progress(index - Start));
		double seconds = Rhythm == null ? glyph.ElapsedTime
			: Kind == GlyphMotion.Fade ? Rhythm.Age(index) : Rhythm.Elapsed;
		var pose = Options.Sample(Kind, seconds, index);
		if (pose.X != 0 || pose.Y != 0) glyph.Offset += new Vector2(pose.X, pose.Y);
		if (pose.Opacity != 1 || pose.Glow > 0 && !glyph.Outline)
		{
			var color = glyph.Color;
			if (pose.Glow > 0 && !glyph.Outline)
				color = color.Lerp(new Color(.46f, .87f, 1, color.A), pose.Glow);
			color.A *= pose.Opacity;
			glyph.Color = color;
		}
		// Godot visits a glyph for shadow, outline and fill. Draw only on the
		// first visit, beneath the outline, using the shaped font and baseline.
		// With CharsAfterShaping the callback also sees glyphs that the label
		// will hide later. Never draw their shadows ahead of the typewriter.
		if (Label is { } label && glyph.Visible && glyph.Font.IsValid && glyph.GlyphIndex != 0 &&
			(label.VisibleCharacters < 0 || index < label.VisibleCharacters))
		{
			var frame = Engine.GetFramesDrawn();
			_shadows ??= [];
			if (_frame != frame) { _frame = frame; _shadows.Clear(); }
			if (!_shadows.Add((glyph.Range, glyph.Transform.Origin, glyph.GlyphIndex))) return true;
			var shade = ShadowColor;
			shade.A *= glyph.Color.A;
			TextServerManager.GetPrimaryInterface().FontDrawGlyph(glyph.Font, label.GetCanvasItem(), PointSize,
				glyph.Transform.Origin + glyph.Offset + ShadowOffset, glyph.GlyphIndex, shade);
		}
		return true;
	}
}
