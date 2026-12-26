using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// Overrides belong to this control. Never edit a shared font, theme or MOD resource.
internal sealed class ReadingTypography(RichTextLabel label, string? purpose = null, string? target = null)
{
	private static readonly string[] Faces = ["normal", "bold", "italics", "bold_italics"];
	private readonly List<Action> _restore = [];
	private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<RichTextLabel, ReadingPreferences> Applied = new();
	internal static ReadingPreferences For(RichTextLabel control) =>
		Applied.TryGetValue(control, out var prefs) ? prefs : Current;

	private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<RichTextLabel, ThemeRuntime> Skins = new();
	internal static void BindSkin(RichTextLabel control, ThemeRuntime? skin)
	{
		if (skin == null) Skins.Remove(control);
		else Skins.AddOrUpdate(control, skin);
	}

	// Keep the reading session's rollback independent of transient theme overrides.
	private void Restyle(Action write)
	{
		if (Skins.TryGetValue(label, out var skin)) skin.Restyle(label, write);
		else write();
	}

	internal void Restore() => Restyle(RestoreReading);

	private void RestoreReading()
	{
		Applied.Remove(label);
		foreach (var undo in _restore) undo();
		_restore.Clear();
	}

	internal void Apply(ReadingLayout layout, ReadingPreferences preferences, string? locale = null) =>
		Restyle(() => ApplyReading(layout, preferences, locale));

	private void ApplyReading(ReadingLayout layout, ReadingPreferences preferences, string? locale)
	{
		RestoreReading();
		locale ??= Game.TextLanguage;
		var metrics = preferences.Metrics(layout);
		var oldLanguage = label.Language;
		var oldWrap = label.AutowrapMode;
		_restore.Add(() => { label.Language = oldLanguage; label.AutowrapMode = oldWrap; });
		if (string.IsNullOrEmpty(oldLanguage)) label.Language = locale;
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		var use = purpose ?? (layout switch { ReadingLayout.Label => "option", ReadingLayout.Hint => "hint", _ => "body" });
		bool readable = preferences.ReadableFont && use != "title";
		Applied.AddOrUpdate(label, preferences with { ReadableFont = readable });
		var body = LocaleFonts.Select(use, locale, target, readable);
		bool selected = readable || body != LocaleFonts.For(locale).DefaultFont;
		foreach (string face in Faces)
		{
			string key = face + "_font_size";
			if (metrics.Size is int size)
			{
				int old = label.GetThemeFontSize(key);
				bool local = label.HasThemeFontSizeOverride(key);
				_restore.Add(() =>
				{
					if (local) label.AddThemeFontSizeOverride(key, old);
					else label.RemoveThemeFontSizeOverride(key);
				});
				label.AddThemeFontSizeOverride(key, size);
			}

			string name = face + "_font";
			var font = label.GetThemeFont(name);
			bool overridden = label.HasThemeFontOverride(name);
			if (!overridden && font == body) continue; // Follow the live theme, including later changes.
			_restore.Add(() =>
			{
				if (overridden) label.AddThemeFontOverride(name, font);
				else label.RemoveThemeFontOverride(name);
			});
			label.AddThemeFontOverride(name, selected ? body : WithFallback(font, body));
		}
		if (metrics.Gap is int gap)
		{
			int old = label.GetThemeConstant("line_separation");
			bool local = label.HasThemeConstantOverride("line_separation");
			_restore.Add(() =>
			{
				if (local) label.AddThemeConstantOverride("line_separation", old);
				else label.RemoveThemeConstantOverride("line_separation");
			});
			label.AddThemeConstantOverride("line_separation", gap);
		}

		if (preferences.Palette == ReadingPalette.Original) return;
		bool night = preferences.Palette == ReadingPalette.Night;
		var ink = label.GetThemeColor("default_color");
		var paper = label.GetThemeStylebox("normal");
		bool ownInk = label.HasThemeColorOverride("default_color"), ownPaper = label.HasThemeStyleboxOverride("normal");
		_restore.Add(() =>
		{
			if (ownInk) label.AddThemeColorOverride("default_color", ink);
			else label.RemoveThemeColorOverride("default_color");
			if (ownPaper) label.AddThemeStyleboxOverride("normal", paper);
			else label.RemoveThemeStyleboxOverride("normal");
		});
		label.AddThemeColorOverride("default_color", night ? new Color("edd9b1") : Colors.White);
		label.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = night ? new Color("191c21") : Colors.Black });
	}

	internal static ReadingPreferences Current => Game.IsInitialized ? Game.UserSettings.Reading : ReadingPreferences.Default;

	private static readonly global::System.Runtime.CompilerServices.ConditionalWeakTable<Font,
		global::System.Runtime.CompilerServices.ConditionalWeakTable<Font, FontVariation>> Fonts = new();
	// A skin's own faces win. Never reuse a wrapper from another language.
	private static Font WithFallback(Font source, Font body)
	{
		if (source == ThemeDB.GetProjectTheme()?.DefaultFont || source == LocaleFonts.Live.DefaultFont) return body;
		if (source == body || source.Fallbacks.Contains(body)) return source;
		var cache = Fonts.GetOrCreateValue(source);
		if (cache.TryGetValue(body, out var existing)) return existing;
		var original = source;
		for (int i = 0; i < 16 && original is FontVariation { BaseFont: { } parent } && original.Fallbacks.Count == 0; i++)
			original = parent;
		return cache.GetValue(body, key => new FontVariation { BaseFont = source, Fallbacks = [.. original.Fallbacks, key] });
	}

	private static readonly HashSet<(ulong, int)> Missing = [];

	internal static bool Supports(Font font, int code)
	{
		// Joiners and variation selectors affect shaping, not standalone glyphs.
		if (global::System.Text.Rune.IsWhiteSpace(new(code)) || code is 0x200B or 0x200C or 0x200D or 0x2060 or
			>= 0xFE00 and <= 0xFE0F or >= 0xE0100 and <= 0xE01EF || font.HasChar(code)) return true;
		if (Game.IsInitialized && Missing.Count < 256 && Missing.Add((font.GetInstanceId(), code)))
			Game.Logger.Warning($"字体 {font.GetFontName()} 缺字 U+{code:X4}（{Game.TextLanguage}），尝试备用文本或问号。");
		return false;
	}

	// A plain snapshot has no alternative translation. Keep one scalar per
	// missing glyph so page offsets still refer to the same source positions.
	internal static string Printable(Font font, string text)
	{
		global::System.Text.StringBuilder? copy = null;
		int offset = 0;
		foreach (var rune in text.EnumerateRunes())
		{
			if (!Supports(font, rune.Value))
			{
				copy ??= new global::System.Text.StringBuilder(text.Length).Append(text, 0, offset);
				copy.Append('?');
			}
			else copy?.Append(text, offset, rune.Utf16SequenceLength);
			offset += rune.Utf16SequenceLength;
		}
		return copy?.ToString() ?? text;
	}
}
