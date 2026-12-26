using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Model;
using Game.Godot.Persistence;
using Game.Godot.Resources;
using Game.Godot.Settings;
using Game.Godot.Story;
using Game.Godot.UI;
using Godot;
using ApplicationGameSession = Game.Application.GameSession;
using DiagnosticLogger = Game.Application.IDiagnosticLogger;

namespace Game.Godot;

public static class GameRuntimeBootstrap
{
	private const string RuntimeRootName = "__GameRuntime";
	private const string WorldScenePath = "res://autoload/world.tscn";
	private const string UIRootScenePath = "res://autoload/ui_root.tscn";
	private const string AudioManagerScenePath = "res://autoload/audio_manager.tscn";

	private static DiagnosticLogger? _logger;
	private static readonly ResourcePackMount Packs = new();
	private static bool _publishing;
	internal static string ClientVersion => ProjectSettings.GetSetting("application/config/version").AsString();

	public static void Initialize(ModLoadout modLoadout, SceneTree sceneTree, bool enterMainMenu = false)
	{
		if (_publishing) throw new InvalidOperationException("正在切换 MOD，请等待装配结束。");
		_publishing = true;
		var running = Game.IsInitialized && Game.Session.PlayTimeService.IsRunning ? Game.Session : null;
		try
		{
			PrepareAndPublish(modLoadout, sceneTree, enterMainMenu);
		}
		finally
		{
			_publishing = false;
			if (running is { IsRetired: false }) running.PlayTimeService.Resume();
		}
	}

