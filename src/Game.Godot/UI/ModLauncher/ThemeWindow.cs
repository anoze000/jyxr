using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.ModLauncher;

// The manager is a recovery surface. Neither the selected theme nor the preview
// owns its controls. A launcher inspection must not publish a session or mount PCKs.
internal sealed partial class ThemeWindow : Window
{
	private ModShowcasePage? _library;
	private ThemeSelection? _front, _selection;
	private ModLoadout? _loadout;
	private ModContext? _target;
	private LauncherText _copy = null!;
	private IDiagnosticLogger _logger = null!;
	private Game.StateOwner? _owner;
	private ProjectDataRoot _root = null!;
	private bool _closed, _game, _readOnly;
	private int _request;
	private string? _problemOwner;
	private string? _previewLocale;
	private Task<LoadedModContent>? _loading;
	private string T(string key, params object[] args) => _copy.Get("themes." + key, args);

	internal static void OpenLauncher(ModLauncherPanel panel, ModShowcasePage library, LauncherText copy, IDiagnosticLogger logger)
	{
		if (panel.GetNodeOrNull<Window>("Themes") != null) return;
		var window = new ThemeWindow
		{
			_front = panel.ThemeSelection, _library = library, _copy = copy, _logger = logger,
			_root = ProjectDataRootResolver.Resolve(), _target = library.SelectedGame, _loadout = library.ResolvedLoadout,
			_owner = Game.IsInitialized ? Game.CaptureOwner() : null
		};
		window.ShowManager(panel, false);
	}

	internal static void OpenRuntime(UIRoot parent)
	{
		if (!Game.IsInitialized || Game.Session.IsRetired || parent.GetNodeOrNull<Window>("Themes") != null ||
			parent.GetNodeOrNull<Window>("RuntimeLanguage") != null || parent.GetTree().HasGroup("mod_library")) return;
		if (!parent.CanOpenThemes) { parent.ShowSuggestion(Game.Display.Ui("language.wait")); return; }
		var window = new ThemeWindow
		{
			_copy = new(Game.Ui.Language), _logger = Game.Logger, _owner = Game.CaptureOwner(),
			_root = Game.PrimaryMod.ProjectDataRoot, _target = Game.PrimaryMod, _loadout = Game.ActiveModLoadout
		};
		window.ShowManager(parent, true);
	}

