using Game.Application;
using Game.Godot.UI;
using Godot;

namespace Game.Godot.Map;

public partial class MapEntityTooltip : RichTextLabel
{
	private string _text = string.Empty;
	private MapObjectState? _location;
	
	public override void _Ready()
	{
		MouseFilter = MouseFilterEnum.Ignore;
		AutowrapMode = TextServer.AutowrapMode.WordSmart;
		Language = Game.TextLanguage;
		CustomMinimumSize = new(396, 0);
		AddThemeFontSizeOverride("normal_font_size", 30);
		AddThemeFontOverride("normal_font", JianghuTheme.Face(Presentation.Reading.VisualFace.Kai));
		AddThemeColorOverride("default_color", new Color("FFF0CB"));
		AddThemeConstantOverride("line_separation", 5);
		AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("241C18FA"), new Color("C89E65"), 2, 15));
		UIRoot.Instance.Themes.Mount(this, "location");
		Refresh();
		if (_location is { } location && Game.Session.Reminders.Enabled)
		{
			// A stationary pointer can outlive a task revision. Reuse the captured marker, never roll its event again.
			_ = new RuleTextView(this, _ =>
			{
				if (!location.IsCurrent(Game.State)) { Hide(); return; }
				var next = MapEntityPresentation.BuildTooltipText(location);
				if (_text != next) Setup(next);
			});
		}
	}

	public void Setup(string text)
	{
		_text = text;
		Refresh();
	}

	public static MapEntityTooltip Create(PackedScene scene, string text, MapObjectState? location = null)
	{
		ArgumentNullException.ThrowIfNull(scene);
		if (scene.Instantiate() is not MapEntityTooltip tooltip)
		{
			throw new InvalidOperationException("Map entity tooltip scene root must be MapEntityTooltip.");
		}

		LocaleFonts.Attach(tooltip);
		tooltip._location = location;
		tooltip.Setup(text);
		return tooltip;
	}

	public static Control Show(
		Node parent,
		PackedScene scene,
		string text,
		Rect2 anchor,
		Rect2 bounds,
		MapObjectState? location = null)
	{
		var content = Create(scene, text, location);
		var tooltip = new PanelContainer
		{
			ThemeTypeVariation = "TooltipPanel",
		};
		tooltip.AddChild(content);
		IgnoreMouseInputRecursive(tooltip);
		parent.AddChild(tooltip);

		var size = tooltip.GetCombinedMinimumSize();
		var position = new Vector2(anchor.GetCenter().X - size.X * 0.5f, anchor.End.Y);
		if (position.Y + size.Y > bounds.End.Y)
		{
			position.Y = anchor.Position.Y - size.Y;
		}

		tooltip.Position = new Vector2(
			ClampAxis(position.X, size.X, bounds.Position.X, bounds.End.X),
			ClampAxis(position.Y, size.Y, bounds.Position.Y, bounds.End.Y));
		tooltip.CustomMinimumSize = size;
		tooltip.Size = size;
		tooltip.ZIndex = 1000;
		tooltip.ZAsRelative = false;
		return tooltip;
	}

	private void Refresh()
	{
		if (!IsInsideTree())
		{
			return;
		}

		Text = _text.Replace("[color=red]", "[color=#FFAD89]");
	}

	private static float ClampAxis(float position, float length, float minimum, float maximum) =>
		length >= maximum - minimum
			? minimum
			: Mathf.Clamp(position, minimum, maximum - length);

	private static void IgnoreMouseInputRecursive(Control control)
	{
		control.MouseFilter = MouseFilterEnum.Ignore;
		foreach (var child in control.GetChildren())
		{
			if (child is Control childControl)
			{
				IgnoreMouseInputRecursive(childControl);
			}
		}
	}
}
