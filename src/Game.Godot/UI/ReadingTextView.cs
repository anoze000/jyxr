using Game.Core.Definitions;
using Game.Presentation.Reading;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

internal static class ReadingTextView
{
	// The caller owns width, focus and pagination. Use a dedicated RichTextLabel for a
	// button caption or hint; never put dynamic content into a BBCode source string.
	internal static ReadingLine Show(RichTextLabel label, IReadingText binding, ReadingLayout layout,
		bool colors = true)
	{
		return Paint(label, Render(label, binding, layout), colors);
	}

	internal static ReadingLine Render(RichTextLabel label, IReadingText binding, ReadingLayout layout, string? locale = null)
	{
		var font = label.GetThemeFont("normal_font");
		bool readable = ReadingTypography.For(label).ReadableFont;
		return binding.Render(layout, locale ?? Game.TextLanguage, code => ReadingTypography.Supports(font, code),
			(id, code) => ReadingTypography.Supports(Face(id, readable), code));
	}

	private static Font Face(string id, bool readable) =>
		readable ? FontLibrary.Readable : AssetResolver.Fonts.Resolve(id);

	internal static bool HintGlyph(string id, int code) =>
		ReadingTypography.Supports(Face(id, ReadingTypography.Current.ReadableFont), code);

	// A FontVariation does not implicitly apply its spacing to fallback faces.
	// Wrap each face, preserving its own baseline corrections and fallback order.
	private static Font Adjust(Font body, Font face, int spacing, int top, int bottom, bool inline)
	{
		var shift = inline ? LocaleFonts.Baseline(body, face) : (face as FontVariation)?.BaselineOffset ?? 0;
		if (!inline && spacing == 0 && top + bottom == 0) return face;
		return new FontVariation
		{
			BaseFont = face, SpacingGlyph = spacing, SpacingSpace = spacing,
			SpacingTop = top, SpacingBottom = bottom, BaselineOffset = shift,
			Fallbacks = [.. face.Fallbacks.Select(f => Adjust(body, f, spacing, top, bottom, inline))]
		};
	}

	// Resolve missing icons before the dialogue builds its scalar and fade coordinates.
	internal static ReadingLine ResolveIcons(ReadingLine line, string locale)
	{
		ReadingRun[]? runs = null;
		for (int i = 0; i < line.Runs.Count; i++)
		{
			var run = line.Runs[i];
			if (run.Icon == null || AssetResolver.LoadTexture(run.Icon, locale) != null) continue;
			runs ??= line.Runs.ToArray();
			runs[i] = run with { Icon = null };
		}
		return runs == null ? line : line with { Runs = runs };
	}

	internal static ReadingLine Paint(RichTextLabel label, ReadingLine line, bool colors = true,
		ReadingMotion? motion = null, DialogueRhythm? rhythm = null, string? iconLocale = null)
	{
		var preferences = ReadingTypography.For(label);
		motion ??= preferences.Motion;
		label.Text = string.Empty;
		label.Clear();
		ReadingRun[]? resolved = null;
		var normal = label.GetThemeFont("normal_font");
		var inherited = label.GetThemeFontSize("normal_font_size");
		bool light = label.GetThemeColor("default_color").Luminance < .35f;
		Dictionary<(Font, int, int, int), Font>? variations = null;
		int offset = 0;
		for (int index = 0; index < line.Runs.Count; index++)
		{
			var run = line.Runs[index];
			var type = run.Typography;
			var size = ReadingPositions.PointSize(type, inherited);
			var face = type?.Font is { } id ? Face(id, preferences.ReadableFont) : type == null ? normal : run.Style switch
			{
				ReadingStyle.Emphasis or ReadingStyle.Positive => label.GetThemeFont("bold_font"),
				ReadingStyle.Muted => label.GetThemeFont("italics_font"),
				_ => normal
			};
			label.PushContext();
			if (run.Inspection != null) label.PushMeta(index + 1);
			var styled = run.Style != ReadingStyle.Normal;
			if (colors && type?.Color is { } ink) label.PushColor(new Color(ink));
			else if (styled && colors) label.PushColor(run.Style switch
			{
				ReadingStyle.Emphasis => new Color(light ? "87321E" : "edc778"),
				ReadingStyle.Positive => new Color(light ? "135348" : "8cd4a5"),
				ReadingStyle.Warning => new Color(light ? "9A271E" : "ff9a80"),
				_ => new Color(light ? "605744" : "b6b8bd")
			});
			if (run.Term != null || run.Style == ReadingStyle.Warning) label.PushUnderline();
			if (run.Style is ReadingStyle.Emphasis or ReadingStyle.Positive) label.PushBold();
			if (run.Style == ReadingStyle.Muted) label.PushItalics();
			if (run.Icon != null && AssetResolver.LoadTexture(run.Icon, iconLocale ?? Game.TextLanguage) is { } texture)
			{
				label.AddImage(texture, size, size);
				offset++;
			}
			else
			{
				if (run.Icon != null)
				{
					resolved ??= line.Runs.ToArray();
					resolved[index] = run with { Icon = null };
				}
				if (type != null)
				{
					int stroke = type.Outline?.Width ?? 0, y = type.Shadow?.Y ?? 0;
					int top = Math.Max(stroke, -y), bottom = Math.Max(stroke, y);
					if (type.Spacing != 0 || top + bottom != 0 || face != normal)
					{
						var key = (face, type.Spacing, top, bottom);
						variations ??= [];
						if (!variations.TryGetValue(key, out var spaced))
							variations[key] = spaced = Adjust(normal, face, type.Spacing, top, bottom, face != normal);
						face = spaced;
					}
					label.PushFont(face, size);
					if (type.Outline is { } outline)
					{
						label.PushOutlineSize(outline.Width);
						if (colors) label.PushOutlineColor(new Color(outline.Color));
					}
				}
				var text = ReadingPositions.ForDisplay(ReadingTypography.Printable(face, run.Text));
				var gradient = colors ? type?.Gradient : null;
				var shadow = colors ? type?.Shadow : null;
				if (motion.Enabled(run.Motion) || gradient != null || shadow != null)
					label.PushCustomfx(new ReadingGlyphEffect
					{
						Kind = run.Motion, Options = motion, Rhythm = rhythm, Start = offset,
						Gradient = gradient == null ? null : ReadingPositions.FromParsed(text),
						EndColor = gradient == null ? default : new Color(gradient),
						PointSize = size, Label = shadow == null ? null : label,
						ShadowColor = shadow == null ? default : new Color(shadow.Color),
						ShadowOffset = shadow == null ? default : new Vector2(shadow.X, shadow.Y)
					}, new());
				label.AddText(text);
				offset += text.EnumerateRunes().Count();
			}
			label.PopContext();
		}
		return resolved == null ? line : line with { Runs = resolved };
	}
}
