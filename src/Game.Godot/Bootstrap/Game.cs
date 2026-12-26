using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Godot.Audio;
using Game.Godot.Settings;
using Godot;

namespace Game.Godot;

public enum GameClientPlatformKind
{
	Desktop,
	Mobile
}

public static class Game
{
	private static GameSession _currentSession = null!;
	private static IDiagnosticLogger _diagnosticLogger = null!;
	private static ModLoadout _activeModLoadout = null!;
	private static UserSettingsService _userSettings = null!;

	public static bool IsInitialized =>
		_currentSession is not null &&
		_diagnosticLogger is not null &&
		_userSettings is not null;

	public static GameSession Session
	{
		get
		{
			EnsureInitialized();
			return _currentSession;
		}
	}

	public static GameState State => Session.State;

	// A load can replace State without replacing Session or the nodes that received the input.
	internal static StateOwner CaptureOwner() => new(Session, State, Session.Generation);

	internal readonly record struct StateOwner(GameSession Session, GameState State, long Generation)
	{
		public bool IsCurrent => IsInitialized && !Session.IsRetired && Session.Generation == Generation && ReferenceEquals(Session, Game.Session) && ReferenceEquals(State, Session.State);

		public bool IsAlive(Node node) => IsCurrent && GodotObject.IsInstanceValid(node)
			&& node.IsInsideTree() && !node.IsQueuedForDeletion();
	}

	public static GameProfile Profile => Session.Profile;
	public static IContentRepository ContentRepository
	{
		get
		{
			EnsureInitialized();
			return _currentSession.ContentRepository;
		}
	}

	public static IDiagnosticLogger Logger
	{
		get
		{
			EnsureInitialized();
			return _diagnosticLogger;
		}
	}

	public static GameConfig Config
	{
		get
		{
			EnsureInitialized();
			return _currentSession.Config;
		}
	}

	public static GameSettings Settings
	{
		get
		{
			EnsureInitialized();
			return _currentSession.Settings;
		}
	}

	public static SaveGameService SaveGameService => Session.SaveGameService;
	public static ProfileService ProfileService => Session.ProfileService;
	public static SkillMaxLevelPolicy SkillMaxLevelPolicy => Session.SkillMaxLevelPolicy;
	public static CharacterResourceLimitPolicy CharacterResourceLimitPolicy => Session.CharacterResourceLimitPolicy;
	public static PlayTimeService PlayTimeService => Session.PlayTimeService;
	public static SessionFlowService SessionFlowService => Session.SessionFlowService;
	public static PartyService PartyService => Session.PartyService;
	public static InventoryService InventoryService => Session.InventoryService;
	public static ChestService ChestService => Session.ChestService;
	public static CharacterService CharacterService => Session.CharacterService;
	public static ItemUseService ItemUseService => Session.ItemUseService;
	public static ShopService ShopService => Session.ShopService;
	public static BattleService BattleService => Session.BattleService;
	public static SpecialBattleService SpecialBattleService => Session.SpecialBattleService;
	public static MiniGameService MiniGameService => Session.MiniGameService;
	public static WorldTriggerService WorldTriggerService => Session.WorldTriggerService;
	public static MapService MapService => Session.MapService;
	public static StoryService StoryService => Session.StoryService;
	public static AudioManager Audio => AudioManager.Instance;
	public static ModLoadout ActiveModLoadout
	{
		get
		{
			EnsureInitialized();
			return _activeModLoadout;
		}
	}

	public static UserSettingsService UserSettings
	{
		get
		{
			EnsureInitialized();
			return _userSettings;
		}
	}
	public static ModContext PrimaryMod => ActiveModLoadout.PrimaryMod;
	// A launcher draft must not mutate the running session or Godot's process-wide locale.
	private static string? _textLanguage;
	internal static DialogueLanguages Dialogue { get; private set; } = new();
	internal static long LanguageRevision { get; private set; }
	internal static ClientText Ui { get; private set; } = ClientText.ForSystem(null);
	public static string TextLanguage => _textLanguage ?? TranslationServer.GetLocale();
	public static global::Game.Core.Definitions.DataText Display => Session.Display;

	internal static ClientText PrepareLanguage(IContentRepository repository, string? language)
	{
		var ui = ClientText.ForSystem(language);
		_ = ui["ui.main_menu.text_0001"];
		_ = repository.DataTexts.For(language ?? TranslationServer.GetLocale()).Ui("language.runtime");
		return ui;
	}