	private static void PrepareAndPublish(ModLoadout modLoadout, SceneTree sceneTree, bool enterMainMenu)
	{
		ArgumentNullException.ThrowIfNull(modLoadout);
		ArgumentNullException.ThrowIfNull(sceneTree);
		modLoadout.ValidateClientVersion(ClientVersion);

		var logger = EnsureLogger();
		foreach (var warning in modLoadout.Capabilities.Warnings)
			logger.Warning(warning);

		var contentInputs = ContentInputs(modLoadout);
		var loader = new JsonContentLoader { StoryCommandValidator = modLoadout.ValidateStoryCommand };
		var loadedContent = loader.LoadModContent(contentInputs);
		modLoadout.TitleNavigation?.ValidateLinks(modLoadout.TitleMenuOwner!, loadedContent.Repository,
			modLoadout.ModsInLoadOrder.Single(m => m.ModId == modLoadout.TitleMenuOwner).Manifest);
		foreach (var warning in loadedContent.Report.Warnings)
		{
			logger.Warning(warning.Message);
		}

		var root = modLoadout.PrimaryMod.ProjectDataRoot;
		var store = new LauncherSettingsStore(root.LauncherSettingsPath);
		var saved = store.LoadOrEmpty();
		var preferences = saved.Languages;
		var repository = loadedContent.Repository;
		var textLanguage = repository.PrimaryLanguages!.Resolve(preferences?.ForGame(modLoadout.PrimaryMod.ModId));
		Game.PrepareLanguage(repository, textLanguage);

		// Resolve the policy before creating a game session or touching profile data.
		// With a live session the PCK namespace is sealed: Ensure only compares fingerprints.
		EnsurePacks(modLoadout);
		var media = AssetResolver.PrepareMedia(loadedContent, logger);
		const string prefix = "--ui-pages=";
		var preview = OS.GetCmdlineUserArgs().LastOrDefault(s => s.StartsWith(prefix, StringComparison.Ordinal))?[prefix.Length..];
		var offers = loadedContent.ThemeOffers;
		var selection = new ThemeSelection(modLoadout.PrimaryMod.ModId, store, saved.Themes,
			() => offers.Assemble(media, root.ThemeDirectory(false)), preview);
		if (preview != null && selection.Effective.Layout != preview)
			logger.Warning($"页面主题 {preview} 不可用或未获主游戏许可。");
		if (Game.IsInitialized)
		{
			ValidateRuntime(sceneTree);
			Game.Session.PlayTimeService.Pause();
			// Finish pending edits before opening the same primary profile/settings again.
			World.Instance.Persistence.FlushBeforeSwitch();
		}

		var config = loadedContent.Config;

		var settingsStore = new LocalUserSettingsStore(modLoadout.StoragePaths.SettingsPath, logger);
		var settings = settingsStore.LoadOrDefault();
		UserSettingsApplier.Validate(settings);
		var userSettings = new UserSettingsService(settingsStore, settings);
		PaymentJournal.Recover(modLoadout.StoragePaths);
		var profileStore = new LocalProfileStore(modLoadout.StoragePaths.ProfilePath, logger);
		var profile = profileStore.LoadOrEmpty().Restore();
		var session = BuildSession(repository, logger, config, profile, modLoadout.Capabilities);

		if (modLoadout.Capabilities.UsesRewards || modLoadout.Capabilities.Supports(ModCapabilities.Payments))
			new LocalSaveStore(modLoadout.StoragePaths).BindPayments(session,modLoadout);
		session.ModState.BindPreferences(settings.ModValues,
			values => userSettings.Update(current => current with { ModValues = values }));

		var profileSnapshot = ProfilePersistenceCoordinator.Snapshot(session);
		if (!Game.IsInitialized) EnsureRuntimeNodes(sceneTree);
		var events = ValidateRuntime(sceneTree);
		if (enterMainMenu)
		{
			// Godot defers adding the new main scene until the end of the frame.
			var menu = GD.Load<PackedScene>(GameFlow.MainMenuScenePath);
			if (menu == null || !menu.CanInstantiate() || sceneTree.ChangeSceneToPacked(menu) != Error.Ok)
				throw new InvalidOperationException("无法进入主菜单，请检查场景资源。");
		}

		// All candidate validation precedes this synchronous handoff.
		Packs.Seal();
		if (Game.IsInitialized)
		{
			Game.Session.PlayTimeService.Stop();
			World.Instance.AutoSave.Unbind();
			events.Unbind();
			Game.Session.Retire();
			World.Instance.ClearPresentation();
			UIRoot.Instance.ClearForSwitch();
			Game.Audio.ResetForSwitch();
		}
		AssetResolver.InitializeMedia(media);
		Game.Initialize(session, modLoadout, userSettings, logger, textLanguage,
			preferences?.DialogueFor(modLoadout.PrimaryMod.ModId));
		userSettings.ApplyCurrent();
		World.Instance.Persistence.Bind(session, profileStore, userSettings, profileSnapshot);
		UIRoot.Instance.BindSessionEvents(session);
		UIRoot.Instance.BindTheme(selection);
		events.Bind(session);
		World.Instance.AutoSave.Bind(session);
		World.Instance.PlayTime.Bind(session);
		selection.Published(logger);
	}

