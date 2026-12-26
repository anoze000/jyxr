using Game.Application;
using Game.Application.Mods;
using Godot;
using Game.Presentation.Reading;

namespace Game.Godot.UI.ModLauncher;

public partial class ModLauncherPanel : Control
{
	public ThemeRuntime Themes { get; } = new(Content.Themes.ThemeScope.Launcher);
	public ThemeSelection ThemeSelection { get; private set; } = null!;
	public override void _ExitTree()
	{
		_storageAccess?.Dispose();
		_storageAccess = null;
		ThemeSelection?.Retire();
		Themes.Dispose();
	}

	internal const string ClientAuthor = "虹乡俗人";
	private readonly IDiagnosticLogger _logger = new GodotDiagnosticLogger(GD.Print, GD.PushWarning, GD.PushError);

	private ModShowcasePage _showcasePage = null!;
	private Button _startLoadoutButton = null!;
	private Button _importModButton = null!;
	private FileDialog _importModDialog = null!;
	private Label _clientVersionLabel = null!;
	private Button _legalButton = null!;
	private Label _contentNotice = null!;
	private ColorRect _loadingOverlay = null!;
	private Label _loadingTitleLabel = null!;
	private ProjectDataRoot _projectDataRoot = null!;
	private string _modSetupMessage = string.Empty;
	private bool _waitingForStoragePermission;
	private bool _isBusy;
	private Button _languageButton = null!;
	private Button _themeButton = null!;
	private LauncherText _copy = new(null);
	private ModLauncherRuntime _launcher = null!;
	private AndroidStorageAccess? _storageAccess;
	private LanguageWindow? _languages;
	private string T(string key, params object[] args) => _copy.Get(key, args);

	public override void _Ready()
	{
		AddToGroup("mod_library");
		_showcasePage = GetNode<ModShowcasePage>("%ModShowcasePage");
		_startLoadoutButton = GetNode<Button>("%StartLoadoutButton");
		_importModButton = GetNode<Button>("%ImportModButton");
		_importModDialog = GetNode<FileDialog>("%ImportModDialog");
		_clientVersionLabel = GetNode<Label>("%ClientVersionLabel");
		_legalButton = GetNode<Button>("%LegalButton");
		_legalButton.Pressed += OpenLicenses;
		LibraryStyle.Link(_legalButton, 20);
		_legalButton.AddThemeColorOverride("font_color", LibraryStyle.Gold);
		_contentNotice = GetNode<Label>("%ContentNotice");
		_contentNotice.AddThemeColorOverride("font_color", LibraryStyle.Muted);
		_loadingOverlay = GetNode<ColorRect>("%LoadingOverlay");
		_loadingTitleLabel = GetNode<Label>("%LoadingTitleLabel");

		AutoTranslateMode = AutoTranslateModeEnum.Disabled;
		_languageButton = GetNode<Button>("%LanguageButton");
		_themeButton = GetNode<Button>("%ThemeButton");
		_themeButton.Pressed += OpenThemes;
		_languageButton.Pressed += OpenLanguage;
		var brand = GetNode<Label>("%Brand");
		brand.AddThemeColorOverride("font_color", new Color("faf2df"));
		_clientVersionLabel.AddThemeColorOverride("font_color", LibraryStyle.Muted);
		var inscription = GetNode<Label>("%Inscription");
		inscription.Draw += () =>
		{
			var start = new Vector2(inscription.Size.X / 2, inscription.Size.Y + 8);
			var end = start + Vector2.Down * 120;
			inscription.DrawLine(start, end, LibraryStyle.Gold);
			LibraryStyle.Diamond(inscription, end, LibraryStyle.Gold, 6);
		};
		foreach (var tool in GetNode("Layout/Tools").GetChildren().OfType<Button>())
		{
			LibraryStyle.Link(tool, 24);
			tool.AddThemeColorOverride("font_color", new Color("fff2da"));
			tool.AddThemeColorOverride("font_outline_color", new Color("0d1010"));
			tool.AddThemeConstantOverride("outline_size", 4);
		}
		LibraryStyle.Launch(_startLoadoutButton);
		var folder = GetNode<Button>("%OpenFolder");
		folder.Visible = OS.HasFeature("windows") || OS.HasFeature("linux") || OS.HasFeature("macos");
		folder.Pressed += OpenModsDirectory;
		_startLoadoutButton.Pressed += OnStartPressed;
		if (GetParent() is MainMenu)
		{
			var back = GetNode<Button>("%ReturnToMenu");
			back.Show();
			back.Pressed += () => { if (!_isBusy) QueueFree(); };
		}
		_importModButton.Visible = folder.Visible || OS.HasFeature("android");
		_importModButton.Pressed += OnImportPressed;
		_importModDialog.FileSelected += OnImportFileSelected;
		_showcasePage.SelectionChanged += RefreshActions;
		_showcasePage.RefreshRequested += OnRefreshRequested;

		if (OS.HasFeature("android"))
		{
			_storageAccess = new AndroidStorageAccess(GetTree());
			_storageAccess.PermissionGranted += RefreshAfterStoragePermissionGranted;
		}
		_projectDataRoot = ProjectDataRootResolver.Resolve();
		_launcher = new ModLauncherRuntime(_projectDataRoot);
		var saved = _launcher.Settings.LoadOrEmpty();
		SetLanguage(saved.Languages?.Global);
		Themes.Mount(this, "launcher");
		Themes.Identify(GetNode<TextureRect>("Background"), "image", "launcher.backdrop");
		Themes.Identify(GetNode<TextureRect>("Layout/Header/Seal"), "image", "launcher.seal");
		Themes.Identify(GetNode<Label>("%Brand"), "label", "launcher.brand");
		Themes.Identify(_languageButton, "button", "launcher.language");
		Themes.Identify(_startLoadoutButton, "button", "launcher.start");
		Themes.Identify(_importModButton, "button", "launcher.import");
		Themes.Identify(folder, "button", "launcher.folder");
		Themes.Identify(GetNode<Button>("%ReturnToMenu"), "button", "launcher.back");
		_showcasePage.AttachTheme(Themes);
		// FileDialog itself is a Window. Only its Godot controls can be styled.
		foreach (var part in _importModDialog.GetChildren(true).OfType<Control>())
			Themes.Mount(part, "import");
		ThemeSelection = new(null, _launcher.Settings, saved.Themes,
			() => Content.Themes.ThemeChoices.Launcher(_projectDataRoot.ThemeDirectory(true)));
		ThemeSelection.Activate(Themes);
		ThemeSelection.Published(_logger);
		OnRefreshRequested();
	}

