using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// One book per native page. The frame is drawn behind, never over, the original controls.
// All coordinates are in the existing ContentRoot design space.
internal sealed partial class JianghuBook : Control
{
	private VisualArea _area;
	private float _fold;
	private ReadingPreferences? _reading;
	private string? _language;
	private DefaultVisual _style = null!;
	private Action? _paint;
	internal DefaultVisual Style => _style;

	internal static JianghuBook Open(JyPanel page, string key, VisualArea area, int fold = 0, Action? paint = null)
	{
		var root = page.GetNode<Control>("ContentRoot");
		page.GetNode<TextureRect>("Background").Hide();
		var book = new JianghuBook { Name = "Binding", MouseFilter = MouseFilterEnum.Ignore,
			Size = root.Size, _area = area, _fold = fold, _paint = paint };
		root.AddChild(book);
		root.MoveChild(book, 0);
		book.Reflow();
		var close = page.GetNode<JyButton>("%CloseButton");
		close.IgnoreTextureSize = true;
		close.StretchMode = TextureButton.StretchModeEnum.Scale;
		close.TextureNormal = (root.Theme.GetStylebox("normal", "Button") as StyleBoxTexture)?.Texture;
		close.Size = new(173, 72);
		close.Position = new(page.Size.X / 2 + 590, page.Size.Y / 2 - 397);
		var back = new Label
		{
			MouseFilter = MouseFilterEnum.Ignore, HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center, Size = close.Size
		};
		close.AddChild(back);
		void Back()
		{
			back.Text = Game.Ui["code.readinginspectorview_cards_0001"];
			back.AddThemeFontOverride("font", JianghuTheme.Face(DefaultVisual.Select(area, null, Game.TextLanguage)!.Action));
			back.AddThemeFontSizeOverride("font_size", 31);
			back.AddThemeColorOverride("font_color", close.TextureNormal == null ? new Color(book.Style.Accent) : new Color("FFEBC1"));
		}
		Back();
		Game.OnLanguageChanged(close, Back);
		UIRoot.Instance.Themes.Mount(page, key);
		return book;
	}

	public override void _Process(double delta)
	{
		if (IsVisibleInTree() && (_reading != ReadingTypography.Current || _language != Game.TextLanguage))
			Reflow();
	}

	private void Reflow()
	{
		_reading = ReadingTypography.Current;
		_language = Game.TextLanguage;
		_style = DefaultVisual.Select(_area, _reading, _language)!;
		var local = JianghuTheme.Create(_area, _reading, _language)!;
		local.SetColor("font_color", "CheckBox", new Color(_style.ButtonText));
		local.SetConstant("line_spacing", "Label", Math.Min(10, _style.Gap));
		GetParent<Control>().Theme = local;
		_paint?.Invoke();
		QueueRedraw();
	}

	public override void _Draw()
	{
		var gold = new Color("CFB07A");
		var rule = new Color(_style.Rule);
		void Frame(Rect2 rect, Color fill, Color border)
		{
			DrawRect(rect, fill);
			DrawRect(rect.Grow(-8), border, false, 2);
			DrawRect(rect.Grow(-14), new Color(border, .65f), false);
			foreach (var x in new[] { -1, 1 })
			foreach (var y in new[] { -1, 1 })
			{
				var p = rect.GetCenter() + rect.Size * new Vector2(x, y) / 2;
				DrawPolyline([p - new Vector2(8*x, 40*y), p - new Vector2(25*x, 40*y),
					p - new Vector2(25*x, 25*y), p - new Vector2(40*x, 25*y), p - new Vector2(40*x, 8*y)], border, 2);
				DrawCircle(p - new Vector2(25*x, 25*y), 4, border);
			}
		}
		DrawRect(new Rect2(89, 68, 1758, 979), new Color("100E0AC0"));
		Frame(new Rect2(80, 52, 1760, 976), new Color("163434"), gold);
		var sheet = new Rect2(124, 97, 1672, 886);
		Frame(sheet, new Color(_style.Paper), rule);
		// Sparse deckle fibres, deterministic and independent of the session's sample stream.
		if (_reading?.Palette == ReadingPalette.Original)
		{
			var fibre = new Color(rule, .048f);
			for (int i = 1; i < 1650; i++)
			{
				var x = 150 + (i * 761 + i * i * 17) % 1617;
				var y = 120 + (i * 661 + i * i * 7) % 835;
				DrawLine(new(x, y), new(x + 2 + i % 9, y + (i % 5 - 2) * .5f), fibre);
			}
		}
		for (int i = 0; i < 13; i++)
		{
			var shade = new Color(rule, .08f * (13-i) / 13);
			DrawRect(sheet.Grow(-16-i), shade, false);
			if (_fold > 0) DrawLine(new(_fold-i, 153), new(_fold-i, 927), shade);
		}
		if (_fold > 0)
		{
			DrawLine(new(_fold, 153), new(_fold, 927), new Color(rule,.55f), 2);
			DrawLine(new(_fold+4, 153), new(_fold+4, 927), new Color(rule,.38f));
		}
	}

