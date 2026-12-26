using Game.Godot.Resources;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// Local Theme, below ThemeRuntime overrides. Attach to the new sub-tree only;
// never mutate ThemeDB, the title or the currently published MOD resources.
internal static class JianghuTheme
{
	private static Lazy<Font> Bundled(string file) => new(() =>
	{
		var path = "res://Resources/Fonts/Bundled/" + file;
		var fallback = FontLibrary.Readable;
		if (!ResourceLoader.Exists(path) || GD.Load<FontFile>(path) is not { } primary)
			return fallback;
		return LocaleFonts.Compose(primary, [fallback]);
	});

	private static readonly Lazy<Font> Kai = Bundled("Kai/LXGWWenKai-Regular.ttf");
	private static readonly Lazy<Font> Brush = Bundled("Brush/MaShanZheng-Regular.ttf");
	private static readonly Lazy<Font> Serif = Bundled("Serif/NotoSerifCJKsc-Regular.otf");

	internal static Font Face(VisualFace family) => family switch
	{
		VisualFace.Kai => Kai.Value,
		VisualFace.Brush => Brush.Value,
		VisualFace.Serif => Serif.Value,
		VisualFace.Sans => FontLibrary.Readable,
		_ => throw new ArgumentOutOfRangeException(nameof(family))
	};

	// Narrow ink bands keep the original map and combat art visible. They never own input.
	internal static Panel Band(Control parent, float height, bool bottom = false)
	{
		var band = new Panel { Name = bottom ? "LowerInk" : "UpperInk", MouseFilter = Control.MouseFilterEnum.Ignore };
		var ink = new StyleBoxFlat { BgColor = new Color("211916E5"), BorderColor = new Color("CFAA70") };
		if (bottom) ink.BorderWidthTop = 2; else ink.BorderWidthBottom = 2;
		band.AddThemeStyleboxOverride("panel", ink);
		parent.AddChild(band);
		parent.MoveChild(band, 0);
		band.SetAnchorsAndOffsetsPreset(bottom ? Control.LayoutPreset.BottomWide : Control.LayoutPreset.TopWide);
		if (bottom) band.OffsetTop = -height; else band.OffsetBottom = height;
		return band;
	}

	internal static void Caption(Label label, int size, bool heading = false)
	{
		label.LabelSettings = null;
		label.MouseFilter = Control.MouseFilterEnum.Ignore;
		label.ClipText = true;
		label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		label.VerticalAlignment = VerticalAlignment.Center;
		label.AddThemeFontSizeOverride("font_size", size);
		label.AddThemeColorOverride("font_color", new Color(heading ? "FFD68C" : "FFF1D1"));
		label.AddThemeConstantOverride("outline_size", 4);
		label.AddThemeColorOverride("font_outline_color", new Color("201916"));
		if (heading) label.ThemeTypeVariation = Heading;
	}

	// Native texture buttons keep their art. Provide a keyboard cursor even when
	// the original image did not ship a focused variant.
	internal static void InkAction(BaseButton button, int size, string? id = null, bool register = true)
	{
		button.FocusMode = Control.FocusModeEnum.All;
		button.Draw += () =>
		{
			if (button.HasFocus())
				button.DrawRect(new Rect2(Vector2.Zero, button.Size).Grow(-3), new Color("EBB85E"), false, 3);
		};
		button.FocusEntered += button.QueueRedraw;
		button.FocusExited += button.QueueRedraw;
		if (button.GetChildren().OfType<Label>().FirstOrDefault() is { } label)
		{
			label.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			label.HorizontalAlignment = HorizontalAlignment.Center;
			Caption(label, size);
		}
		if (register)
			UIRoot.Instance.Themes.Identify(button, "ink-button", id);
	}

	internal static void Field(Control root, string page)
	{
		void Apply() => root.Theme = Create(VisualArea.Battle, null, Game.TextLanguage);
		Apply();
		Game.OnLanguageChanged(root, Apply);
		UIRoot.Instance.Themes.Mount(root, page);
	}

	internal static void Training(Control root, string key)
	{
		var header = root.GetNode<HBoxContainer>("Header");
		header.MouseFilter = Control.MouseFilterEnum.Ignore;
		var band = Band(root, 82);
		root.MoveChild(band, header.GetIndex() - 1);
		foreach (var label in header.GetChildren().OfType<Label>())
			Caption(label, label.Name == "TitleLabel" ? 38 : 28, label.Name == "TitleLabel");
		var hint = header.GetNode<Label>("HintLabel");
		hint.SizeFlagsStretchRatio = 3;
		hint.AutowrapMode = TextServer.AutowrapMode.Off;
		hint.CustomMinimumSize = new(580, 0);
		// The targets may occupy the top of the play area. Paint them above the instructions.
		root.MoveChild(root.GetNode<Control>("%PlayArea"), header.GetIndex());
		header.Resized += () => band.OffsetBottom = Math.Max(82, header.Position.Y + header.Size.Y + 10);
		Field(header, key);
	}

	internal const string Heading = "JianghuHeading";
	internal const string Number = "JianghuNumber";

	// These tools sit over the scene, not inside the paper or portrait.
	internal static Theme ReadingTool()
	{
		var theme = new Theme { DefaultFont = Kai.Value };
		foreach (var state in new[] { "normal", "hover", "pressed", "disabled" })
		{
			bool active = state is "hover" or "pressed";
			theme.SetStylebox(state, "Button", Flat(new Color(active ? "632A21F5" : "201B19ED"),
				new Color(active ? "FFD783" : "AC8B5C"), 1, 5));
			theme.SetColor(state == "normal" ? "font_color" : $"font_{state}_color", "Button",
				new Color(state == "disabled" ? "BBAF9C" : "FFE8B5"));
		}
		return theme;
	}