	private void SetLanguage(string? global)
	{
		_copy = new(global);
		Themes.LauncherLanguage = _copy.Language;
		Theme = JianghuTheme.Create(VisualArea.Launcher, locale: _copy.Language);
		_importModDialog.Theme = Theme;
		_themeButton.Text = T("themes.title");
		_themeButton.TooltipText = T("themes.title") + "  (F7)";
		_languageButton.Text = LauncherText.Name(_copy.Language).Split("  ·  ")[0];
		_languageButton.TooltipText = T("language.title") + " / Language";
		var brand = GetNode<Label>("%Brand");
		Themes.Restyle(brand, () =>
		{
			brand.Text = T("launcher.heading");
			brand.AddThemeFontOverride("font", JianghuTheme.Face(VisualFace.Serif));
			brand.AddThemeFontSizeOverride("font_size", 94);
		});
		brand.TooltipText = T("ui.mod_launcher_panel.text_0001") + T("ui.mod_launcher_panel.text_0002");
		var inscription = GetNode<Label>("%Inscription");
		inscription.Text = T("launcher.inscription");
		inscription.AddThemeFontOverride("font", JianghuTheme.Face(VisualFace.Brush));
		GetNode<Button>("%ReturnToMenu").Text = T("ui.mod_launcher_panel.text_0003");
		GetNode<Button>("%OpenFolder").Text = T("ui.mod_launcher_panel.text_0004");
		_importModButton.Text = T("ui.mod_launcher_panel.text_0005");
		_importModDialog.Title = T("ui.mod_launcher_panel.title_0001");
		_importModDialog.Filters = [$"*.zip;{T("ui.mod_launcher_panel.filter_0001")};application/zip,application/x-zip-compressed"];
		_startLoadoutButton.Text = T(GetParent() is MainMenu ? "code.modlauncherpanel_0003" : "ui.mod_launcher_panel.text_0006");
		GetNode<Label>("%LoadingHintLabel").Text = T("ui.mod_launcher_panel.text_0008");
		_clientVersionLabel.TooltipText = _clientVersionLabel.Text = T("code.modlauncherpanel_0002", GameRuntimeBootstrap.ClientVersion, ClientAuthor);
		_legalButton.Text = T("legal.title");
		_modSetupMessage = T("launcher.setup", GameRuntimeBootstrap.ClientVersion, _projectDataRoot.ModsDirectoryPath);
		_showcasePage.SetLanguage(_copy);
	}

	public override void _Input(InputEvent input)
	{
		if (input is not InputEventKey { Keycode: Key.F7, Pressed: true, Echo: false }) return;
		GetViewport().SetInputAsHandled();
		OpenThemes();
	}

	private bool ShowingLicenses => GetNodeOrNull<Window>("Licenses") != null;

