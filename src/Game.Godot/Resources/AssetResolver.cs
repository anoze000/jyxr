using Game.Application;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Core.Definitions;
using Game.Core.Model.Character;
using Godot;
using System.IO;

namespace Game.Godot.Resources;

public static class AssetResolver
{
	public static MediaIndex Media { get; private set; } = null!;
	public static ThemeResourceCatalog Themes => Media?.Themes ?? ThemeResourceCatalog.Empty;
	internal static FontLibrary Fonts { get; private set; } = new(FontCatalog.Empty);

	public static Font? LoadThemeFont(string alias, ThemeScope scope, string? language = null)
	{
		if (ThemeCatalog.TryResource(alias, scope, "font", out _))
			return UI.LocaleFonts.Builtin(alias, language ?? (scope == ThemeScope.Game ? Game.TextLanguage : null));
		return scope == ThemeScope.Game && Fonts.Catalog.IsPublic(alias) ? Fonts.Resolve(alias[5..]) : null;
	}
	private const long DesktopTextureBudgetBytes = 256L * 1024 * 1024;
	private const long MobileTextureBudgetBytes = 128L * 1024 * 1024;
	private const int MaximumFailureEntries = 1024;

	private static TextureCache _textureCache = new(DesktopTextureBudgetBytes);
	private static readonly Dictionary<(MediaAssetKind Kind, string Reference), string> SourcesByReference = [];
	private static readonly Dictionary<string, WeakRef> ExternalAudio = new(StringComparer.Ordinal);
	private static readonly HashSet<(MediaAssetKind AssetKind, string Key, MediaFailureKind Kind)> MediaFailures = [];
	private static readonly Queue<(MediaAssetKind AssetKind, string Key, MediaFailureKind Kind)> RecentFailures = [];

	internal static MediaIndex PrepareMedia(LoadedModContent content, IDiagnosticLogger logger)
	{
		// Use the actual decoded dimensions, before publishing or touching the running cache.
		var patches = content.Themes.Resources.Where(s => s.Kind == "ninePatch").ToLookup(s => s.Key);
		Dictionary<string, Vector2I>? sizes = patches.Count == 0 ? null : new(StringComparer.Ordinal);
		var index = content.BuildMediaIndex(static path => ResourceLoader.Exists(path),
			(kind, path) => CanRead(kind, path, sizes));
		foreach (var entry in index.Entries)
		{
			if (entry.Diagnostic is { } problem) logger.Warning(problem);
			if (sizes == null || entry.Kind != MediaAssetKind.Texture || entry.Frame != 0 || entry.Source == null)
				continue;
			foreach (var patch in patches[entry.Key])
			{
				var size = sizes[entry.Source.Path];
				var edges = patch.Borders;
				if (edges[0] + edges[2] >= size.X || edges[1] + edges[3] >= size.Y)
					throw new ContentLoadException($"{patch.Location}.borders：{entry.Source.Path} " +
						$"({size.X}×{size.Y}) 九宫格必须保留中心区域。");
			}
		}
		return index;
	}

	private static bool CanRead(MediaAssetKind kind, string path, Dictionary<string, Vector2I>? sizes)
	{
		if (path.StartsWith("res://", StringComparison.Ordinal))
		{
			var resource = ResourceLoader.Load(path, cacheMode: ResourceLoader.CacheMode.Ignore);
			if (sizes != null && resource is Texture2D texture)
				sizes[path] = new(texture.GetWidth(), texture.GetHeight());
			return kind switch
			{
				MediaAssetKind.Texture => resource is Texture2D,
				MediaAssetKind.Audio => resource is AudioStream,
				MediaAssetKind.Video => resource is VideoStream,
				_ => resource is AnimationLibrary,
			};
		}
		if (kind == MediaAssetKind.Audio)
		{
			using var stream = LoadExternalAudio(path);
			return stream != null;
		}
		using var image = new Image();
		if (image.Load(path) != Error.Ok || image.IsEmpty()) return false;
		if (sizes != null) sizes[path] = image.GetSize();
		return true;
	}

