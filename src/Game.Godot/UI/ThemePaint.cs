using Game.Content.Themes;
using Game.Godot.Resources;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

/// <summary>Only writes local overrides. Each change owns its rollback, including scene-local resources.</summary>
internal sealed class ThemePaint(Control node)
{
	private readonly Stack<Action> _undo = [];
	private Tween? _fade;
	internal Color? NativeBarTint { get; set; }

	internal void Restore()
	{
		if (!GodotObject.IsInstanceValid(node)) return;
		node.BeginBulkThemeOverride();
		try { Clear(); }
		finally { node.EndBulkThemeOverride(); }
	}

	private void Clear()
	{
		if (_fade?.IsValid() == true) _fade.Kill();
		_fade = null;
		while (_undo.TryPop(out var undo)) undo();
	}

	private void Override<T>(string name, T value, Func<StringName, bool> has, Func<StringName, T> get,
		Action<StringName, T> put, Action<StringName> remove)
	{
		StringName key = name;
		if (has(key))
		{
			var old = get(key);
			_undo.Push(() => put(key, old));
		}
		else _undo.Push(() => remove(key));
		put(key, value);
	}

	private void Box(string name, StyleBox box) => Override(name, box, node.HasThemeStyleboxOverride,
		k => node.GetThemeStylebox(k), node.AddThemeStyleboxOverride, node.RemoveThemeStyleboxOverride);
	private void Constant(string name, int value) => Override(name, value, node.HasThemeConstantOverride,
		k => node.GetThemeConstant(k), node.AddThemeConstantOverride, node.RemoveThemeConstantOverride);
	private void Ink(string name, Color color) => Override(name, color, node.HasThemeColorOverride,
		k => node.GetThemeColor(k), node.AddThemeColorOverride, node.RemoveThemeColorOverride);
	private static readonly string[] Faces = ["normal_", "bold_", "italics_", "bold_italics_", "mono_"];
	private static readonly string[] ButtonBoxes = ["normal", "hover", "pressed", "hover_pressed", "disabled"];

