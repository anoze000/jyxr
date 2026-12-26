using Game.Application;
using Game.Godot.Persistence;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class SystemPanel : Control, IPanelBackHandler
{
	private BaseButton _backButton = null!;
	private Button _consoleButton = null!;
	private Button _mainMenuButton = null!;
	private Button _exitGameButton = null!;
	private Button _loadButton = null!;
	private Button _saveButton = null!;
	private Button _deleteSaveButton = null!;
	private IDisposable? _adventureStateSubscription;

	public override void _Ready()
	{
		GetNode<TextureRect>("%Background").Texture = AssetResolver.LoadTexture("地图.竹林");
		_backButton = GetNode<BaseButton>("%BackButton");
		_consoleButton = GetNode<Button>("%ConsoleButton");
		_mainMenuButton = GetNode<Button>("%MainMenuButton");
		_exitGameButton = GetNode<Button>("%ExitGameButton");
		_loadButton = GetNode<Button>("%LoadButton");
		_saveButton = GetNode<Button>("%SaveButton");
		_deleteSaveButton = GetNode<Button>("%DeleteSaveButton");

		void Localize()
		{
			_consoleButton.Text = Game.Ui["ui.system_panel.text_0001"];
			_mainMenuButton.Text = Game.Ui["ui.system_panel.text_0002"];
			_exitGameButton.Text = Game.Ui["ui.system_panel.text_0003"];
			_deleteSaveButton.Text = Game.Ui["ui.system_panel.text_0004"];
			_saveButton.Text = Game.Ui["ui.system_panel.text_0005"];
			_loadButton.Text = Game.Ui["ui.system_panel.text_0006"];
			GetNode<Label>("ContentRoot/HotkeyHint").Text = Game.Ui["system.quick_keys",
				Shortcut("quick_save"), Shortcut("quick_load")];
			ApplyNoRegretRestrictions();
		}
		var root = GetNode<Control>("ContentRoot");
		JianghuBook.Place(_backButton, 1665, 15, 143, 143);
		JianghuBook.Place(root.GetNode<Label>("HotkeyHint"), 240, 964, 1440, 64);
		foreach (var button in root.GetNode("ActionRow").GetChildren().OfType<Button>())
		{
			foreach (var color in new[] { "font_color", "font_focus_color", "font_hover_color", "font_pressed_color", "font_disabled_color" })
				button.RemoveThemeColorOverride(color);
			JianghuBook.ActionStyle(button, 34);
			var normal = JianghuTheme.Flat(new("F0DFBB"), new("966331"), 2, 13);
			button.AddThemeStyleboxOverride("normal", normal);
			button.AddThemeColorOverride("font_color", new Color("392419"));
			button.AddThemeColorOverride("font_focus_color", new Color("803E21"));
			button.CustomMinimumSize = new(214, 87);
			button.AddThemeColorOverride("icon_normal_color", new Color("F5DCA3"));
			button.AddThemeColorOverride("icon_hover_color", new Color("FFF2C2"));
			button.AddThemeColorOverride("icon_focus_color", new Color("FFE3A1"));
			button.ClipText = true;
		}
		JianghuTheme.Field(this, "system");
		JianghuTheme.InkAction(_backButton, 30);
		Localize();
		Game.OnLanguageChanged(this, Localize);

		_backButton.Pressed += HandleBack;
		_consoleButton.Pressed += OnConsolePressed;
		_mainMenuButton.Pressed += () => { if (Active) GameFlow.ReturnToMainMenu(); };
		_exitGameButton.Pressed += OnExitGamePressed;
		_loadButton.Pressed += () => OpenSaveSlots(SaveSlotPanelMode.Load, "load");
		_saveButton.Pressed += OnSavePressed;
		_deleteSaveButton.Pressed += () => OpenSaveSlots(SaveSlotPanelMode.Delete, "delete");

		_consoleButton.Visible = Game.Config.ConsoleEnabled;
		_adventureStateSubscription = Game.Session.Events.Subscribe<AdventureStateChangedEvent>(_ => ApplyNoRegretRestrictions());
		ApplyNoRegretRestrictions();
	}

	private static string Shortcut(StringName action)
	{
		var key = InputMap.ActionGetEvents(action).OfType<InputEventKey>().FirstOrDefault();
		if (key == null) return Game.Ui["system.unbound"];
		var code = key.Keycode != Key.None ? key.GetKeycodeWithModifiers() : key.GetPhysicalKeycodeWithModifiers();
		return OS.GetKeycodeString(code);
	}

	private bool Active => IsInsideTree() && !IsQueuedForDeletion() && UIRoot.Instance.CanRestoreFocus(this);

	public void HandleBack() { if (Active) UIRoot.Instance.CloseMainPanel(); }

	private async void OnExitGamePressed()
	{
		if (!Active) return;
		var current = JianghuBook.Capture(this);
		if (!await UIRoot.Instance.ShowConfirmAsync(
			Game.Ui["system.exit"]) || !current() || !Active)
		{
			return;
		}

		GetTree().Quit();
	}

	public override void _ExitTree()
	{
		_adventureStateSubscription?.Dispose();
		_adventureStateSubscription = null;
		base._ExitTree();
	}

	private void OnConsolePressed()
	{
		if (!Active || !Game.Config.ConsoleEnabled)
		{
			return;
		}

		try
		{
			UIRoot.Instance.ShowConsolePanel();
		}
		catch (Exception exception)
		{
			Game.Logger.Error("Opening console panel failed.", exception);
			UIRoot.Instance.ShowSuggestion(Game.Ui["system.console_error"]);
		}
	}

	private void OnSavePressed()
	{
		if (!Active) return;
		if (Game.State.Adventure.NoRegret)
		{
			UIRoot.Instance.ShowSuggestion(Game.Ui["code.systempanel_0006"]);
			return;
		}

		OpenSaveSlots(SaveSlotPanelMode.Save, "save");
	}

	private void OpenSaveSlots(SaveSlotPanelMode mode, string operationName)
	{
		if (!Active) return;
		try
		{
			UIRoot.Instance.ShowSaveSlotSelectionPanel(mode);
		}
		catch (Exception exception)
		{
			Game.Logger.Error($"Opening {operationName} slot panel failed.", exception);
			UIRoot.Instance.ShowSuggestion(Game.Ui["system.slots_error"]);
		}
	}

	private void ApplyNoRegretRestrictions()
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
		{
			return;
		}

		var noRegret = Game.State.Adventure.NoRegret;
		_saveButton.Disabled = noRegret;
		_saveButton.Modulate = noRegret ? new Color(0.55f, 0.55f, 0.55f, 0.72f) : Colors.White;
		_saveButton.TooltipText = noRegret ? Game.Ui["code.systempanel_0006"] : string.Empty;
	}
}
