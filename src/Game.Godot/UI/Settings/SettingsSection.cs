using Game.Application;
using Game.Godot.Persistence;
using Game.Godot.Settings;
using Godot;

namespace Game.Godot.UI;

public partial class SettingsSection : Control
{
	private const int MinBattleSpeedMultiplier = 1;
	private const int MaxBattleSpeedMultiplier = 5;
	private static IReadOnlyList<(string Label, ScreenAspectMode Value)> ScreenAspectOptions =>
	[
		(Game.Ui["settings.free"], ScreenAspectMode.Unlimited),
		("16:9", ScreenAspectMode.Ratio16x9),
		("18:9", ScreenAspectMode.Ratio18x9),
		("20:9", ScreenAspectMode.Ratio20x9),
	];
	private static IReadOnlyList<(string Label, WindowDisplayMode Value)> WindowDisplayOptions =>
	[
		(Game.Ui["settings.window"], WindowDisplayMode.Windowed),
		(Game.Ui["settings.fullscreen"], WindowDisplayMode.Fullscreen),
	];

	private CheckBox _showBattleBoardCheckBox = null!;
	private CheckBox _showBattleHpCheckBox = null!;
	private CheckBox _autoSaveCheckBox = null!;
	private CheckBox _largeMapMovementAnimationCheckBox = null!;
	private CheckBox _autoBattleCheckBox = null!;
	private CheckBox _hideBattleHudDuringAutomatedTurnsCheckBox = null!;
	private CheckBox _battleSpeedUpCheckBox = null!;
	private CheckBox _typewriterDialogCheckBox = null!;
	private HSlider _battleSpeedMultiplierSlider = null!;
	private Label _battleSpeedMultiplierValueLabel = null!;
	private OptionButton _screenAspectOptionButton = null!;
	private Control _windowDisplayRow = null!;
	private OptionButton _windowDisplayOptionButton = null!;
	private CheckBox _musicCheckBox = null!;
	private CheckBox _sfxCheckBox = null!;
	private IDisposable? _adventureStateSubscription;