	internal sealed record LanguageChanged : ISessionEvent;

	internal static void OnLanguageChanged(Node node, Action refresh)
	{
		var session = Session;
		var subscription = session.Events.Subscribe<LanguageChanged>(_ =>
		{
			if (session != _currentSession || !GodotObject.IsInstanceValid(node) ||
				!node.IsInsideTree() || node.IsQueuedForDeletion()) return;
			try { refresh(); }
			catch (Exception e) { Logger.Error("刷新显示语言失败。", e); }
		});
		node.TreeExiting += subscription.Dispose;
	}

	internal static bool ApplyLanguage(StateOwner owner, long revision, string? selection,
		DialogueLanguages? dialogue = null, long? languageRevision = null)
	{
		if (!owner.IsCurrent || revision != Session.DisplayRevision || languageRevision != null && languageRevision != LanguageRevision ||
			ContentRepository is not InMemoryContentRepository { PrimaryLanguages: { } available }) return false;
		var store = new LauncherSettingsStore(PrimaryMod.ProjectDataRoot.LauncherSettingsPath);
		var current = store.LoadForUpdate();
		var previous = current.Languages ?? LauncherLanguages.Empty;
		var next = previous.Apply(previous.Global, PrimaryMod.ModId, selection, dialogue);
		var language = available.Resolve(next?.ForGame(PrimaryMod.ModId));
		var ui = PrepareLanguage(ContentRepository, language);
		var locale = language ?? TranslationServer.GetLocale();
		store.Save(current with { Languages = next });
		LanguageRevision++;
		Dialogue = next?.DialogueFor(PrimaryMod.ModId) ?? new();
		Session.SetSubtitleLanguage(Dialogue.Subtitles);
		if (_textLanguage == language && Session.Display.Locale == locale) return true;
		_textLanguage = language;
		Ui = ui;
		UI.LocaleFonts.UseGame(language);
		Session.SetDisplayLanguage(locale);
		World.Instance.RefreshBackground();
		Session.Events.Publish(new LanguageChanged());
		return true;
	}

	public static GameClientPlatformKind ClientPlatform => ResolveClientPlatform();
	public static bool IsDesktopPlatform => ClientPlatform == GameClientPlatformKind.Desktop;
	public static bool IsMobilePlatform => ClientPlatform == GameClientPlatformKind.Mobile;

	public static void Initialize(
		GameSession initialSession,
		ModLoadout activeModLoadout,
		UserSettingsService userSettings,
		IDiagnosticLogger? diagnosticLogger = null,
		string? textLanguage = null, DialogueLanguages? dialogue = null)
	{
		ArgumentNullException.ThrowIfNull(initialSession);
		ArgumentNullException.ThrowIfNull(activeModLoadout);
		ArgumentNullException.ThrowIfNull(userSettings);
		if (initialSession.Config.InitialPartyCharacterIds.Count == 0)
		{
			throw new InvalidOperationException("Game initialization requires at least one initial party character.");
		}

		if (!ReferenceEquals(_currentSession, initialSession)) _currentSession?.Retire();
		_currentSession = initialSession;
		_activeModLoadout = activeModLoadout;
		_userSettings = userSettings;
		_textLanguage = textLanguage;
		Ui = ClientText.ForSystem(textLanguage);
		UI.LocaleFonts.UseGame(textLanguage);
		initialSession.SetDisplayLanguage(TextLanguage);
		Dialogue = dialogue ?? new();
		LanguageRevision++;
		initialSession.SetSubtitleLanguage(Dialogue.Subtitles);
		_diagnosticLogger = diagnosticLogger ?? NullDiagnosticLogger.Instance;
		_diagnosticLogger.Info(
			$"Game initialized with mods: {string.Join(", ", activeModLoadout.ModsInLoadOrder.Select(static mod => $"{mod.ModId}@{mod.Manifest.Version}"))}.");
	}

	private static void EnsureInitialized()
	{
		if (_currentSession is null || _diagnosticLogger is null || _userSettings is null)
		{
			throw new InvalidOperationException("Game has not been initialized.");
		}
	}

	private static GameClientPlatformKind ResolveClientPlatform()
	{
		if (OS.HasFeature("android") ||
			OS.HasFeature("ios") ||
			OS.HasFeature("web_android") ||
			OS.HasFeature("web_ios"))
		{
			return GameClientPlatformKind.Mobile;
		}

		return GameClientPlatformKind.Desktop;
	}
}
