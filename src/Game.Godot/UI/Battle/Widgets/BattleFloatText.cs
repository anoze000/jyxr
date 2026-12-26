using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleFloatText : Node2D
{
	private const float RandomOffsetX = 50f;
	private const float FloatRiseDistance = 150f;
	private const float RandomRiseDistance = 50f;
	private const float PopupRiseDistance = 100f;
	private const int PopupFontSize = 30;

	private Label _label = null!;

	public override void _Ready()
	{
		_label = GetNode<Label>("%TextLabel");
		LocaleFonts.Attach(_label);
		var font = LocaleFonts.Select("number", Game.TextLanguage, "battle:feedback");
		_label.LabelSettings = null;
		_label.AddThemeFontOverride("font", font);
		_label.AddThemeFontSizeOverride("font_size", 28);
		_label.AddThemeConstantOverride("outline_size", 5);
		_label.AddThemeColorOverride("font_outline_color", new Color("231D17"));
		_label.MouseFilter = Control.MouseFilterEnum.Ignore;
		_label.MaxLinesVisible = 4;
		_label.ClipText = true;
		_label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_label.Language = Game.TextLanguage;
	}

	// Work in canvas coordinates, independent of the tween, viewport and board scale.
	// The board visits older messages first, including those kept still by reading settings.
	internal void Arrange(Rect2 lane, List<Rect2> occupied)
	{
		var transform = GetGlobalTransformWithCanvas();
		var scale = transform.Scale.Abs();
		var size = (_label.Size * scale).Min(lane.Size);
		var origin = transform.Origin - size * .5f;
		var rect = new Rect2(origin.Clamp(lane.Position, lane.End - size), size);
		if (Overlaps(rect, occupied))
		{
			var first = rect;
			foreach (var other in occupied)
			{
				if (!rect.Intersects(other)) continue;
				rect.Position = new(rect.Position.X, other.Position.Y - size.Y - 4);
			}
			if (rect.Position.Y < lane.Position.Y || Overlaps(rect, occupied))
			{
				// At the top edge, search downwards from the first free line.
				rect = first;
				rect.Position = new(rect.Position.X, lane.Position.Y);
				while (rect.End.Y <= lane.End.Y && Overlaps(rect, occupied))
					rect.Position += new Vector2(0, size.Y + 4);
				if (rect.End.Y > lane.End.Y) rect = first;
			}
		}
		_label.Position = transform.AffineInverse() * rect.Position;
		occupied.Add(rect.Grow(2));
	}

	private static bool Overlaps(Rect2 rect, List<Rect2> occupied)
	{
		foreach (var other in occupied)
			if (rect.Intersects(other)) return true;
		return false;
	}

	private bool Prepare(string text, Color color, bool popup)
	{
		if (popup) _label.AddThemeFontSizeOverride("font_size", PopupFontSize);
		_label.AddThemeColorOverride("font_color", color);
		var themes = UIRoot.Instance.Themes;
		themes.Mount(_label, "battle");
		themes.Identify(_label, "feedback");
		_label.Text = ReadingTypography.Printable(_label.GetThemeFont("font"), text);
		var fontSize = _label.GetThemeFontSize("font_size");
		var font = _label.GetThemeFont("font");
		var width = _label.Text.Split('\n').Max(line => font.GetStringSize(line, fontSize: fontSize).X);
		_label.Size = new(Math.Clamp(width + 26, 68, 583), 183);
		_label.Size = new(_label.Size.X, Math.Clamp(_label.GetLineHeight() * _label.GetLineCount() + 14, 44, 183));
		_label.Position = -_label.Size * .5f;
		_label.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("201811CF"), Colors.Transparent, 0, 2));
		Scale = Vector2.One;
		if (!ReadingTypography.Current.Motion.Reduced) return true;
		// A quiet notification has the same lifetime and does not delay the presentation lane.
		CreateTween().TweenCallback(Callable.From(QueueFree)).SetDelay(popup ? 2 : 1.5);
		return false;
	}

	internal void Play(string text, Color color, Random drift)
	{
		if (!Prepare(text, color, false))
		{
			Position -= new Vector2(0, 158);
			return;
		}
		var endPosition = Position + new Vector2(
			(2 * drift.NextSingle() - 1) * RandomOffsetX,
			-(FloatRiseDistance + drift.NextSingle() * RandomRiseDistance));

		var tween = CreateTween();
		tween.TweenProperty(this, "position", endPosition, 1.5d)
			.SetTrans(Tween.TransitionType.Elastic)
			.SetEase(Tween.EaseType.Out);
		tween.Parallel()
			.TweenProperty(this, "scale", new Vector2(1.3f, 1.3f), 1.5d)
			.SetTrans(Tween.TransitionType.Expo)
			.SetEase(Tween.EaseType.Out);
		tween.Finished += QueueFree;
	}

	public void PlayPopup(string text, Color color)
	{
		if (!Prepare(text, color, true)) return;

		var tween = CreateTween();
		tween.TweenProperty(this, "position:y", Position.Y - PopupRiseDistance, 2d);
		tween.Finished += QueueFree;
	}
}