	public override void _Ready()
	{
		_showBattleBoardCheckBox = GetNode<CheckBox>("%ShowBattleBoardCheckBox");
		_showBattleHpCheckBox = GetNode<CheckBox>("%ShowBattleHpCheckBox");
		_autoSaveCheckBox = GetNode<CheckBox>("%AutoSaveCheckBox");
		_largeMapMovementAnimationCheckBox = GetNode<CheckBox>("%LargeMapMovementAnimationCheckBox");
		_autoBattleCheckBox = GetNode<CheckBox>("%AutoBattleCheckBox");
		_hideBattleHudDuringAutomatedTurnsCheckBox = GetNode<CheckBox>("%HideBattleHudDuringAutomatedTurnsCheckBox");
		_battleSpeedUpCheckBox = GetNode<CheckBox>("%BattleSpeedUpCheckBox");
		_typewriterDialogCheckBox = GetNode<CheckBox>("%TypewriterDialogCheckBox");
		_battleSpeedMultiplierSlider = GetNode<HSlider>("%BattleSpeedMultiplierSlider");
		_battleSpeedMultiplierValueLabel = GetNode<Label>("%BattleSpeedMultiplierValueLabel");
		_screenAspectOptionButton = GetNode<OptionButton>("%ScreenAspectOptionButton");
		_windowDisplayRow = GetNode<Control>("%WindowDisplayRow");
		_windowDisplayOptionButton = GetNode<OptionButton>("%WindowDisplayOptionButton");
		_musicCheckBox = GetNode<CheckBox>("%MusicCheckBox");
		_sfxCheckBox = GetNode<CheckBox>("%SfxCheckBox");

		var combat = GetNode<VBoxContainer>("CombatCard/CombatContent");
		var display = GetNode<VBoxContainer>("ExperienceCard/ExperienceContent");
		var language = new Button { Name = "RuntimeLanguageButton" };
		language.AddThemeFontSizeOverride("font_size", 28);
		_typewriterDialogCheckBox.GetParent().AddChild(language);
		language.Pressed += () => ModLauncher.LanguageWindow.OpenRuntime(UIRoot.Instance);
		var themes = new Button { Name = "RuntimeThemeButton" };
		themes.AddToGroup("theme_recovery");
		themes.AddThemeFontSizeOverride("font_size", 28);
		_typewriterDialogCheckBox.GetParent().AddChild(themes);
		themes.Pressed += () => ModLauncher.ThemeWindow.OpenRuntime(UIRoot.Instance);
		void Localize()
		{
			GetNode<Label>("SettingsTitle").Text = Game.Ui["ui.settings_section.text_0001"];
			combat.GetNode<Label>("CombatTitle").Text = Game.Ui["ui.settings_section.text_0002"];
			_showBattleBoardCheckBox.Text = Game.Ui["ui.settings_section.text_0003"];
			_showBattleHpCheckBox.Text = Game.Ui["ui.settings_section.text_0004"];
			_autoBattleCheckBox.Text = Game.Ui["ui.settings_section.text_0005"];
			_battleSpeedUpCheckBox.Text = Game.Ui["ui.settings_section.text_0006"];
			_hideBattleHudDuringAutomatedTurnsCheckBox.Text = Game.Ui["ui.settings_section.text_0007"];
			combat.GetNode<Label>("BattleSpeedMultiplierRow/BattleSpeedMultiplierTitle").Text = Game.Ui["ui.settings_section.text_0008"];
			_hideBattleHudDuringAutomatedTurnsCheckBox.TooltipText = Game.Ui["ui.settings_section.tooltip_text_0001"];
			display.GetNode<Label>("ExperienceTitle").Text = Game.Ui["ui.settings_section.text_0010"];
			_musicCheckBox.Text = Game.Ui["ui.settings_section.text_0011"];
			_sfxCheckBox.Text = Game.Ui["ui.settings_section.text_0012"];
			_autoSaveCheckBox.Text = Game.Ui["ui.settings_section.text_0013"];
			_largeMapMovementAnimationCheckBox.Text = Game.Ui["ui.settings_section.text_0014"];
			_typewriterDialogCheckBox.Text = Game.Ui["ui.settings_section.text_0015"];
			display.GetNode<Label>("ScreenAspectRow/ScreenAspectTitle").Text = Game.Ui["ui.settings_section.text_0016"];
			display.GetNode<Label>("WindowDisplayRow/WindowDisplayTitle").Text = Game.Ui["ui.settings_section.text_0017"];
			language.Text = Game.Display.Ui("language.runtime") + "  (F8)";
			themes.Text = new ModLauncher.LauncherText(Game.Ui.Language).Get("themes.title") + "  (F7)";
			if (_typewriterDialogCheckBox.GetParent().GetNodeOrNull<Button>("ReadingSettings") is { } reading)
				reading.Text = Game.Ui["code.settingssection_0016"];
			OptionButtonBinder.PopulateEnum(_screenAspectOptionButton, ScreenAspectOptions);
			OptionButtonBinder.PopulateEnum(_windowDisplayOptionButton, WindowDisplayOptions);
			ApplySettingsToControls(Game.UserSettings.Current);
			ApplyNoRegretRestrictions();
		}
		Localize();
		Game.OnLanguageChanged(this, Localize);

		_showBattleBoardCheckBox.Toggled += _ => UpdateSettings("战斗棋盘显示");
		_showBattleHpCheckBox.Toggled += _ => UpdateSettings("战斗血条显示");
		_autoSaveCheckBox.Toggled += _ => UpdateSettings("自动存档");
		_largeMapMovementAnimationCheckBox.Toggled += _ => UpdateSettings("大地图移动动画");
		_autoBattleCheckBox.Toggled += _ => UpdateSettings("自动战斗");
		_hideBattleHudDuringAutomatedTurnsCheckBox.Toggled += _ => UpdateSettings("战场自动行动时隐藏操作栏");
		_battleSpeedUpCheckBox.Toggled += _ => UpdateSettings("战斗加速");
		_typewriterDialogCheckBox.Toggled += _ => UpdateSettings("对话逐字显示");
		_musicCheckBox.Toggled += _ => UpdateSettings("音乐");
		_sfxCheckBox.Toggled += _ => UpdateSettings("音效");
		_battleSpeedMultiplierSlider.ValueChanged += OnBattleSpeedMultiplierChanged;
		_screenAspectOptionButton.ItemSelected += _ => UpdateSettings("画面尺寸");
		_windowDisplayOptionButton.ItemSelected += _ => UpdateSettings("窗口模式");

		_windowDisplayRow.Visible = Game.IsDesktopPlatform;
		if (Game.ContentRepository.ReadingTexts.Entries.Count > 0 || Game.UserSettings.Reading.ReadableFont ||
			Game.ActiveModLoadout.Capabilities.Supports(global::Game.Application.Mods.ModCapabilities.Fonts))
		{
			var reading = new Button { Name = "ReadingSettings", Text = Game.Ui["code.settingssection_0016"] };
			reading.AddThemeFontSizeOverride("font_size", 28);
			_typewriterDialogCheckBox.GetParent().AddChild(reading);
			reading.Pressed += () => ReadingPreferencesPanel.Open(this);
		}
		StyleSection(combat, display);
		_adventureStateSubscription = Game.Session.Events.Subscribe<AdventureStateChangedEvent>(_ => ApplyNoRegretRestrictions());
	}