	internal static void Ribbon(Control root, Label caption, Func<string> text)
	{
		var panel = new Panel { Name = "Ribbon", MouseFilter = MouseFilterEnum.Ignore };
		var skin = new StyleBoxFlat { BgColor = new Color("173E3C"), BorderColor = new Color("BA965D") };
		skin.SetBorderWidthAll(4);
		panel.AddThemeStyleboxOverride("panel", skin);
		Place(panel, 172, 148, 120, 780);
		root.AddChild(panel);
		root.MoveChild(panel, 1);
		panel.Draw += () =>
		{
			var gold = new Color("DEBF83");
			panel.DrawRect(new Rect2(9, 9, 102, 762), gold, false);
			foreach (int y in new[] { 21, 759 })
				foreach (int x in new[] { 21, 99 })
					panel.DrawRect(new Rect2(x-5, y-5, 10, 10), gold, false, 2);
			panel.DrawRect(new Rect2(42, 645, 36, 56), new Color("952E22"));
			panel.DrawRect(new Rect2(46, 649, 28, 48), new Color("F4D8AE"), false, 2);
			panel.DrawPolyline([new(53,686),new(53,660),new(67,660),new(67,685),new(60,685),new(60,668)],gold,2);
		};
		LabelStyle(caption, true);
		caption.AddThemeColorOverride("font_color", new Color("FFEBC1"));
		caption.HorizontalAlignment = HorizontalAlignment.Center;
		caption.VerticalAlignment = VerticalAlignment.Center;
		caption.AddThemeConstantOverride("line_spacing", 20);
		caption.MouseFilter = MouseFilterEnum.Ignore;
		caption.ClipText = true;
		void Update()
		{
			string title = text();
			caption.Text = string.Join("\n", title.Select(c => c.ToString()));
			caption.AddThemeFontSizeOverride("font_size", Math.Clamp(320 / Math.Max(1, title.Length), 22, 61));
		}
		Update();
		Place(caption, 181, 228, 102, 490);
		Game.OnLanguageChanged(root, Update);
	}

	internal static void Place(Control node, float x, float y, float width, float height)
	{
		node.Position = new(x, y);
		node.Size = new(width, height);
	}

	internal static void LabelStyle(Label label, bool heading = false)
	{
		label.LabelSettings = null;
		label.RemoveThemeColorOverride("font_color");
		label.RemoveThemeColorOverride("font_shadow_color");
		label.RemoveThemeColorOverride("font_outline_color");
		label.RemoveThemeConstantOverride("outline_size");
		label.RemoveThemeFontOverride("font");
		if (heading)
		{
			label.RemoveThemeFontSizeOverride("font_size");
			label.ThemeTypeVariation = JianghuTheme.Heading;
		}
	}

	internal static void TextStyle(RichTextLabel label)
	{
		label.RemoveThemeColorOverride("default_color");
		label.RemoveThemeConstantOverride("line_separation");
		label.RemoveThemeFontSizeOverride("normal_font_size");
		label.RemoveThemeFontOverride("normal_font");
	}

	// Existing formatters use a small semantic set, including both black and white.
	// Resolve only those names in this view. Preserve package-specified hex colours.
	internal static string Ink(string text)
	{
		var style = DefaultVisual.Select(VisualArea.Item, ReadingTypography.Current, Game.TextLanguage)!;
		var dark = style.Paper != "F0DFBB";
		return text.Replace("[color=white]", $"[color=#{style.Ink}]")
			.Replace("[color=black]", $"[color=#{style.Ink}]")
			.Replace("[color=red]", $"[color=#{style.Accent}]")
			.Replace("[color=blue]", dark ? "[color=#9FD8FF]" : "[color=#244979]")
			.Replace("[color=cyan]", dark ? "[color=#97ECED]" : "[color=#145860]")
			.Replace("[color=yellow]", dark ? "[color=#FFE096]" : "[color=#7A4910]")
			.Replace("[color=green]", dark ? "[color=#ACEDAE]" : "[color=#1B583A]");
	}