	internal void Apply(ControlStyle style, ThemeScope scope, string? language, ReadingPreferences prefs,
		bool animate, string role, string page)
	{
		Color? prior = animate && style.Duration > 0 && node is Button &&
			node.GetThemeStylebox("normal") is StyleBoxFlat old ? old.BgColor : null;
		node.BeginBulkThemeOverride();
		try
		{
			Clear();
			if (style.Values.Count == 0 && !style.Contrast && node is not BaseButton) return;
			Color? ColorOf(string field) => style.Text(field) is { } hex ? new Color(hex) : null;
			var tint = ColorOf("tint");
			var texture = style.Text("texture") is { } alias ? AssetResolver.LoadThemeTexture(alias, scope) : null;
			var paper = style.Contrast ? Colors.Black : ColorOf("background");
			var edge = style.Contrast ? Colors.White : ColorOf("borderColor");
			int? width = style.Number("borderWidth"), pad = style.Number("padding"), radius = style.Number("radius");
			if (style.Contrast) width = Math.Max(2, width ?? 0);
			bool surface = paper != null || edge != null || width != null || pad != null || radius != null;
			var typed = node is RichTextLabel rich ? ReadingTypography.For(rich) : prefs;
			var metrics = role == "hint" || page == "inspector" ? typed.Hint :
				page == "choice" && role == "ink-button" ? typed.Option : typed.Body;
			var font = prefs.ReadableFont && page != "title" ? FontLibrary.Readable :
				style.Text("font") is { } name ? AssetResolver.LoadThemeFont(name, scope, language) : null;
			var size = style.Number("fontSize");
			var ink = style.Contrast ? Colors.White : ColorOf("textColor");

			void Surface(string key)
			{
				if (!surface) return;
				var original = node.GetThemeStylebox(key);
				// A border or margin alone must not erase a native texture (e.g. ink tabs).
				// Texture boxes have no independent flat border; keep the artist's edge.
				if (paper == null && original is StyleBoxTexture textured)
				{
					if (pad.HasValue)
					{
						var inset = (StyleBoxTexture)textured.Duplicate();
						inset.SetContentMarginAll(pad.Value);
						Box(key, inset);
					}
					return;
				}
				var box = original is StyleBoxFlat flat ? (StyleBoxFlat)flat.Duplicate() :
					new StyleBoxFlat { BgColor = Colors.Transparent };
				if (paper.HasValue) box.BgColor = paper.Value;
				if (edge.HasValue) box.BorderColor = edge.Value;
				if (width.HasValue) box.SetBorderWidthAll(width.Value);
				if (pad.HasValue) box.SetContentMarginAll(pad.Value);
				if (radius.HasValue) box.SetCornerRadiusAll(radius.Value);
				if (prior is Color from && paper.HasValue && from != box.BgColor)
				{
					var to = box.BgColor;
					box.BgColor = from;
					_fade ??= node.CreateTween().SetParallel();
					_fade.TweenProperty(box, "bg_color", to, style.Duration / 1000.0);
				}
				Box(key, box);
			}

			void TextFace(string prefix)
			{
				if (size is int px) Override(prefix + "font_size", px, node.HasThemeFontSizeOverride,
					k => node.GetThemeFontSize(k), node.AddThemeFontSizeOverride, node.RemoveThemeFontSizeOverride);
				if (font != null) Override(prefix + "font", font, node.HasThemeFontOverride,
					k => node.GetThemeFont(k), node.AddThemeFontOverride, node.RemoveThemeFontOverride);
			}

			switch (node)
			{
				case Label { LabelSettings: { } oldSettings } label:
					if (ink == null && size == null && font == null) break;
					var settings = (LabelSettings)oldSettings.Duplicate();
					if (ink.HasValue) settings.FontColor = ink.Value;
					if (size.HasValue) settings.FontSize = size.Value;
					if (font != null) settings.Font = font;
					_undo.Push(() => label.LabelSettings = oldSettings);
					label.LabelSettings = settings;
					break;
				case Label or LineEdit:
					TextFace("");
					if (ink.HasValue) Ink("font_color", ink.Value);
					if (style.Contrast) Surface("normal");
					break;
				case RichTextLabel:
					size = metrics.Size ?? size;
					foreach (var face in Faces) TextFace(face);
					if ((metrics.Gap ?? style.Number("lineGap")) is int gap) Constant("line_separation", gap);
					if (typed.Palette == ReadingPalette.Night)
					{
						ink = new Color("edd9b1");
						Box("normal", new StyleBoxFlat { BgColor = new Color("191c21") });
					}
					else if (style.Contrast) Surface("normal");
					if (ink.HasValue) Ink("default_color", ink.Value);
					break;
				case Button:
					TextFace("");
					if (surface && style.State.HasFlag(VisualState.Focus))
						Box("focus", new StyleBoxEmpty()); // Draw the outline above, never darken an authored fill.
					foreach (string key in ButtonBoxes)
					{
						Surface(key);
						if (ink.HasValue) Ink(key == "normal" ? "font_color" : $"font_{key}_color", ink.Value);
					}
					if (ink.HasValue) Ink("font_focus_color", ink.Value);
					break;
				case Panel or PanelContainer:
					if (texture != null && !style.Contrast)
					{
						var box = new StyleBoxTexture { Texture = texture, ModulateColor = tint ?? Colors.White };
						if (pad.HasValue) box.SetContentMarginAll(pad.Value);
						Box("panel", box);
					}
					else Surface("panel");
					break;
				case ItemList:
					Surface("panel");
					if (style.Number("spacing") is int distance) Constant("v_separation", distance);
					break;
				case BoxContainer or GridContainer:
					if (style.Number("spacing") is int spacing)
					{
						if (node is GridContainer) { Constant("h_separation", spacing); Constant("v_separation", spacing); }
						else Constant("separation", spacing);
					}
					break;
				case ScrollBar or ProgressBar:
					bool scroll = node is ScrollBar;
					Surface(scroll ? "scroll" : "background");
					if (scroll) Surface("scroll_focus");
					if (style.Contrast) tint = Colors.White;
					if (tint.HasValue)
					{
						if (node is ProgressBar)
						{
							NativeBarTint = node.Modulate;
							_undo.Push(() => { node.Modulate = NativeBarTint!.Value; NativeBarTint = null; });
							node.Modulate = Colors.White;
						}
						var fill = new StyleBoxFlat { BgColor = tint.Value };
						Box(scroll ? "grabber" : "fill", fill);
						if (scroll) { Box("grabber_highlight", fill); Box("grabber_pressed", fill); }
					}
					break;
				case VirtualGrid grid:
					var height = grid.CellSize.Y;
					var separation = grid.Separation.Y;
					_undo.Push(() => grid.SetRowMetrics(height, separation));
					grid.SetRowMetrics(style.Number("rowHeight") ?? height, style.Number("spacing") ?? separation);
					break;
			}

			if (node is TextureButton or TextureRect)
			{
				if (tint.HasValue)
				{
					var oldTint = node.SelfModulate;
					_undo.Push(() => node.SelfModulate = oldTint);
					node.SelfModulate = tint.Value;
				}
				if (texture != null && node is TextureRect art)
				{
					var original = art.Texture;
					_undo.Push(() => art.Texture = original);
					art.Texture = texture;
				}
				if (texture != null && node is TextureButton button)
				{
					var original = (button.TextureNormal, button.TextureHover, button.TexturePressed, button.TextureDisabled);
					_undo.Push(() => (button.TextureNormal, button.TextureHover, button.TexturePressed, button.TextureDisabled) = original);
					button.TextureNormal = button.TextureHover = button.TexturePressed = button.TextureDisabled = texture;
				}
			}
			if (node is BaseButton && (style.State & (VisualState.Focus | VisualState.Disabled)) != 0 &&
				(style.Values.Count != 0 || style.Contrast))
			{
				bool disabled = style.State.HasFlag(VisualState.Disabled);
				void Marker()
				{
					var bounds = new Rect2(Vector2.Zero, node.Size).Grow(-4);
					if (!bounds.HasArea()) return;
					if (disabled)
					{
						var at = new Vector2(bounds.End.X - 7, bounds.Position.Y + 7);
						node.DrawCircle(at, 7, Colors.Black);
						node.DrawCircle(at, 6, Colors.White, false, 1.5f);
						node.DrawLine(at + new Vector2(-4, 4), at + new Vector2(4, -4), Colors.White, 2);
					}
					else
					{
						node.DrawRect(bounds, Colors.Black, false, 4);
						node.DrawRect(bounds, Colors.White, false, 2);
					}
				}
				node.Draw += Marker;
				_undo.Push(() => { node.Draw -= Marker; node.QueueRedraw(); });
				node.QueueRedraw();
			}
		}
		finally { node.EndBulkThemeOverride(); }
	}
}