	internal static void InitializeMedia(MediaIndex index, long? cacheBudgetBytes = null)
	{
		var defaultBudget = Game.IsMobilePlatform ? MobileTextureBudgetBytes : DesktopTextureBudgetBytes;
		var cache = new TextureCache(cacheBudgetBytes ?? defaultBudget);
		ThemePageMedia.ReleaseAll();
		Fonts = new(index.Fonts);
		Media = index;
		_textureCache.Dispose();
		_textureCache = cache;
		foreach (var reference in ExternalAudio.Values) reference.Dispose();
		ExternalAudio.Clear();
		SourcesByReference.Clear();
		MediaFailures.Clear();
		RecentFailures.Clear();
		RegisterTextureCacheMonitors();
	}

	public static Texture2D? LoadTexture(string? reference) => LoadTexture(reference, Game.TextLanguage);

	// Resolve against this publication, never against the loadout that happened to import a preference.
	public static Texture2D? LoadThemeTexture(string alias, ThemeScope scope)
	{
		if (ThemeCatalog.TryResource(alias, scope, "texture", out var path))
			return Game.IsInitialized ? TextureAt(path, alias) : ResourceLoader.Load<Texture2D>(path!);
		return scope == ThemeScope.Game && Themes.PublicTextures.TryGetValue(alias, out var slot)
			? LoadTexture(slot.Key) : null;
	}