	internal static void Goods(Control root, Label title, VirtualGrid grid, Label count, Label prompt)
	{
		foreach (var label in root.FindChildren("*", "Label").OfType<Label>()) JianghuBook.LabelStyle(label);
		JianghuBook.LabelStyle(title, true);
		title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		title.ClipText = true;
		JianghuBook.Place(title, 377, 135, 410, 76);
		var modes = root.GetNode<HBoxContainer>("ModeButtons");
		JianghuBook.Place(modes, 798, 135, 840, 72);
		foreach (var button in modes.GetChildren().OfType<Button>())
		{
			button.CustomMinimumSize = new(175, 68);
			JianghuBook.ActionStyle(button);
		}
		JianghuBook.Place(root.GetNode<Control>("Shopkeeper"), 152, 340, 224, 490);
		var categories = root.GetNode<VBoxContainer>("CategoryButtons");
		categories.AddThemeConstantOverride("separation", 3);
		JianghuBook.Place(categories, 394, 260, 190, 620);
		foreach (var button in categories.GetChildren().OfType<Button>())
		{
			button.CustomMinimumSize = new(180, 54);
			JianghuBook.ActionStyle(button, 24);
		}
		grid.GetParent<ScrollContainer>().AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
		var goods = root.GetNode<Panel>("GoodsPanel");
		goods.AddThemeStyleboxOverride("panel", new StyleBoxEmpty());
		JianghuBook.Place(goods, 610, 220, 1132, 656);
		JianghuBook.Place(count, 398, 215, 158, 48);
		prompt.AddThemeFontSizeOverride("font_size", 30);
		JianghuBook.Place(prompt, 610, 881, 457, 60);
	}

	internal static void PortraitStats(Label name, params Label[] stats)
	{
		foreach (var label in stats.Append(name))
		{
			label.LabelSettings = null;
			label.AddThemeFontSizeOverride("font_size", label == name ? 34 : 23);
			label.AddThemeConstantOverride("line_spacing", 1);
			label.AddThemeConstantOverride("outline_size", 6);
			label.AddThemeColorOverride("font_outline_color", new Color("211915"));
			label.AddThemeColorOverride("font_color", new Color(label == name ? "FFDEA0" : "FFF7E4"));
		}
	}

	internal static void Badge(Label label, string text)
	{
		label.Visible = text.Length != 0;
		label.Text = text;
		var width = Math.Clamp(14 + 19 * text.Length, 47, 169);
		label.AddThemeConstantOverride("outline_size", 0);
		label.AddThemeConstantOverride("line_spacing", 0);
		label.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color("163C39F7") });
		label.HorizontalAlignment = HorizontalAlignment.Center;
		label.VerticalAlignment = VerticalAlignment.Center;
		label.ClipText = true;
		label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		Place(label, 175 - width, 5, width, 40);
	}

	internal static void ItemName(Label label)
	{
		label.LabelSettings = null;
		label.MaxLinesVisible = 2;
		label.ClipText = true;
		label.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		label.AddThemeFontSizeOverride("font_size", 24);
		label.AddThemeConstantOverride("line_spacing", 0);
		label.AddThemeColorOverride("font_color", new Color("FFEFCA"));
		label.AddThemeConstantOverride("outline_size", 5);
		label.AddThemeColorOverride("font_outline_color", new Color("211915"));
		label.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color("1D1E19C9") });
		Place(label, 5, 96, 170, 82);
	}

	internal static void ActionStyle(Button button, int size = 30)
	{
		foreach (var state in new[] { "normal", "hover", "pressed", "disabled", "focus" })
			button.RemoveThemeStyleboxOverride(state);
		button.AddThemeFontSizeOverride("font_size", size);
	}

	// A visual confirmation belongs to one rendered context, including native pages.
	internal static Func<bool> Capture(Control node)
	{
		var owner = Game.CaptureOwner();
		var ui = UIRoot.Instance;
		var revision = ui.Themes.Revision;
		var layout = ui.PageTheme;
		var language = Game.Session.DisplayRevision;
		var prefs = ReadingTypography.Current;
		var viewport = node.GetViewport().GetVisibleRect();
		var size = node.GetWindow().Size;
		return () => owner.IsAlive(node) && node.IsVisibleInTree() && ui == UIRoot.Instance &&
			ui.Themes.Revision == revision && ui.PageTheme == layout && Game.Session.DisplayRevision == language &&
			prefs == ReadingTypography.Current && node.GetViewport().GetVisibleRect() == viewport && node.GetWindow().Size == size;
	}
}
