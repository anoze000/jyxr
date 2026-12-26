using Game.Application;
using Game.Content.Themes;
using Godot;
using System.Text;

namespace Game.Godot.Resources;

// All faces belong to one publication. Cache decoded files by their bytes, not the family
// name or OS path. Only the built-in face is shared across publications.
internal sealed class FontLibrary(FontCatalog catalog)
{
	private static readonly Lazy<FontFile> Bundled = new(() =>
		GD.Load<FontFile>("res://Resources/Fonts/Bundled/NotoSansCJKsc-Regular.otf"));
	internal static FontFile Readable => Bundled.Value;
	internal static Font LegacyOrDefault(FontVariation role)
	{
		var path = role.GetMeta("legacy_font", "").AsString();
		return path.Length > 0 && ResourceLoader.Exists(path) && GD.Load<FontFile>(path) is { } old
			? old : role.BaseFont;
	}
	internal FontCatalog Catalog => catalog;
	private readonly Dictionary<string, FontFile?> _decoded = [];
	private readonly Dictionary<string, Font> _resolved = [];

	private static FontFile? Decode(byte[] bytes, string name)
	{
		var font = new FontFile { ResourceName = name, AllowSystemFallback = false, Data = bytes };
		if (font.GetRids().Count > 0 && font.GetSupportedChars().Length != 0) return font;
		font.Dispose();
		return null;
	}

	private FontFile? Face(string id)
	{
		if (id == FontCatalog.Base) return Readable;
		if (catalog.Find(id) is not { Digest: { } digest } entry) return null;
		if (!_decoded.TryGetValue(digest, out var face))
		{
			_decoded[digest] = face = Decode(entry.CopyBytes()!, entry.File);
			if (face == null && Game.IsInitialized)
				Game.Logger.Warning($"{entry.Location} {entry.Id} 无可用字形，按序补字。");
		}
		return face;
	}

	internal Font Resolve(string id)
	{
		if (id == FontCatalog.Base) return Readable;
		if (_resolved.TryGetValue(id, out var existing)) return existing;
		var chain = catalog.Chain(id).Append(FontCatalog.Base).Select(Face).OfType<Font>().Distinct().ToArray();
		return _resolved[id] = chain.Length == 1 ? chain[0] : UI.LocaleFonts.Compose(chain[0], chain.Skip(1));
	}

	// Inspect the actual first matching RID of each face. HasChar on the chain
	// alone would attribute every fallback glyph to its first font.
	internal IEnumerable<string> Trace(string id, string locale, string use, string location, string text)
	{
		var ts = TextServerManager.GetPrimaryInterface();
		var faces = catalog.Chain(id).Append(FontCatalog.Base).Distinct()
			.Select(key => (Id: key, Rids: Face(key)?.GetRids())).ToArray();
		int offset = 0;
		foreach (var rune in text.EnumerateRunes())
		{
			var hit = faces.FirstOrDefault(f => f.Rids is { Count: > 0 } && ts.FontHasChar(f.Rids[0], rune.Value));
			var source = hit.Id == null ? "missing" : catalog.Find(hit.Id)?.Owner ?? "engine";
			yield return $"{locale} {use} {location}[{offset}] U+{rune.Value:X4} {hit.Id ?? "-"} {source}";
			offset += rune.Utf16SequenceLength;
		}
	}
}
