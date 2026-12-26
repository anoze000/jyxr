using System.Globalization;
using Game.Application.Mods;
using Game.Content.Loading;

namespace Game.Godot.UI.ModLauncher;

internal sealed class LauncherText(string? tag)
{
	private readonly ClientText _book = ClientText.ForLauncher(tag);
	internal string Language => _book.Language;
	internal string Get(string key, params object[] args) => _book[key, args];

	private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModContext, ModLegalNotice> _notices = new();
	internal ModLegalNotice Notice(ModContext mod) => _notices.GetValue(mod, m => ModLegalNotice.Read(m, Language));
	internal string Summary(ModLegalNotice notice) => notice.Notice ?? Get(notice.Source switch
	{
		NoticeSource.Invalid => "legal.invalid",
		NoticeSource.Mismatch => "legal.mismatch",
		_ => "legal.none"
	});

	// Scanning creates fresh contexts. Cache only the two visible strings, never
	// hold an entire book while the player is browsing the launcher.
	private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ModContext, ModManifest> _listings = new();

	internal ModManifest Listing(ModContext mod) => _listings.GetValue(mod, ReadListing);

	private ModManifest ReadListing(ModContext mod)
	{
		var m = mod.Manifest;
		if (m.NameKey == null && m.DescriptionKey == null) return m;
		try
		{
			var pack = LanguagePackLoader.ReadPackage(new(mod.ModId, mod.ModDirectoryPath, m.Type == ModType.Game)
			{
				EnableLanguages = true, ModVersion = m.Version,
				LanguageKeyDirectory = mod.ProjectDataRoot.LanguageKeyDirectory
			});
			return m with
			{
				Name = pack.Listing(Language, m.NameKey, m.Name),
				Description = m.Description == null ? null : pack.Listing(Language, m.DescriptionKey, m.Description)
			};
		}
		catch (ContentLoadException) { return m; }
	}

	internal string Explain(ModDiagnostic issue) => Get("launcher." + issue.Code, issue.Arguments);

	internal string Failure(Exception error, string fallback)
	{
		if (error is UnauthorizedAccessException) return Get("launcher.denied");
		if (ModDiagnostic.From(error) is not { } issue) return Get(fallback);
		return Get(fallback) + " " + Explain(issue);
	}

	internal static string Name(string tag)
	{
		string native;
		try
		{
			native = tag switch
			{
				"zh-Hans" => "简体中文",
				"zh-Hant" => "繁體中文",
				"en" => "English",
				_ => CultureInfo.GetCultureInfo(tag).NativeName
			};
		}
		catch (CultureNotFoundException) { return tag; }
		return native == tag ? tag : $"{native}  ·  {tag}";
	}
}