	private void OpenLicenses()
	{
		if (_isBusy || _languages != null || _importModDialog.Visible || ShowingLicenses ||
			GetNodeOrNull<Window>("Themes") != null) return;
		var window = new LicenseWindow
		{
			Name = "Licenses", Visible = false, Transient = true, Exclusive = true,
			GuiEmbedSubwindows = GetViewport().GuiEmbedSubwindows, Theme = Theme
		};
		window.TreeExited += () =>
		{
			if (IsLauncherActive() && _legalButton.IsVisibleInTree()) _legalButton.GrabFocus();
		};
		AddChild(window);
		window.Open(_copy, _showcasePage);
	}

	private void OpenThemes()
	{
		if (!IsLauncherActive() || _isBusy || ShowingLicenses || _languages != null || _importModDialog.Visible) return;
		ThemeWindow.OpenLauncher(this, _showcasePage, _copy, _logger);
	}

	private void OpenLanguage()
	{
		if (_isBusy || ShowingLicenses || _languages != null) return;
		var window = new LanguageWindow
		{
			Name = "Languages", Exclusive = true, Transient = true, Visible = false,
			GuiEmbedSubwindows = GetViewport().GuiEmbedSubwindows, Theme = Theme
		};
		_languages = window;
		window.TreeExited += () =>
		{
			_languages = null;
			if (IsLauncherActive())
			{
				_languageButton.GrabFocus();
				RefreshAfterStoragePermissionGranted();
			}
		};
		AddChild(window);
		window.Open(_showcasePage.SelectedGame, _showcasePage.ResolvedLoadout, _launcher.Settings.LoadOrEmpty().Languages,
			(game, global, selection) =>
			{
				if (!IsLauncherActive() || _isBusy || game != _showcasePage.SelectedGame?.ModId) return false;
				try
				{
					var current = _launcher.Settings.LoadForUpdate();
					var next = (current.Languages ?? LauncherLanguages.Empty).Apply(global, game, selection);
					_launcher.Settings.Save(current with { Languages = next });
				}
				catch (Exception e)
				{
					_logger.Warning($"Language settings: {e.Message}");
					return false;
				}
				SetLanguage(global);
				if (!HasStoragePermission()) ShowStoragePermissionRequired();
				else
				{
					_showcasePage.SetEmptyStateMessage(_modSetupMessage);
					_showcasePage.SetRefreshButtonText(T("ui.mod_showcase_page.text_0004"));
					_showcasePage.RefreshLabels();
					RefreshActions();
				}
				return true;
			});
	}

	public override void _UnhandledInput(InputEvent input)
	{
		if (GetParent() is not MainMenu || !input.IsActionPressed("ui_cancel")) return;
		GetViewport().SetInputAsHandled();
		if (!_isBusy && !ShowingLicenses && _languages == null && !_importModDialog.Visible && GetNodeOrNull<Window>("Themes") == null)
			QueueFree();
	}

	public override void _Notification(int what)
	{
		if (what == NotificationApplicationFocusIn)
			RefreshAfterStoragePermissionGranted();
	}

	private bool HasStoragePermission() => _storageAccess?.IsGranted ?? true;

	private void RefreshAfterStoragePermissionGranted()
	{
		if (_waitingForStoragePermission && IsNodeReady() && !_isBusy && _languages == null && HasStoragePermission())
			RefreshMods();
	}

	private void OnRefreshRequested()
	{
		if (_isBusy) return;
		if (HasStoragePermission())
		{
			RefreshMods();
			return;
		}

		ShowStoragePermissionRequired();
		_storageAccess?.Request();
		RefreshAfterStoragePermissionGranted();
	}

	private void ShowStoragePermissionRequired()
	{
		_waitingForStoragePermission = true;
		var prompt = _storageAccess is { UsesLegacyPermissions: true }
			? "launcher.permission_legacy" : "launcher.permission";
		_showcasePage.SetEmptyStateMessage(T(prompt, _projectDataRoot.Path));
		_showcasePage.SetRefreshButtonText(T("launcher.grant"));
		_showcasePage.Configure([], LauncherSettingsRecord.Empty);
	}

	private void OnStartPressed()
	{
		if (_showcasePage.ResolvedLoadout is { } loadout)
		{
			OnStartRequested(loadout);
		}
	}

	private void RefreshActions()
	{
		_legalButton.Disabled = _isBusy;
		_contentNotice.Text = _contentNotice.TooltipText = _showcasePage.SelectedGame is { } mod
			? T("legal.current", _copy.Summary(_copy.Notice(mod))) : "";
		_startLoadoutButton.TooltipText = T("code.modlauncherpanel_0016", _showcasePage.Selection);
		_languageButton.Disabled = _isBusy;
		_themeButton.Disabled = _isBusy;
		_startLoadoutButton.Disabled = _showcasePage.ResolvedLoadout is null || _isBusy;
		_importModButton.Disabled = _isBusy || !HasStoragePermission();
	}

