using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

// Only the language owner selects the face. Never write into the project's Theme,
// a shared FontFile, a skin or the process-wide translation locale.
internal static class LocaleFonts
{
	private const string BodyPath = "res://assets/theme/fonts/default_ui_font.tres";
	private const string MartialPath = "res://assets/theme/fonts/martial_display_font.tres";
	private static readonly FontVariation Body = GD.Load<FontVariation>(BodyPath);
	private static readonly FontVariation Martial = GD.Load<FontVariation>(MartialPath);
	private static readonly Font Legacy = FontLibrary.LegacyOrDefault(Body);
	private static readonly Theme Original = new() { DefaultFont = WithBackups(Legacy) };
	private static readonly Theme Traditional = new() { DefaultFont = TraditionalFace(Body.Fallbacks) };
	private static readonly Font MartialFace = WithBackups(FontLibrary.LegacyOrDefault(Martial));
	internal static readonly Theme Live = new() { DefaultFont = Original.DefaultFont };

	private static Font WithBackups(Font font) => font == FontLibrary.Readable ? font :
		Compose(font, Body.Fallbacks.Append(FontLibrary.Readable));

	internal static Font Builtin(string alias, string? locale)
	{
		var font = For(locale).DefaultFont;
		return alias == "builtin.martial" && font == Original.DefaultFont ? MartialFace : font;
	}

	// Fixed themes belong to launcher drafts and subtitle snapshots. The game
	// uses its own live theme, including children of CanvasLayer / Node2D.
	internal static Theme For(string? locale)
	{
		var tag = LanguageTag.TryNormalize(locale);
		return tag is "zh-TW" or "zh-HK" or "zh-MO" or "zh-Hant" ||
			tag?.StartsWith("zh-Hant-", StringComparison.Ordinal) == true ? Traditional : Original;
	}

	internal static void UseGame(string? locale)
	{
		var next = Select("body", locale);
		if (Live.DefaultFont != next) Live.DefaultFont = next;
	}

	internal static Font Select(string use, string? locale, string? target = null, bool readable = false)
	{
		if (readable) return FontLibrary.Readable;
		var fonts = AssetResolver.Fonts;
		var rule = fonts.Catalog.Match(use, locale, target) ??
			(use == "body" ? null : fonts.Catalog.Match("body", locale, target));
		if (rule != null) return fonts.Resolve(rule.Font);
		if (fonts.Catalog.PortableDefault) return FontLibrary.Readable;
		return For(locale).DefaultFont;
	}

	internal static Theme Snapshot(string use, string locale, string target, bool readable)
	{
		var font = Select(use, locale, target, readable);
		var standard = For(locale);
		return standard.DefaultFont == font ? standard : new Theme { DefaultFont = font };
	}

	internal static void Attach(Node node)
	{
		if (node is Control control) control.Theme ??= Live;
	}

	internal static void Display(string use, params Label[] labels)
	{
		// Battle windows are instantiated for one fight. Keep authored sizes,
		// outlines and colors; an explicit third-party font always wins.
		foreach (var label in labels)
		{
			if (label.LabelSettings is not { } style || style.Font != Martial) continue;
			var copy = (LabelSettings)style.Duplicate();
			var font = Select(use, Game.TextLanguage, use == "skill" ? "battle" : "settlement");
			copy.Font = font == Original.DefaultFont ? MartialFace : font;
			label.LabelSettings = copy;
		}
	}

	internal static Font TraditionalFace(IEnumerable<Font> backups)
	{
		// Prefer the configured TC face, then another installed CJK face with
		// real coverage. HasChar on a chain would incorrectly accept a subset.
		var faces = backups.ToArray();
		var best = faces.Where(f => f.ResourceName is "zh-Hant" or "zh-Hans")
			.OrderByDescending(f => f.ResourceName == "zh-Hant").FirstOrDefault(CoversTraditional);
		return best == null ? FontLibrary.Readable :
			Compose(best, faces.Where(f => f != best).Append(FontLibrary.Readable).Append(Legacy).Distinct());
	}

	private static bool CoversTraditional(Font face)
	{
		var ids = face.GetRids();
		var server = TextServerManager.GetPrimaryInterface();
		return ids.Count > 0 && "中文體學習劍氣醫藥門關選擇傳說".All(c => server.FontHasChar(ids[0], c));
	}

	internal static Font Compose(Font primary, IEnumerable<Font> backups)
	{
		return new FontVariation { BaseFont = primary, Fallbacks = [.. backups.Select(other => Align(primary, other))] };
	}

	// The legacy subset and a full system font can have the same family name
	// but different Han ink centers. Measure once, in units of the fallback's
	// line height. No control positions, per-character offsets or fixed pixels.
	private static Font Align(Font primary, Font other)
	{
		float shift = Baseline(primary, other);
		return shift == 0 ? other : new FontVariation { BaseFont = other, BaselineOffset = shift };
	}

	internal static float Baseline(Font primary, Font other)
	{
		if (primary == other) return 0;
		const int size = 64;
		var left = primary.GetRids();
		var right = other.GetRids();
		if (left.Count == 0 || right.Count == 0 || left[0] == right[0]) return 0;
		var ts = TextServerManager.GetPrimaryInterface();
		var a = left[0];
		var b = right[0];
		float Center(Rid rid, int code)
		{
			var glyph = ts.FontGetGlyphIndex(rid, size, code, 0);
			var scale = new Vector2I(size, 0);
			ts.FontRenderGlyph(rid, scale, glyph);
			return ts.FontGetGlyphOffset(rid, scale, glyph).Y + ts.FontGetGlyphSize(rid, scale, glyph).Y / 2;
		}
		var deltas = new List<float>();
		foreach (var code in "中田目日国")
			if (ts.FontHasChar(a, code) && ts.FontHasChar(b, code))
				deltas.Add(Center(a, code) - Center(b, code));
		if (deltas.Count < 3) return 0;
		deltas.Sort();
		float shift = deltas[deltas.Count / 2], height = other.GetHeight(size);
		return height <= 0 || Math.Abs(shift) < 1 || Math.Abs(shift) > height / 4 ? 0 : shift / height;
	}
}