	// Respect a package font rule before using the selected local face.
	internal static Theme Reading(VisualArea area, ReadingPreferences prefs, string locale,
		string use, string target, bool heading = false)
	{
		var style = DefaultVisual.Select(area, prefs, locale)!;
		var font = LocaleFonts.Select(use, locale, target, prefs.ReadableFont);
		if (!prefs.ReadableFont && font == LocaleFonts.For(locale).DefaultFont &&
			!AssetResolver.Fonts.Catalog.PortableDefault)
			font = Face(heading ? style.Heading : style.Body);
		var theme = new Theme { DefaultFont = font, DefaultFontSize = heading ? style.CaptionSize : style.Size };
		theme.SetFontSize("font_size", "Label", theme.DefaultFontSize);
		theme.SetColor("font_color", "Label", new Color(style.Accent));
		theme.SetColor("default_color", "RichTextLabel", new Color(heading ? style.Accent : style.Ink));
		theme.SetConstant("line_separation", "RichTextLabel", style.Gap);
		foreach (string face in new[] { "normal", "bold", "italics", "bold_italics" })
		{
			theme.SetFont(face + "_font", "RichTextLabel", font);
			theme.SetFontSize(face + "_font_size", "RichTextLabel", theme.DefaultFontSize);
		}
		return theme;
	}

	internal static StyleBoxFlat Flat(Color fill, Color border, int width, int inset)
	{
		var box = new StyleBoxFlat { BgColor = fill, BorderColor = border };
		box.SetBorderWidthAll(width);
		box.SetContentMarginAll(inset);
		return box;
	}

	internal static Theme? Create(VisualArea area, ReadingPreferences? prefs = null, string? locale = null)
	{
		if (DefaultVisual.Select(area, prefs, locale) is not { } spec) return null;
		var body = Face(spec.Body);
		var theme = new Theme { DefaultFont = body, DefaultFontSize = spec.Size };
		Color paper = new(spec.Paper), ink = new(spec.Ink), rule = new(spec.Rule), accent = new(spec.Accent);
		Color normal = new(spec.Button), text = new(spec.ButtonText);
		bool contrast = spec.Paper == "000000";
		theme.SetStylebox("panel", "PanelContainer", Flat(paper, rule, contrast ? 3 : 2, DefaultVisual.Inset));
		theme.SetStylebox("panel", "Panel", Flat(paper, rule, contrast ? 3 : 2, 0));
		theme.SetConstant("separation", "HBoxContainer", DefaultVisual.ActionGap);
		theme.SetConstant("separation", "VBoxContainer", 12);
		theme.SetColor("font_color", "Label", ink);
		theme.SetConstant("line_spacing", "Label", spec.Gap);
		theme.SetTypeVariation(Heading, "Label");
		theme.SetFont("font", Heading, Face(spec.Heading));
		theme.SetFontSize("font_size", Heading, spec.CaptionSize);
		theme.SetColor("font_color", Heading, accent);
		theme.SetTypeVariation(Number, "Label");
		theme.SetFont("font", Number, Face(VisualFace.Sans));
		theme.SetFontSize("font_size", Number, 26);
		theme.SetColor("font_color", Number, ink);
		theme.SetColor("default_color", "RichTextLabel", ink);
		theme.SetConstant("line_separation", "RichTextLabel", spec.Gap);
		theme.SetFont("normal_font", "RichTextLabel", body);
		theme.SetFontSize("normal_font_size", "RichTextLabel", spec.Size);
		theme.SetFont("font", "Button", Face(spec.Action));
		theme.SetFontSize("font_size", "Button", area == VisualArea.Term ? 24 : 28);

		const string strokePath = "res://assets/art/misc/moji3.png";
		var stroke = spec.InkButton && ResourceLoader.Exists(strokePath) ? GD.Load<Texture2D>(strokePath) : null;
		var active = contrast ? Colors.White : spec.InlineAction ? normal :
			area == VisualArea.Launcher ? new Color("FFE3AC") : new Color("813024");
		var marked = contrast ? Colors.Black : text;
		void State(string state, Color fill, Color caption, bool brush = false)
		{
			StyleBox box;
			if (stroke != null && brush)
			{
				box = new StyleBoxTexture { Texture = stroke };
				box.SetContentMarginAll(14);
			}
			else box = Flat(fill, rule, fill.A == 0 ? 0 : 2, area == VisualArea.Term ? 7 : 14);
			theme.SetStylebox(state, "Button", box);
			theme.SetColor(state == "normal" ? "font_color" : $"font_{state}_color", "Button", caption);
		}
		var idleText = spec.InlineAction ? normal : text;
		State("normal", spec.InlineAction ? Colors.Transparent : normal, idleText, true);
		State("hover", active, marked);
		State("pressed", contrast ? accent : active.Darkened(.14f), marked);
		State("hover_pressed", contrast ? accent : active.Darkened(.12f), marked);
		if (spec.InlineAction)
			State("disabled", Colors.Transparent, normal.Lerp(paper, .3f));
		else
			State("disabled", normal.Lerp(paper, .15f), contrast ? new Color("D2D2D2") : text.Lerp(normal, .24f));
		theme.SetColor("font_focus_color", "Button", idleText);
		var focus = Flat(Colors.Transparent, accent, 3, 0);
		focus.SetExpandMarginAll(4);
		theme.SetStylebox("focus", "Button", focus);
		return theme;
	}
}