	private void SetBusy(bool busy, string? title = null)
	{
		_isBusy = busy;
		if (title is not null) _loadingTitleLabel.Text = title;
		_loadingOverlay.Visible = busy;
		RefreshActions();
	}

	private void OpenModsDirectory()
	{
		if (_isBusy) return;
		try
		{
			var path = _projectDataRoot.ModsDirectoryPath;
			Directory.CreateDirectory(path);
			if (OS.ShellOpen(path) != Error.Ok) _showcasePage.ShowLoadError(() => T("launcher.open", path));
		}
		catch (Exception error) { _showcasePage.ShowLoadError(() => FormatLoadError(error)); }
	}

	private void OnImportPressed()
	{
		if (_isBusy) return;
		if (!HasStoragePermission())
		{
			OnRefreshRequested();
			return;
		}
		_importModDialog.PopupCenteredRatio();
	}

	private bool IsLauncherActive() => GodotObject.IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion();

	private async void OnImportFileSelected(string path)
	{
		if (_isBusy) return;
		SetBusy(true, T("launcher.import"));
		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!IsLauncherActive()) return;
			var ids = await Task.Run(() => _launcher.ImportArchive(path));
			if (IsLauncherActive() && RefreshMods())
				_showcasePage.ShowMessage(() => T("launcher.imported", string.Join(T("launcher.separator"), ids)), isError: false);
		}
		catch (Exception exception)
		{
			if (ModDiagnostic.From(exception) is { } issue)
				_logger.Warning(_copy.Explain(issue));
			else _logger.Error("Importing MOD archive failed.", exception);
			if (IsLauncherActive()) _showcasePage.ShowLoadError(() => _copy.Failure(exception, "launcher.import_error"));
		}
		finally
		{
			if (IsLauncherActive()) SetBusy(false);
		}
	}

	private bool RefreshMods()
	{
		if (!HasStoragePermission())
		{
			ShowStoragePermissionRequired();
			return false;
		}

		_waitingForStoragePermission = false;
		_showcasePage.SetEmptyStateMessage(_modSetupMessage);
		_showcasePage.SetRefreshButtonText(T("ui.mod_showcase_page.text_0004"));
		try
		{
			var issues = new List<string>();
			var rejected = new List<string>();
			var (mods, settings) = _launcher.Scan(issues.Add, rejected.Add);
			if (GetParent() is MainMenu && Game.IsInitialized)
			{
				var active = Game.ActiveModLoadout;
				settings = settings with
				{
					GameOrders = settings.GetOrders(), PrimaryModId = active.PrimaryMod.ModId,
					EnabledAddonIds = active.AddonMods.Select(m => m.ModId).ToArray()
				};
			}
			_showcasePage.Configure(mods, settings, issues.Count == 0 ? null : () => T("launcher.bad", issues.Count) + " " + string.Join(T("launcher.separator"), rejected));
			foreach (var issue in issues) _logger.Warning(issue);
			return issues.Count == 0 && _showcasePage.ResolvedLoadout != null;
		}
		catch (Exception exception)
		{
			_showcasePage.Configure([], LauncherSettingsRecord.Empty);
			_logger.Error("Scanning for MODs failed.", exception);
			_showcasePage.ShowLoadError(() => FormatLoadError(exception));
			return false;
		}
	}

	private string FormatLoadError(Exception exception) => exception switch
	{
		Content.Themes.ThemeUnavailableException theme => T("launcher.theme_required", theme.Key),
		UnauthorizedAccessException => T("launcher.denied"),
		FileNotFoundException or DirectoryNotFoundException => T("launcher.incomplete"),
		_ => _copy.Failure(exception, "launcher.load_error"),
	};

	private async void OnStartRequested(ModLoadout loadout)
	{
		if (_isBusy)
		{
			return;
		}

		Game.StateOwner? previous = Game.IsInitialized ? Game.CaptureOwner() : null;
		SetBusy(true, T("launcher.loading", _copy.Listing(loadout.PrimaryMod).Name.Trim(), loadout.AddonMods.Count));

		try
		{
			await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
			if (!IsLauncherActive()) return;
			if (!ReferenceEquals(loadout, _showcasePage.ResolvedLoadout) ||
				!(previous?.IsCurrent ?? !Game.IsInitialized))
			{
				SetBusy(false);
				return;
			}
			_launcher.Start(loadout, GetTree(), _logger);
		}
		catch (Exception exception)
		{
			if (!IsLauncherActive()) return;
			SetBusy(false);
			_logger.Error("Starting the selected MOD loadout failed.", exception);
			_showcasePage.ShowLoadError(() => FormatLoadError(exception) + "\n" + T("launcher.load_hint",
				string.Join(T("launcher.separator"), loadout.ModsInLoadOrder.Select(m => m.ModId))));
		}
	}
}