	private void StyleSection(VBoxContainer combat, VBoxContainer display)
	{
		// Keep the native controls and no-signal updates. A long translation or
		// an optional reading entry may enlarge one leaf, never the footer.
		var gold = new Color("D6AF69");
		foreach (var column in new[] { combat, display })
		{
			var card = column.GetParent<PanelContainer>();
			JianghuBook.Place(card, column == combat ? 168 : 974, 148, 778, 650);
			card.AddThemeStyleboxOverride("panel", JianghuTheme.Flat(new("182420ED"), gold, 2, 28));
			var scroll = new ScrollContainer { Name = "Options", FollowFocus = true,
				HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
			card.AddChild(scroll);
			column.Reparent(scroll, false);
			column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			column.AddThemeConstantOverride("separation", 9);
			JianghuTheme.Caption(column.GetChild<Label>(0), 38, true);
		}
		JianghuTheme.Caption(GetNode<Label>("SettingsTitle"), 52, true);
		var focus = JianghuTheme.Flat(Colors.Transparent, gold, 3, 0);
		foreach (var node in FindChildren("*", "Button", true, false).OfType<Button>())
		{
			node.AddThemeStyleboxOverride("focus", focus);
			if (node is OptionButton option)
			{
				option.FitToLongestItem = false;
				option.CustomMinimumSize = new(390, 64);
				option.GetPopup().AddThemeFontSizeOverride("font_size", 30);
				continue;
			}
			node.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			node.SizeFlagsHorizontal = SizeFlags.ExpandFill;
			node.CustomMinimumSize = new(0, 64);
			if (node is not CheckBox) continue;
			foreach (var state in new[] { "normal", "pressed", "hover", "hover_pressed", "disabled" })
			{
				var fill = state switch
				{
					"hover" or "hover_pressed" => new Color("79532C"),
					"pressed" => new Color("244843"),
					_ => new Color("19191487")
				};
				node.AddThemeStyleboxOverride(state, JianghuTheme.Flat(fill, gold, 0, 7));
			}
			node.AddThemeFontSizeOverride("font_size", 30);
			node.AddThemeColorOverride("font_color", new Color("FFF0D3"));
			node.AddThemeColorOverride("font_focus_color", gold);
			node.AddThemeColorOverride("font_pressed_color", new Color("F3DDAD"));
		}
		_battleSpeedMultiplierSlider.AddThemeStyleboxOverride("focus", focus);
		JianghuTheme.Field(this, "settings");
		_showBattleBoardCheckBox.GrabFocus();
	}

	public override void _ExitTree()
	{
		_adventureStateSubscription?.Dispose();
		_adventureStateSubscription = null;
		base._ExitTree();
	}

	private void UpdateSettings(string displayName)
	{
		try
		{
			Game.UserSettings.Update(_ => ReadSettingsFromControls());
		}
		catch (Exception exception)
		{
			Game.Logger.Error($"Failed to apply setting '{displayName}'.", exception);
			ApplySettingsToControls(Game.UserSettings.Current);
			ApplyNoRegretRestrictions();
			UIRoot.Instance.ShowSuggestion(Game.Ui["settings.failed"]);
		}
	}

	private void OnBattleSpeedMultiplierChanged(double value)
	{
		var multiplier = ClampBattleSpeedMultiplier((int)Math.Round(value));
		_battleSpeedMultiplierSlider.SetValueNoSignal(multiplier);
		UpdateBattleSpeedMultiplierLabel(multiplier);
		UpdateSettings("战斗加速倍率");
	}

	private void ApplySettingsToControls(UserSettingsRecord settings)
	{
		_showBattleBoardCheckBox.SetPressedNoSignal(settings.ShowBattleBoard);
		_showBattleHpCheckBox.SetPressedNoSignal(settings.ShowBattleHp);
		_autoSaveCheckBox.SetPressedNoSignal(settings.AutoSave);
		_largeMapMovementAnimationCheckBox.SetPressedNoSignal(settings.LargeMapMovementAnimationEnabled);
		_autoBattleCheckBox.SetPressedNoSignal(settings.AutoBattle);
		_hideBattleHudDuringAutomatedTurnsCheckBox.SetPressedNoSignal(settings.HideBattleHudDuringAutomatedTurns);
		_battleSpeedUpCheckBox.SetPressedNoSignal(settings.BattleSpeedUp);
		_typewriterDialogCheckBox.SetPressedNoSignal(settings.DialogueTypewriterEnabled);
		_battleSpeedMultiplierSlider.SetValueNoSignal(ClampBattleSpeedMultiplier(settings.BattleSpeedMultiplier));
		UpdateBattleSpeedMultiplierLabel((int)_battleSpeedMultiplierSlider.Value);
		OptionButtonBinder.SelectEnumNoSignal(_screenAspectOptionButton, settings.ScreenAspectMode);
		OptionButtonBinder.SelectEnumNoSignal(_windowDisplayOptionButton, settings.WindowDisplayMode);
		_musicCheckBox.SetPressedNoSignal(settings.MusicEnabled);
		_sfxCheckBox.SetPressedNoSignal(settings.SfxEnabled);
	}

	private UserSettingsRecord ReadSettingsFromControls()
	{
		var current = Game.UserSettings.Current;
		return current with
		{
			ShowBattleHp = _showBattleHpCheckBox.ButtonPressed,
			AutoSave = Game.State.Adventure.NoRegret ? current.AutoSave : _autoSaveCheckBox.ButtonPressed,
			AutoBattle = _autoBattleCheckBox.ButtonPressed,
			HideBattleHudDuringAutomatedTurns = _hideBattleHudDuringAutomatedTurnsCheckBox.ButtonPressed,
			BattleSpeedUp = _battleSpeedUpCheckBox.ButtonPressed,
			BattleSpeedMultiplier = ClampBattleSpeedMultiplier((int)Math.Round(_battleSpeedMultiplierSlider.Value)),
			MusicEnabled = _musicCheckBox.ButtonPressed,
			SfxEnabled = _sfxCheckBox.ButtonPressed,
			DialogueTypewriterEnabled = _typewriterDialogCheckBox.ButtonPressed,
			ShowBattleBoard = _showBattleBoardCheckBox.ButtonPressed,
			LargeMapMovementAnimationEnabled = _largeMapMovementAnimationCheckBox.ButtonPressed,
			ScreenAspectMode = OptionButtonBinder.ReadSelectedEnum(_screenAspectOptionButton, ScreenAspectMode.Unlimited),
			WindowDisplayMode = OptionButtonBinder.ReadSelectedEnum(_windowDisplayOptionButton, WindowDisplayMode.Windowed),
		};
	}

	private void ApplyNoRegretRestrictions()
	{
		if (!GodotObject.IsInstanceValid(this) || !IsInsideTree())
		{
			return;
		}

		var noRegret = Game.State.Adventure.NoRegret;
		_autoSaveCheckBox.Disabled = noRegret;
		_autoSaveCheckBox.SetPressedNoSignal(noRegret || Game.UserSettings.Current.AutoSave);
		_autoSaveCheckBox.TooltipText = noRegret ? Game.Ui["code.settingssection_0019"] : string.Empty;
	}

	private void UpdateBattleSpeedMultiplierLabel(int multiplier) =>
		_battleSpeedMultiplierValueLabel.Text = Game.Ui["code.settingssection_0020", multiplier];

	private static int ClampBattleSpeedMultiplier(int multiplier) =>
		Math.Clamp(multiplier, MinBattleSpeedMultiplier, MaxBattleSpeedMultiplier);
}
