using Godot;
using Game.Presentation.Reading;

namespace Game.Godot.UI.ModLauncher;

// Keep the book and load-order controls readable independently of the in-game button theme.
internal static class LibraryStyle
{
	private static readonly DefaultVisual D = DefaultVisual.Select(VisualArea.Launcher)!;
	internal static readonly Color Ink = new(D.Paper);
	internal static readonly Color Page = new("1b292b");
	internal static readonly Color Gold = new(D.Accent);
	internal static readonly Color Text = new(D.Ink);
	internal static readonly Color Muted = new("d4c7ae");
	internal static readonly Color Jade = new("a8dfc2");
	internal static readonly Color Rule = new(D.Rule);

	internal static void Heading(Control control) =>
		control.AddThemeFontOverride("font", JianghuTheme.Face(D.Heading));

	internal static void Diamond(Control control, Vector2 point, Color tint, float r = 5) =>
		control.DrawColoredPolygon([point + Vector2.Up * r, point + Vector2.Right * r,
			point + Vector2.Down * r, point + Vector2.Left * r], tint);

	internal static void RuleBelow(Control control, Func<bool>? show = null)
	{
		control.Draw += () =>
		{
			if (show != null && !show()) return;
			var color = show == null ? Rule : Gold;
			var start = new Vector2(7, control.Size.Y - 3);
			var end = new Vector2(control.Size.X - 7, start.Y);
			control.DrawLine(start, end, color);
			Diamond(control, start, color);
			Diamond(control, end, color);
		};
	}

	internal static StyleBoxFlat Box(Color fill, int inset = 0, Color? edge = null)
	{
		var box = new StyleBoxFlat { BgColor = fill, BorderColor = edge ?? Colors.Transparent };
		box.SetCornerRadiusAll(0);
		box.SetBorderWidthAll(edge is null ? 0 : 2);
		box.SetContentMarginAll(inset);
		return box;
	}

	internal static void ButtonStyle(Button button, bool selected = false, int size = 24)
	{
		button.AddThemeFontSizeOverride("font_size", size);
		button.AddThemeFontOverride("font", JianghuTheme.Face(VisualFace.Sans));
		button.AddThemeColorOverride("font_color", selected ? Ink : Text);
		button.AddThemeColorOverride("font_focus_color", selected ? Ink : Gold);
		button.AddThemeColorOverride("font_pressed_color", Ink);
		button.AddThemeColorOverride("font_hover_pressed_color", Ink);
		button.AddThemeColorOverride("font_hover_color", selected ? Ink : Gold);
		button.AddThemeColorOverride("font_disabled_color", new Color("afa796"));
		button.AddThemeStyleboxOverride("normal", Box(selected ? Gold : Page, 8, selected ? null : Rule));
		button.AddThemeStyleboxOverride("disabled", Box(new Color("172222aa"), 8));
		button.AddThemeStyleboxOverride("hover", Box(selected ? new Color("ffe3ac") : Ink, 8, Gold));
		button.AddThemeStyleboxOverride("pressed", Box(Gold, 8));
		button.AddThemeStyleboxOverride("hover_pressed", Box(Gold, 8));
		button.AddThemeStyleboxOverride("focus", Box(Colors.Transparent, 0, Jade));
	}

	internal static void Link(Button button, int size = 23, bool selected = false)
	{
		ButtonStyle(button, false, size);
		button.AddThemeStyleboxOverride("normal", Box(Colors.Transparent, 5));
		button.AddThemeStyleboxOverride("disabled", Box(Colors.Transparent, 5));
		button.AddThemeStyleboxOverride("hover", Box(new Color("0d171bbb"), 5));
		button.AddThemeColorOverride("font_color", selected ? Gold : Muted);
		button.AddThemeColorOverride("font_disabled_color", selected ? Gold : new Color("978e80"));
	}

	internal static void Launch(Button button)
	{
		ButtonStyle(button, true, 38);
		Heading(button);
		var paper = new StyleBoxTexture { Texture = GD.Load<Texture2D>("res://assets/launcher_art/gold.png") };
		paper.SetTextureMarginAll(8);
		button.AddThemeStyleboxOverride("normal", paper);
		button.AddThemeColorOverride("font_color", new Color(D.ButtonText));
		button.Draw += () =>
		{
			if (button.Disabled) return;
			Diamond(button, new(0, button.Size.Y / 2), Gold, 7);
			Diamond(button, new(button.Size.X, button.Size.Y / 2), Gold, 7);
		};
	}

	internal static Button ActionButton(string label, Action pressed, int width = 0)
	{
		var button = new Button { Text = label, CustomMinimumSize = new Vector2(width, 48) };
		ButtonStyle(button);
		button.Pressed += pressed;
		return button;
	}

	internal static Label Caption(string text, int size, Color tone)
	{
		var label = new Label { Text = text, VerticalAlignment = VerticalAlignment.Center };
		label.AddThemeColorOverride("font_color", tone);
		label.AddThemeFontSizeOverride("font_size", size);
		return label;
	}
}