	internal static ModContentInput[] ContentInputs(ModLoadout modLoadout) =>
		modLoadout.ModsInLoadOrder
			.Select((mod, index) => new ModContentInput(mod.ModId, mod.ModDirectoryPath, index == 0)
			{
				RequiredStoryFlow = mod.Manifest.Capabilities?.FirstOrDefault(static request =>
					request.Id == ModCapabilities.StoryFlow && !request.Optional) is { } flow
					? System.Version.Parse(flow.MinVersion) : null,
				EnableRefining = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Refining && !request.Optional) == true,
				EnableForge = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Forge && !request.Optional) == true,
				EnableMastery = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Mastery && !request.Optional) == true,
				EnableCompanions = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Companions && !request.Optional) == true,
				EnablePayments = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Payments && !request.Optional) == true,
				EnableGrowth = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Growth && !request.Optional) == true,
				EnableFoundation = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Foundation && !request.Optional) == true,
				EnableBattleConditions = ModCapabilities.RequestsBattleConditions(mod.Manifest),
				EnableSettlement = ModCapabilities.RequestsSettlement(mod.Manifest),
				AllowPermanentLimits = ModCapabilities.RequestsPermanentLimits(mod.Manifest),
				EnableBattleModes = ModCapabilities.RequestsBattleModes(mod.Manifest),
				EnableDeployment = ModCapabilities.RequestsDeployment(mod.Manifest),
				EnableEncounter = ModCapabilities.RequestsEncounter(mod.Manifest),
				EnableRewards = ModCapabilities.RequestsRewards(mod.Manifest),
				EnableStatistics = ModCapabilities.RequestsStatistics(mod.Manifest),
				EnableCarry = ModCapabilities.RequestsCarry(mod.Manifest),
				EnableSeries = ModCapabilities.RequestsSeries(mod.Manifest),
				EnableCenterValues = ModCapabilities.RequestsCenterValues(mod.Manifest),
				EnableStrategy = ModCapabilities.RequestsStrategy(mod.Manifest),
				EnableCandidates = ModCapabilities.RequestsCandidates(mod.Manifest),
				EnableControl = ModCapabilities.RequestsControl(mod.Manifest),
				EnableObjectives = ModCapabilities.RequestsObjectives(mod.Manifest),
				EnableFieldRules = ModCapabilities.RequestsFieldRules(mod.Manifest),
				EnableImpactRules = ModCapabilities.RequestsImpactRules(mod.Manifest),
				EnableCooldownRules = ModCapabilities.RequestsCooldownRules(mod.Manifest),
				EnableGuardRules = ModCapabilities.RequestsGuardRules(mod.Manifest),
				EnableDefeatRules = ModCapabilities.RequestsDefeatRules(mod.Manifest),
				EnableBuffRules = ModCapabilities.RequestsBuffRules(mod.Manifest),
				EnableDamageStages = ModCapabilities.RequestsDamageStages(mod.Manifest),
				EnableBattleSpace = ModCapabilities.RequestsBattleSpace(mod.Manifest),
				EnableSkillPayments = ModCapabilities.RequestsSkillPayments(mod.Manifest),
				EnableWindows = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.RuleWindows && !request.Optional) == true,
				EnableBattleEvents = ModCapabilities.RequestsBattleEvents(mod.Manifest),
				EnableEffectChains = ModCapabilities.RequestsEffectChains(mod.Manifest),
				BattleFields = ModStateDeclaration.BattleFields(mod.Manifest),
				EnablePulse = modLoadout.Capabilities.PulseOwners.Contains(mod.ModId),
				EnableTraining = mod.Manifest.Capabilities?.Any(static r =>
					r is { Id: ModCapabilities.Training, Optional: false }) == true,
				EnableSkillRecords = mod.Manifest.Capabilities?.Any(static r =>
					r is { Id: ModCapabilities.ProfileQueries, Optional: false }) == true,
				EnableContext = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.RuleContext && !request.Optional) == true,
				EnableTables = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.RuleTables && !request.Optional) == true,
				EnableMediaIndex = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.MediaIndex && !request.Optional) == true,
				EnableMediaLocales = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.MediaIndex && !request.Optional && System.Version.Parse(request.MinVersion) >= new System.Version(1, 1)) == true,
				EnableThemeResources = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.ThemeResources && !request.Optional) == true,
				EnableThemeSelection = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.ThemeSelection && !request.Optional) == true,
				ThemeParameterVersion = mod.Manifest.Capabilities?.FirstOrDefault(static request =>
					request.Id == ModCapabilities.ThemeParameters && !request.Optional) is { } style
					? System.Version.Parse(style.MinVersion) : null,
				EnablePages = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Pages && !request.Optional) == true,
				EnablePageBindings = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Pages && !request.Optional && System.Version.Parse(request.MinVersion) >= new System.Version(1, 1)) == true,
				EnableTitlePage = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Pages && !request.Optional && System.Version.Parse(request.MinVersion) >= new System.Version(1, 2)) == true,
				EnableFonts = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Fonts && !request.Optional) == true,
				ThemeDependencies = mod.Manifest.ResolvedDependencies,
				IsOfficialAddon = modLoadout.PrimaryMod.Manifest.OfficialAddons?.Contains(mod.ModId) == true,
				EnableDialogueLines = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.SoundBindings && !request.Optional && System.Version.Parse(request.MinVersion) >= new System.Version(1, 1)) == true,
				ConditionSource = ModStateDeclaration.ReadingSource(mod.Manifest),
				EnableTextTemplates = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.TextTemplates && !request.Optional) == true,
				EnableLanguages = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.Languages && !request.Optional) == true,
				ModVersion = mod.Manifest.Version,
				LanguageKeyDirectory = mod.ProjectDataRoot.LanguageKeyDirectory,
				ListingName = mod.Manifest.NameKey is { } name ? (name, mod.Manifest.Name) : null,
				ListingDescription = mod.Manifest.DescriptionKey is { } desc ? (desc, mod.Manifest.Description!) : null,
				TranslationDependency = ModCapabilities.TranslationDependency(mod.Manifest),
				EnableInfoPanels = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.InfoPanels && !request.Optional) == true,
				EnableBattleFeedback = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.BattleFeedback && !request.Optional) == true,
				EnableBattleVisuals = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.BattleVisuals && !request.Optional) == true,
				EnableSoundBindings = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.SoundBindings && !request.Optional) == true,
				EnablePresentationTiming = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.PresentationTiming && !request.Optional) == true,
				EnableConstants = mod.Manifest.Capabilities?.Any(static request =>
					request.Id == ModCapabilities.DataConstants && !request.Optional) == true,
			})
			.ToArray();

	private static ApplicationGameSession BuildSession(
		InMemoryContentRepository repository,
		DiagnosticLogger logger,
		GameConfig config,
		GameProfile profile,
		ModCapabilities capabilities)
	{
		var state = new NewGameStateFactory(repository, config).Create(config.InitialPartyCharacterIds);
		return new ApplicationGameSession(
			state,
			repository,
			new GodotStoryRuntimeHost(),
			logger,
			profile,
			config,
			capabilities: capabilities);
	}

	private static DiagnosticLogger EnsureLogger() =>
		_logger ??= new GodotDiagnosticLogger(GD.Print, GD.PushWarning, GD.PushError);

	private static void EnsurePacks(ModLoadout loadout) =>
		Packs.Ensure(loadout.ModsInLoadOrder.SelectMany(mod => mod.PackFilePaths.Select(path => (mod.ModId, path))),
			static path => ProjectSettings.LoadResourcePack(path, replaceFiles: true));

	private static WorldEventCoordinator ValidateRuntime(SceneTree tree)
	{
		var root = tree.Root.GetNodeOrNull<Node>(RuntimeRootName);
		var world = World.Instance;
		if (!Ready(root) || !Ready(world) || !Ready(UIRoot.Instance) || !Ready(Game.Audio) ||
			world.GetParent() != root || UIRoot.Instance.GetParent() != root || Game.Audio.GetParent() != root ||
			!Ready(world.AutoSave) || !Ready(world.PlayTime) || !Ready(world.Persistence) ||
			world.GetNodeOrNull<WorldEventCoordinator>("%WorldEventCoordinator") is not { } events || !Ready(events))
			throw new InvalidOperationException("运行节点未就绪，无法启用 MOD。");
		Game.Audio.ValidateForSwitch();
		return events;

		static bool Ready(Node? node) => GodotObject.IsInstanceValid(node) && node!.IsNodeReady()
			&& node.IsInsideTree() && !node.IsQueuedForDeletion();
	}

	private static void EnsureRuntimeNodes(SceneTree sceneTree)
	{
		var root = sceneTree.Root.GetNodeOrNull<Node>(RuntimeRootName);
		if (root is not null)
		{
			return;
		}

		root = new Node { Name = RuntimeRootName };
		try
		{
			root.AddChild(InstantiateRequired(WorldScenePath, "World"));
			root.AddChild(InstantiateRequired(UIRootScenePath, "UIRoot"));
			root.AddChild(InstantiateRequired(AudioManagerScenePath, "AudioManager"));
			sceneTree.Root.AddChild(root);
		}
		catch
		{
			root.Free();
			throw;
		}
	}

	private static Node InstantiateRequired(string scenePath, string description)
	{
		var scene = GD.Load<PackedScene>(scenePath)
			?? throw new InvalidOperationException($"Runtime scene could not be loaded: {scenePath}");
		return scene.Instantiate() as Node
			?? throw new InvalidOperationException($"Runtime scene root must be Node: {description}");
	}
}