	internal static Texture2D? LoadTexture(string? reference, string locale)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var normalizedReference = reference.Trim();
		return TextureAt(ResolveMediaPath(normalizedReference, MediaAssetKind.Texture, locale), normalizedReference);
	}

	internal static Texture2D? LoadPreview(MediaPreview preview, string key) =>
		preview.Lookup(Media, key) is { } source ? LoadExternalTexture(source.Path) : null;

	// Launcher previews may describe a different loadout. Never publish that index or
	// cache a thumbnail as a gameplay texture. Missing optional art uses a placeholder.
	internal static Texture2D? ThemeThumbnail(ThemeChoices choices, string key, string locale)
	{
		if (choices.Preview(key, locale) is not { } source) return null;
		if (source.Imported) return ResourceLoader.Exists(source.Path)
			? ResourceLoader.Load<Texture2D>(source.Path, cacheMode: ResourceLoader.CacheMode.Ignore) : null;
		using var image = new Image();
		if (new FileInfo(source.Path) is not { Exists: true, Length: > 0 } ||
			image.Load(source.Path) != Error.Ok || image.IsEmpty()) return null;
		float scale = Math.Min(1f, Math.Min(960f / image.GetWidth(), 540f / image.GetHeight()));
		if (scale < 1) image.Resize(Math.Max(1, (int)(image.GetWidth() * scale)), Math.Max(1, (int)(image.GetHeight() * scale)));
		return ImageTexture.CreateFromImage(image);
	}

	public static Texture2D? LoadFrame(string key, string action, string direction, int frame)
	{
		var frames = Media.Frames(key, action, direction);
		if (frame < 1 || frame > frames.Count) return null;
		return TextureAt(frames[frame - 1].Source?.Path, $"{key}/{action}/{direction}#{frame}");
	}

	private static Texture2D? TextureAt(string? source, string reference)
	{
		if (source is null || MediaFailures.Contains((MediaAssetKind.Texture, source, MediaFailureKind.Source)))
		{
			return null;
		}

		if (_textureCache.TryGet(source, out var cached))
		{
			return cached;
		}

		var isImported = source.StartsWith("res://", StringComparison.Ordinal);
		var texture = isImported
			? ResourceLoader.Load<Texture2D>(source)
			: LoadExternalTexture(source);
		if (texture is null)
		{
			RememberMediaFailure(MediaAssetKind.Texture, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Texture reference '{reference}' could not be loaded. Resolved path: {source}");
			return null;
		}

		_textureCache.Add(source, texture);
		return texture;
	}

	private static string? ResolveMediaPath(string reference, MediaAssetKind assetKind, string? locale = null)
	{
		// Localized entries (including misses) are already resolved per assembly and locale.
		if (Media.HasVariants(assetKind, reference))
			return Media.Resolve(assetKind, reference, locale).Source?.Path;
		var key = (assetKind, reference);
		if (SourcesByReference.TryGetValue(key, out var cached))
		{
			return cached;
		}

		if (MediaFailures.Contains((assetKind, reference, MediaFailureKind.Reference)))
		{
			return null;
		}

		var resolution = Media.Resolve(assetKind, reference);
		var source = resolution.Source?.Path;
		if (source is null)
		{
			if (resolution.DeclaredBy == null)
				Game.Logger.Warning($"{assetKind} '{reference}': {resolution.Diagnostic}");
			RememberMediaFailure(assetKind, reference, MediaFailureKind.Reference);
			return null;
		}

		SourcesByReference.Add(key, source);
		return source;
	}

	private static void RememberMediaFailure(MediaAssetKind assetKind, string key, MediaFailureKind kind)
	{
		var failure = (assetKind, key, kind);
		if (!MediaFailures.Add(failure))
		{
			return;
		}

		RecentFailures.Enqueue(failure);
		while (RecentFailures.Count > MaximumFailureEntries)
		{
			MediaFailures.Remove(RecentFailures.Dequeue());
		}
	}

	private static void RegisterTextureCacheMonitors()
	{
		if (Performance.HasCustomMonitor("assets/texture_cache/retained_bytes"))
		{
			return;
		}

		Performance.AddCustomMonitor("assets/texture_cache/retained_bytes", Callable.From(() => _textureCache.RetainedBytes));
		Performance.AddCustomMonitor("assets/texture_cache/budget_bytes", Callable.From(() => _textureCache.BudgetBytes));
		Performance.AddCustomMonitor("assets/texture_cache/retained_groups", Callable.From(() => _textureCache.RetainedGroupCount));
		Performance.AddCustomMonitor("assets/texture_cache/sources", Callable.From(() => _textureCache.SourceCount));
		Performance.AddCustomMonitor("assets/texture_cache/hits", Callable.From(() => _textureCache.Hits));
		Performance.AddCustomMonitor("assets/texture_cache/weak_hits", Callable.From(() => _textureCache.WeakHits));
		Performance.AddCustomMonitor("assets/texture_cache/source_loads", Callable.From(() => _textureCache.Loads));
		Performance.AddCustomMonitor("assets/texture_cache/evictions", Callable.From(() => _textureCache.Evictions));
	}

	private static ImageTexture? LoadExternalTexture(string path)
	{
		using var image = new Image();
		var error = image.Load(path);
		if (error != Error.Ok)
		{
			Game.Logger.Warning($"Failed to load external texture '{path}': {error}");
			return null;
		}

		image.FixAlphaEdges();
		return ImageTexture.CreateFromImage(image);
	}

	public static AudioStream? LoadAudio(string? reference, string? voiceLocale = null)
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var source = ResolveMediaPath(reference.Trim(), MediaAssetKind.Audio, voiceLocale);
		if (source is null || MediaFailures.Contains((MediaAssetKind.Audio, source, MediaFailureKind.Source)))
		{
			return null;
		}

		if (ExternalAudio.TryGetValue(source, out var referenceToStream) &&
			referenceToStream.GetRef().AsGodotObject() is AudioStream cached)
		{
			return cached;
		}

		var isImported = source.StartsWith("res://", StringComparison.Ordinal);
		var stream = isImported ? ResourceLoader.Load<AudioStream>(source) : LoadExternalAudio(source);
		if (stream is null)
		{
			RememberMediaFailure(MediaAssetKind.Audio, source, MediaFailureKind.Source);
			Game.Logger.Warning($"Audio reference '{reference}' could not be loaded. Resolved path: {source}");
			return null;
		}

		if (!isImported)
		{
			referenceToStream?.Dispose();
			ExternalAudio[source] = GodotObject.WeakRef(stream)!;
		}

		return stream;
	}

	private static AudioStream? LoadExternalAudio(string path) => Path.GetExtension(path).ToLowerInvariant() switch
	{
		".ogg" => AudioStreamOggVorbis.LoadFromFile(path),
		".mp3" => AudioStreamMP3.LoadFromFile(path),
		".wav" => AudioStreamWav.LoadFromFile(path),
		_ => null,
	};

	public static VideoStream? LoadVideo(string? reference) =>
		LoadMedia<VideoStream>(reference, MediaAssetKind.Video);

	public static string? ResolveCharacterPortraitReferenceByCharacterId(string? characterId)
	{
		if (string.IsNullOrWhiteSpace(characterId))
		{
			return null;
		}

		return TryGetCharacterById(characterId.Trim(), out var definition)
			? definition.Portrait
			: null;
	}

	public static string? ResolveCharacterModelId(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		return character.ResolvedModelId ?? character.Model ?? character.Definition.Model;
	}

	public static AnimationLibrary? LoadCombatantAnimation(CharacterInstance character)
	{
		ArgumentNullException.ThrowIfNull(character);
		return LoadCombatantAnimation(ResolveCharacterModelId(character));
	}

	public static AnimationLibrary? LoadCombatantAnimation(string? modelId) =>
		LoadAnimationLibrary(modelId, MediaAssetKind.Combatant);

	public static AnimationLibrary? LoadSkillAnimation(string? animationId) =>
		LoadAnimationLibrary(animationId, MediaAssetKind.Skill);

	public static string ResolveCharacterName(string characterId)
	{
		if (Game.PartyService.TryFindAllMember(characterId, out var character))
		{
			return Game.Display.Name(character);
		}

		if (Game.ContentRepository.TryGetCharacter(characterId, out var definition))
		{
			return Game.Display.Name(definition);
		}

		return characterId;
	}

	public static (string DisplayName, Texture2D? Portrait) ResolveSpeakerPresentation(string? speaker, string? locale = null)
	{
		var normalizedSpeaker = speaker?.Trim() ?? string.Empty;
		if (string.IsNullOrWhiteSpace(normalizedSpeaker))
		{
			return (string.Empty, null);
		}

		var display = locale == null ? Game.Display : Game.ContentRepository.DataTexts.For(locale);
		if (Game.PartyService.TryFindAllMember(normalizedSpeaker, out var character))
		{
			return (display.Name(character), LoadTexture(character.Portrait));
		}

		if (TryGetCharacterByIdOrName(normalizedSpeaker, out var definition))
		{
			return (display.Name(definition), LoadTexture(definition.Portrait));
		}

		return (normalizedSpeaker, null);
	}

	private static T? LoadMedia<T>(
		string? reference,
		MediaAssetKind assetKind)
		where T : Resource
	{
		if (string.IsNullOrWhiteSpace(reference))
		{
			return null;
		}

		var resourcePath = ResolveMediaPath(reference, assetKind);
		if (resourcePath is null || MediaFailures.Contains((assetKind, resourcePath, MediaFailureKind.Source)))
		{
			return null;
		}

		var resource = ResourceLoader.Load<T>(resourcePath);
		if (resource is null)
		{
			RememberMediaFailure(assetKind, resourcePath, MediaFailureKind.Source);
			Game.Logger.Warning(
				$"{assetKind} reference '{reference}' could not be loaded as {typeof(T).Name}. Resolved path: {resourcePath}");
		}

		return resource;
	}

	private static string? ResolveAnimationPath(string path)
	{
		if (Path.HasExtension(path))
		{
			return ResourceLoader.Exists(path) ? path : null;
		}

		foreach (var extension in new[] { ".tres", ".res" })
		{
			var candidate = $"{path}{extension}";
			if (ResourceLoader.Exists(candidate))
			{
				return candidate;
			}
		}

		return null;
	}

	private static AnimationLibrary? LoadAnimationLibrary(string? resourceId, MediaAssetKind kind)
	{
		if (string.IsNullOrWhiteSpace(resourceId))
		{
			return null;
		}

		var normalizedResourceId = resourceId.Trim();
		var resourcePath = normalizedResourceId.StartsWith("res://", StringComparison.Ordinal)
			? ResolveAnimationPath(normalizedResourceId)
			: ResolveMediaPath(normalizedResourceId, kind);
		return resourcePath == null ? null : ResourceLoader.Load<AnimationLibrary>(resourcePath);
	}

	private static bool TryGetCharacterById(string characterId, out CharacterDefinition definition)
	{
		if (Game.ContentRepository.TryGetCharacter(characterId, out var resolvedDefinition))
		{
			definition = resolvedDefinition;
			return true;
		}

		definition = null!;
		return false;
	}

	private static bool TryGetCharacterByIdOrName(string idOrName, out CharacterDefinition definition)
	{
		if (TryGetCharacterById(idOrName, out definition))
		{
			return true;
		}

		if (Game.ContentRepository is InMemoryContentRepository repository)
		{
			foreach (var candidate in repository.Characters.Values)
			{
				if (!string.Equals(candidate.Name, idOrName, StringComparison.Ordinal))
				{
					continue;
				}

				definition = candidate;
				return true;
			}
		}

		definition = null!;
		return false;
	}

	private enum MediaFailureKind
	{
		Reference,
		Source,
	}
}