	private void ShowManager(Control parent, bool runtime)
	{
		Name = "Themes";
		Exclusive = Transient = true;
		Visible = false;
		GuiEmbedSubwindows = parent.GetViewport().GuiEmbedSubwindows;
		// Let containers wrap at the actual window width, including embedded subwindows.
		MinSize = new(720, 500);
		Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Launcher, locale: _copy.Language);
		AutoTranslateMode = AutoTranslateModeEnum.Disabled;
		var focus = parent.GetViewport().GuiGetFocusOwner();
		TreeExited += () =>
		{
			if (_routing || _owner is { IsCurrent: false } || focus == null || !IsInstanceValid(focus) ||
				!focus.IsInsideTree() || !focus.IsVisibleInTree() || focus.FocusMode == Control.FocusModeEnum.None ||
				focus is BaseButton { Disabled: true }) return;
			focus.GrabFocus();
		};
		parent.AddChild(this);
		Build();
		ReadingWindowLayout.Open(this, new(1150, 790));
		ChooseScope(runtime);
		_close.GrabFocus();
	}

	private bool Alive => !_closed && IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion() &&
		(_owner?.IsCurrent ?? true) && (_library == null || IsInstanceValid(_library) &&
		_library.SelectedGame == _target && ReferenceEquals(_library.ResolvedLoadout, _loadout));

	public override void _Process(double delta)
	{
		if (!_closed && !Alive) Finish();
	}

	private async void ChooseScope(bool game)
	{
		if (!Alive) return;
		int request = ++_request;
		_game = game;
		_readOnly = false;
		_problemOwner = null;
		_previewLocale = null;
		ReleaseSelection();
		SetScope();
		try
		{
			if (!game) _selection = _front!;
			else if (_target == null || _loadout == null) { Problem(T("loadfailed")); return; }
			else
			{
				var id = _target.ModId;
				bool sameGame = Game.IsInitialized && Game.PrimaryMod.ModId == id;
				if (sameGame && _loadout.CreateVersionReferences().SequenceEqual(Game.ActiveModLoadout.CreateVersionReferences()))
				{
					_previewLocale = Game.TextLanguage;
					_selection = UIRoot.Instance.ThemeSelection;
				}
				else
				{
					_readOnly = sameGame;
					_loadout.ValidateClientVersion(GameRuntimeBootstrap.ClientVersion);
					if (_loadout.ModsInLoadOrder.Any(m => m.PackFilePaths.Count != 0))
					{
						Problem(T("pack"));
						return;
					}
					// Rapid tab changes share the one in-flight read for this fixed loadout.
					if (_loading is not { IsCompleted: false })
					{
						var inputs = GameRuntimeBootstrap.ContentInputs(_loadout);
						var loader = new JsonContentLoader { StoryCommandValidator = _loadout.ValidateStoryCommand };
						_loading = Task.Run(() => loader.LoadModContent(inputs));
					}
					var content = await _loading;
					_loading = null;
					if (!Alive || request != _request) return;
					var media = AssetResolver.PrepareMedia(content, _logger);
					var offers = content.ThemeOffers;
					var store = new LauncherSettingsStore(_root.LauncherSettingsPath);
					var settings = store.LoadOrEmpty();
					_previewLocale = content.Repository.PrimaryLanguages?.Resolve(settings.Languages?.ForGame(id));
					_selection = new(id, store, settings.Themes, () =>
						offers.Assemble(media, _root.ThemeDirectory(false)), planning: true);
				}
			}
			if (!_selection.Planning) _selection.Refresh();
			Display();
		}
		catch (Exception ex)
		{
			if (!Alive || request != _request) return;
			_logger.Warning(ex.Message);
			ReleaseSelection();
			if (ex is ThemeUnavailableException required)
			{
				_problemOwner = Provider(required.Key);
				Problem(_copy.Get("launcher.theme_required", required.Key));
			}
			else Problem(T("loadfailed"));
		}
	}

	private void ReleaseSelection()
	{
		if (_selection?.Planning == true) _selection.Retire();
		_selection = null;
	}

	private void Change(bool restore = false)
	{
		if (!Alive || _selection == null || _readOnly || !restore && (_apply.Disabled || _list.GetSelectedItems().Length != 1)) return;
		try
		{
			var change = restore ? _selection.Restore() : _selection.Select(_rows[_list.GetSelectedItems().Single()].Key);
			Display(_selection.Pending ?? _selection.Effective.Key);
			Notice(T(change switch
			{
				ThemeChange.RestartRequired => "queued", ThemeChange.OnLaunch => "planned", _ => "applied"
			}));
		}
		catch (Exception e) { Fail(e); }
	}

	private void CancelPending()
	{
		if (!Alive || _selection == null || _readOnly) return;
		try { _selection.CancelPending(); Display(); Notice(T("cancelled")); }
		catch (Exception e) { Fail(e); }
	}

	private void Fail(Exception e)
	{
		_logger.Warning(e.Message);
		Display(_list.GetSelectedItems() is [var index] ? _rows[index].Key : null);
		Notice(T(e switch { ThemeUnavailableException => "broken", ThemePreviewChangedException => "changed",
			_ => "failed" }), true);
	}

	private void Pick() => CreateImportDialog()?.PopupCenteredRatio();

	internal FileDialog? CreateImportDialog()
	{
		if (!Alive || _selection == null || _readOnly || _picker != null) return null;
		int request = _request;
		var dialog = _picker = new FileDialog
		{
			Name = "ImportFile", Title = T("import"), FileMode = FileDialog.FileModeEnum.OpenFile,
			Access = FileDialog.AccessEnum.Filesystem, Filters = ["*.json;JSON", "*.zip;MOD"],
			Theme = Theme, Transient = true, Exclusive = true, UseNativeDialog = true
		};
		AddChild(dialog);
		dialog.Canceled += () => ReleasePicker(dialog);
		dialog.FileSelected += path =>
		{
			if (_picker != dialog) return;
			ReleasePicker(dialog);
			if (request == _request && Alive) Import(path);
		};
		return dialog;
	}

	private void ReleasePicker(FileDialog dialog)
	{
		if (_picker != dialog) return;
		_picker = null;
		dialog.QueueFree();
	}

	private FileDialog? _picker;
	private void Import(string path)
	{
		if (!Alive || _selection == null || _readOnly) return;
		try
		{
			var result = ThemeLibrary.Install(_selection.Choices, _root.ThemeDirectory(!_game), path);
			if (result.Detail != null) _logger.Warning(result.Detail);
			_selection.Refresh();
			Display(result.Key);
			Notice(result.Status switch
			{
				ThemeImportStatus.Installed => T("installed", NameOf(result.Key!)),
				ThemeImportStatus.Duplicate => T("duplicate", NameOf(result.Key!)),
				ThemeImportStatus.RequiresMod => T("modonly"),
				ThemeImportStatus.WrongScope => T("wrong"),
				ThemeImportStatus.StorageError => T("failed"),
				_ => T("invalid")
			}, result.Status != ThemeImportStatus.Installed);
			if (result.Status == ThemeImportStatus.RequiresMod) { _problemOwner = null; _mods.GrabFocus(); }
		}
		catch (Exception e) { Fail(e); }
	}

	private bool _routing;
	private void ManageMods()
	{
		if (!Alive) return;
		if (_library != null)
		{
			_routing = true;
			_library.ShowProvider(_problemOwner);
			Finish();
		}
		else if (GetTree().CurrentScene is MainMenu menu && menu.OpenLauncher(_problemOwner))
		{
			_routing = true;
			Finish();
		}
		else Notice(T("runtime"));
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (e.IsActionPressed("ui_cancel")) { SetInputAsHandled(); Finish(); }
	}

	private void Finish()
	{
		if (_closed) return;
		_closed = true;
		Hide();
		QueueFree();
	}

	public override void _ExitTree()
	{
		_closed = true;
		ReleaseSelection();
	}
}
