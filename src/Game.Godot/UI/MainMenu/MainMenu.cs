using Game.Application;
using Game.Application.Mods;
using Game.Core.Definitions;
using Game.Godot.UI.ModLauncher;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class MainMenu : Control
{
	private TextureButton _startButton = null!;
	private TextureButton _loadButton = null!;
	private TextureButton _musicButton = null!;
	private Button _switchButton = null!;
	private TextureRect _background = null!;
	private bool _isStarting;
	private TitleNavigationView? _navigation;
	private VBoxContainer _column = null!;
	private LayoutPage? _layout;
	internal Control? MenuSlot => _layout?.TitleSlot;
	private Control? _overlay;
	private readonly List<BaseButton> _extraButtons = [];

	public override void _EnterTree() => LocaleFonts.Attach(this);

	public override void _Ready()
	{
		if (!Game.IsInitialized)
		{
			throw new InvalidOperationException("Game runtime must be initialized by the mod launcher before opening main menu.");
		}

		_background = GetNode<TextureRect>("%Bg");
		_column = GetNode<VBoxContainer>("VBoxContainer");
		var themes = UIRoot.Instance.Themes;
		_startButton = GetNode<TextureButton>("%StartButton");
		_loadButton = GetNode<TextureButton>("%LoadButton");
		_musicButton = GetNode<TextureButton>("%MusicButton");

		_startButton.Pressed += OnStartPressed;
		_loadButton.Pressed += OnLoadPressed;
		_musicButton.Pressed += OnMusicPressed;
		_switchButton = GetNode<Button>("%SwitchMods");
		_switchButton.Pressed += OnCorner;
		void Fonts()
		{
			foreach (var button in _column.GetChildren().OfType<TextureButton>())
			{
				var target = button == _startButton ? "title.start" : button == _loadButton ? "title.load" :
					button == _musicButton ? "title.music" : "title:ink-button";
				button.GetNode<Label>("Label").Theme = LocaleFonts.Snapshot("title", Game.TextLanguage, target, false);
			}
			_switchButton.Theme = LocaleFonts.Snapshot("title", Game.TextLanguage, "title.mods", false);
		}
		Fonts();
		void Localize()
		{
			var style = Game.ActiveModLoadout.TitleStyle;
			void Caption(TextureButton button, string text)
			{
				var label = button.GetNode<Label>("Label");
				label.Text = ReadingTypography.Printable(label.GetThemeFont("font"), text);
				label.MouseFilter = MouseFilterEnum.Ignore;
				int height = style?.HeightFor(3) ?? 150;
				FitCaption(label, style ?? new TitleStyle(), height);
			}
			Caption(_startButton, Game.Ui["ui.main_menu.text_0001"]);
			Caption(_loadButton, Game.Ui["ui.main_menu.text_0002"]);
			Caption(_musicButton, Game.Ui["ui.main_menu.text_0003"]);
			_switchButton.Text = Game.Ui["ui.main_menu.text_0004"];
		}
		Localize();
		var selection = Game.ActiveModLoadout;
		var title = GetNode<TextureRect>("Title");
		var mark = GetNode<TextureRect>("Cross");
		var originalLogo = title.Texture;
		var originalButton = _startButton.TextureNormal;
		var lettering = new[] { title, mark }.Select(part =>
			(Part: part, part.Position, part.Size, part.CustomMinimumSize, part.Visible)).ToArray();
		Game.OnLanguageChanged(this, () =>
		{
			Fonts();
			var style = selection.TitleStyle;
			_background.Texture = AssetResolver.LoadTexture(style?.Background) ?? AssetResolver.LoadTexture(Game.Config.MainMenuBackground);
			var texture = AssetResolver.LoadTexture(style?.ButtonTexture) ?? originalButton;
			if (style?.Logo != null)
			{
				themes.Restyle(title, () =>
				{
					title.Texture = originalLogo;
					foreach (var item in lettering)
					{
						item.Part.CustomMinimumSize = item.CustomMinimumSize;
						item.Part.Position = item.Position;
						item.Part.Size = item.Size;
						item.Part.Visible = item.Visible;
					}
					ApplyLogo(style);
				});
			}
			if (style?.ButtonTexture != null)
				foreach (var button in _column.GetChildren().OfType<TextureButton>())
					themes.Restyle(button, () => button.TextureNormal = texture);
			if (_layout != null) { title.Hide(); mark.Hide(); }
			if (_navigation != null) _navigation.Localize(texture);
			else if (selection.TitleMenu == null) Localize();
			else
			{
				_switchButton.Text = Game.Ui["ui.main_menu.text_0004"];
				var menuStyle = style ?? new TitleStyle();
				var height = menuStyle.HeightFor(selection.TitleMenu.Count);
				foreach (var button in _column.GetChildren().OfType<TextureButton>())
				{
					var label = button.GetNode<Label>("Label");
					FitCaption(label, menuStyle, height);
				}
			}
		});

		_background.Texture = AssetResolver.LoadTexture(Game.Config.MainMenuBackground);
		if (selection.TitleNavigation is { } navigation)
		{
			var style = selection.TitleStyle ?? new TitleStyle();
			if (AssetResolver.LoadTexture(style.Background) is { } background) _background.Texture = background;
			ApplyLogo(style);
			_column.Hide();
			MountTitle();
			_navigation = new(this, navigation, style, _switchButton,
				AssetResolver.LoadTexture(style.ButtonTexture) ?? originalButton, Activate);
		}
		else
		{
			if (selection.TitleStyle != null || selection.TitleMenu != null)
				ApplyTitle(selection.TitleStyle ?? new TitleStyle(), selection.TitleMenu);
			MountTitle();
		}
		SetProcess(_navigation != null);
		UIRoot.Instance.SetHudSuppressed(true);
		if (!Game.Audio.TrySceneMusic(SoundEvent.Menu)) Game.Audio.PlayBgm(Game.Config.MainMenuMusic);
	}

	private void IdentifyMenu()
	{
		foreach (var button in _column.GetChildren().OfType<TextureButton>())
			UIRoot.Instance.Themes.Identify(button, "ink-button", button == _startButton ? "title.start" :
				button == _loadButton ? "title.load" : button == _musicButton ? "title.music" : null);
	}

	private void FitCaption(Label label, TitleStyle style, int height)
	{
		var width = MenuSlot != null && _column.Size.X > 0 ? (int)_column.Size.X : style.ButtonWidth;
		UIRoot.Instance.Themes.Restyle(label, () => Fit(label, style.FontSize ?? Math.Min(60, height / 2), width, height));
	}

	private void MountTitle()
	{
		var ui = UIRoot.Instance;
		var title = GetNode<TextureRect>("Title");
		var mark = GetNode<TextureRect>("Cross");
		ui.Themes.Mount(this, "title");
		ui.Themes.Identify(title, "image", "title.logo");
		ui.Themes.Identify(mark, "image", "title.cross");
		ui.Themes.Identify(_switchButton, "button", "title.mods");
		IdentifyMenu();

		// Structural themes are chosen at load. A local escape restores the same menu,
		// including an author's old style and the navigation stack, without saving a preference.
		if (ui.PageTheme is not { } key || AssetResolver.Themes.Page(key, "title") is not { } spec) return;
		var view = new LayoutPage { Name = "TitleLayout" };
		AddChild(view);
		MoveChild(view, _switchButton.GetIndex());
		var logoVisible = title.Visible;
		var crossVisible = mark.Visible;
		var offsets = (_column.OffsetLeft, _column.OffsetTop, _column.OffsetRight, _column.OffsetBottom);
		var flags = (_column.SizeFlagsHorizontal, _column.SizeFlagsVertical);
		// The page owns the available width. Author widths apply again on return to the native column.
		var buttons = _column.GetChildren().OfType<TextureButton>()
			.Select(button => (Button: button, Minimum: button.CustomMinimumSize)).ToArray();
		var style = Game.ActiveModLoadout.TitleStyle ?? new TitleStyle();
		void FitColumn()
		{
			foreach (var (button, size) in buttons)
				FitCaption(button.GetNode<Label>("Label"), style, (int)size.Y);
		}
		void Restore()
		{
			if (view.IsQueuedForDeletion()) return;
			_navigation?.Suspend(true);
			view.Hide();
			_layout = null;
			title.Visible = logoVisible;
			mark.Visible = crossVisible;
			if (_column.GetParent() != this)
			{
				_column.Resized -= FitColumn;
				foreach (var (button, size) in buttons) button.CustomMinimumSize = size;
				_column.Reparent(this, false);
				MoveChild(_column, view.GetIndex());
				_column.SetAnchorsPreset(LayoutPreset.Center);
				(_column.OffsetLeft, _column.OffsetTop, _column.OffsetRight, _column.OffsetBottom) = offsets;
				(_column.SizeFlagsHorizontal, _column.SizeFlagsVertical) = flags;
				IdentifyMenu();
				FitColumn();
			}
			view.QueueFree();
			_navigation?.Suspend(false);
			if (_switchButton.Visible) _switchButton.GrabFocus();
			else _startButton.GrabFocus();
		}
		try
		{
			view.Setup(spec, new(), action =>
			{
				if (action == "native" && !_switchButton.Disabled && _layout == view) Restore();
			});
			_layout = view;
			title.Hide();
			mark.Hide();
			if (_column.Visible)
			{
				var scroll = new ScrollContainer { Name = "TitleActions", FollowFocus = true,
					HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
				view.TitleSlot!.AddChild(scroll);
				scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
				_column.Reparent(scroll, false);
				foreach (var (button, size) in buttons) button.CustomMinimumSize = new(0, size.Y);
				_column.SizeFlagsHorizontal = SizeFlags.ExpandFill;
				_column.SizeFlagsVertical = SizeFlags.ShrinkCenter;
				IdentifyMenu();
				_column.Resized += FitColumn;
				FitColumn();
			}
		}
		catch (Exception error)
		{
			Restore();
			Game.Logger.Error($"{spec.Location} 标题布局失败，使用原菜单。", error);
		}
	}

	public override void _Process(double delta) => _navigation?.Tick(delta);

	public override void _ExitTree() => _navigation?.Dispose();

	private void OnCorner()
	{
		if (_navigation != null) _navigation.Return();
		else OpenLauncher();
	}

	private void Activate(TitleRoute route)
	{
		if (_isStarting || _switchButton.Disabled || !IsVisibleInTree()) return;
		switch (route.Action)
		{
			case "start": Start(route.Story); break;
			case "load": OnLoadPressed(); break;
			case "music": OnMusicPressed(); break;
			case "mods": OpenLauncher(); break;
			case "gallery": OpenGallery(route.Images!); break;
			case "settings":
				var overlay = OpenOverlay();
				var section = GD.Load<PackedScene>("res://scenes/ui/settings/settings_section.tscn").Instantiate<SettingsSection>();
				overlay.AddChild(section);
				section.SetAnchorsAndOffsetsPreset(LayoutPreset.Center);
				section.Size = new Vector2(1920, 1080);
				section.Position = (overlay.Size - section.Size) / 2;
				break;
		}
	}

	private void ApplyTitle(TitleStyle style, IReadOnlyList<TitleMenuEntry>? entries)
	{
		if (AssetResolver.LoadTexture(style.Background) is { } background)
			_background.Texture = background;
		ApplyLogo(style);

		var column = _column;
		var count = entries?.Count ?? 3;
		var height = style.HeightFor(count);
		var origin = new Vector2(style.MenuX - 960 - style.ButtonWidth / 2f, style.MenuTop - 540);
		column.AddThemeConstantOverride("separation", style.Spacing);
		column.OffsetLeft = origin.X;
		column.OffsetTop = origin.Y;
		column.OffsetRight = origin.X + style.ButtonWidth;
		column.OffsetBottom = origin.Y + count * height + (count - 1) * style.Spacing;
		if (entries != null)
		{
			_musicButton.Visible = entries.Any(e => e.Action == "music");
			_switchButton.Visible = entries.All(e => e.Action != "mods");
			for (var i = 0; i < entries.Count; i++)
			{
				var entry = entries[i];
				var button = entry.Action switch
				{
					"start" => _startButton,
					"load" => _loadButton,
					"music" => _musicButton,
					_ => AddTitleButton(column, entry)
				};
				var label = button.GetNode<Label>("Label");
				if (button != _startButton && button != _musicButton && button != _loadButton)
					label.Theme = LocaleFonts.Snapshot("title", Game.TextLanguage, "title:ink-button", false);
				label.Text = ReadingTypography.Printable(label.GetThemeFont("font"), entry.Label);
				column.MoveChild(button, i);
			}
		}
		var texture = AssetResolver.LoadTexture(style.ButtonTexture) ?? _startButton.TextureNormal;
		foreach (var button in column.GetChildren().OfType<TextureButton>())
		{
			button.CustomMinimumSize = new Vector2(style.ButtonWidth, height);
			button.TextureNormal = texture;
			if (style.ButtonTint != null) button.SelfModulate = new Color(style.ButtonTint);
			var label = button.GetNode<Label>("Label");
			if (style.TextColor != null) label.AddThemeColorOverride("font_color", new Color(style.TextColor));
			Fit(label, style.FontSize ?? Math.Min(60, height / 2), style.ButtonWidth, height);
		}
	}

	private static void Fit(Label label, int size, int width, int height)
	{
		var font = label.GetThemeFont("font");
		var room = width * .9f;
		bool wrap = font.GetStringSize(label.Text, fontSize: size).X > room;
		if (wrap)
		{
			while (size > 16 && font.GetMultilineStringSize(label.Text, HorizontalAlignment.Center, room, size, -1,
				TextServer.LineBreakFlag.Mandatory | TextServer.LineBreakFlag.WordBound |
					TextServer.LineBreakFlag.Adaptive).Y > height * .84f) size--;
		}
		label.AutowrapMode = wrap ? TextServer.AutowrapMode.WordSmart : TextServer.AutowrapMode.Off;
		label.AddThemeFontSizeOverride("font_size", size);
		label.ClipText = true;
		if (label.GetParent() is BaseButton button) button.TooltipText = wrap ? label.Text : "";
	}

	private void ApplyLogo(TitleStyle style)
	{
		var title = GetNode<TextureRect>("Title");
		var mark = GetNode<TextureRect>("Cross");
		if (!style.ShowLogo)
		{
			title.Hide();
			mark.Hide();
			return;
		}
		if (AssetResolver.LoadTexture(style.Logo) is { } texture)
		{
			title.Texture = texture;
			mark.Hide();
			title.CustomMinimumSize = Vector2.Zero;
			title.OffsetLeft = style.LogoX - 960 - style.LogoWidth / 2f;
			title.OffsetTop = style.LogoY - 540 - style.LogoHeight / 2f;
			title.OffsetRight = title.OffsetLeft + style.LogoWidth;
			title.OffsetBottom = title.OffsetTop + style.LogoHeight;
			return;
		}

		// Keep the original two-piece lettering together, including its optical offsets.
		if (style.LogoX == 960 && style.LogoY == 252 && style.LogoWidth == 1260 && style.LogoHeight == 290) return;
		var scale = Math.Min(style.LogoWidth / 1260f, style.LogoHeight / 290f);
		var anchor = new Vector2(style.LogoX - 960, style.LogoY - 540);
		foreach (var part in new[] { title, mark })
		{
			var at = anchor + new Vector2(part.OffsetLeft + 15, part.OffsetTop + 288) * scale;
			var width = (part.OffsetRight - part.OffsetLeft) * scale;
			var height = (part.OffsetBottom - part.OffsetTop) * scale;
			part.CustomMinimumSize = Vector2.Zero;
			part.OffsetLeft = at.X;
			part.OffsetTop = at.Y;
			part.OffsetRight = at.X + width;
			part.OffsetBottom = at.Y + height;
		}
	}

	private TextureButton AddTitleButton(VBoxContainer column, TitleMenuEntry entry)
	{
		var button = new JyButton
		{
			Name = entry.Action switch { "gallery" => "GalleryButton", "settings" => "SettingsButton", _ => "ModsButton" },
			IgnoreTextureSize = true,
			StretchMode = TextureButton.StretchModeEnum.Scale
		};
		column.AddChild(button);
		button.Owner = this;
		button.UniqueNameInOwner = true;
		button.AddChild(_startButton.GetNode<Label>("Label").Duplicate());
		button.Pressed += () => Activate(new(entry.Action, entry.Action, Images: entry.Images));
		_extraButtons.Add(button);
		return button;
	}

	private ColorRect OpenOverlay()
	{
		SetButtonsDisabled(true);
		var overlay = new ColorRect { Color = new Color("0b1b1cee") };
		_overlay = overlay;
		AddChild(overlay);
		overlay.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		var back = LibraryStyle.ActionButton(_navigation?.InSubpage == true ? Game.Ui["code.titlenavigationview_0004"] : Game.Ui["title.return"], CloseOverlay, 205);
		overlay.AddChild(back);
		back.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterBottom);
		back.Position -= new Vector2(0, 60);
		back.GrabFocus();
		return overlay;
	}

	private void CloseOverlay()
	{
		if (_overlay == null) return;
		_overlay.QueueFree();
		_overlay = null;
		SetButtonsDisabled(false);
	}

	public override void _UnhandledInput(InputEvent input)
	{
		if (Visible && _overlay == null && _navigation?.Scroll(input) == true)
		{
			GetViewport().SetInputAsHandled();
			return;
		}
		if (!Visible || !input.IsActionPressed("ui_cancel")) return;
		if (_overlay != null || _navigation?.CanReturn == true)
		{
			if (_overlay != null) CloseOverlay();
			else _navigation!.Return();
			GetViewport().SetInputAsHandled();
		}
	}

	private void OpenGallery(IReadOnlyList<string> images)
	{
		var overlay = OpenOverlay();
		UIRoot.Instance.Themes.Mount(overlay, "gallery");
		var frame = new TextureRect
		{
			ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
			StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
			MouseFilter = MouseFilterEnum.Ignore
		};
		overlay.AddChild(frame);
		frame.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		frame.OffsetLeft = 238;
		frame.OffsetRight = -238;
		frame.OffsetTop = 80;
		frame.OffsetBottom = -145;
		var caption = LibraryStyle.Caption("", 28, LibraryStyle.Text);
		overlay.AddChild(caption);
		int index = 0;
		void ShowImage(int offset)
		{
			index = (index + offset + images.Count) % images.Count;
			frame.Texture = AssetResolver.LoadTexture(images[index]);
			caption.Text = Game.Ui["code.mainmenu_0003", index + 1, images.Count] + (frame.Texture == null ? Game.Ui["code.mainmenu_0004"] : "");
			caption.ResetSize();
			caption.SetAnchorsAndOffsetsPreset(LayoutPreset.CenterTop);
			caption.Position += new Vector2(0, 17);
		}
		foreach (var step in new[] { -1, 1 })
		{
			var turn = LibraryStyle.ActionButton(step == -1 ? Game.Ui["title.previous"] : Game.Ui["title.next"], () => ShowImage(step), 155);
			turn.Disabled = images.Count < 2;
			overlay.AddChild(turn);
			Game.OnLanguageChanged(turn, () => turn.Text = Game.Ui[step == -1 ? "title.previous" : "title.next"]);
			turn.SetAnchorsAndOffsetsPreset(step < 0 ? LayoutPreset.CenterLeft : LayoutPreset.CenterRight);
			turn.Position -= new Vector2(step * 40, 0);
		}
		ShowImage(0);
		Game.OnLanguageChanged(overlay, () => ShowImage(0));
	}

	internal bool OpenLauncher(string? provider = null)
	{
		if (_isStarting || _switchButton.Disabled) return false;
		var scene = GD.Load<PackedScene>("res://scenes/ui/mod_launcher/mod_launcher_panel.tscn");
		var launcher = scene.Instantiate<ModLauncher.ModLauncherPanel>();
		var owner = Game.CaptureOwner();
		SetButtonsDisabled(true);
		launcher.TreeExited += () =>
		{
			if (owner.IsAlive(this) && IsInstanceValid(_switchButton)) SetButtonsDisabled(false);
		};
		AddChild(launcher);
		if (provider != null) launcher.GetNode<ModLauncher.ModShowcasePage>("%ModShowcasePage").ShowProvider(provider);
		return true;
	}

	private void OnStartPressed() => Start(null);

	private async void Start(string? opening)
	{
		if (_isStarting)
		{
			return;
		}

		_isStarting = true;
		SetButtonsDisabled(true);

		try
		{
			Hide();
			await GameFlow.StartNewGameAsync(opening: opening);
		}
		catch (Exception exception)
		{
			Show();
			Game.Logger.Error("Starting new game failed.", exception);
			UIRoot.Instance.ShowSuggestion(Game.Ui["title.failed"]);
		}
		finally
		{
			_isStarting = false;
			SetButtonsDisabled(false);
		}
	}

	private void OnLoadPressed()
	{
		var panel = UIRoot.Instance.ShowSaveSlotSelectionPanel(SaveSlotPanelMode.Load);
		if (_navigation == null) return;
		var owner = Game.CaptureOwner();
		SetButtonsDisabled(true);
		panel.TreeExited += () =>
		{
			if (owner.IsAlive(this) && Visible) SetButtonsDisabled(false);
		};
	}

	private async void OnMusicPressed()
	{
		var owner = Game.CaptureOwner();
		if (_navigation != null) SetButtonsDisabled(true);
		else _musicButton.Disabled = true;
		try
		{
			var tracks = BuildMusicChoices();
			var options = tracks.Select(FormatMusicChoice).ToArray();
			var selectedIndex = await UIRoot.Instance.ShowMusicChoicesAsync(Game.Ui["title.music"], options);
			if (owner.IsAlive(this) && Visible && selectedIndex is int index)
			{
				Game.Audio.PlayBgm(tracks[index].Id);
			}
		}
		catch (OperationCanceledException)
		{
			// The selection was interrupted by another presentation or scene exit.
		}
		finally
		{
			if (GodotObject.IsInstanceValid(_musicButton))
			{
				if (_navigation == null) _musicButton.Disabled = false;
				else if (owner.IsAlive(this) && Visible) SetButtonsDisabled(false);
			}
		}
	}

	private static List<ResourceDefinition> BuildMusicChoices()
	{
		return Game.ContentRepository
			.GetResourcesByGroup("音乐")
			.Concat(Game.ContentRepository.GetResourcesByGroup("战斗音乐"))
			.ToList();
	}

	private static string FormatMusicChoice(ResourceDefinition resource) => resource.Id;

	private void SetButtonsDisabled(bool disabled)
	{
		if (!IsInstanceValid(_startButton)) return;
		if (_layout != null) _layout.SetTitleSuspended(disabled);
		_startButton.Disabled = disabled;
		_loadButton.Disabled = disabled;
		_musicButton.Disabled = disabled;
		_switchButton.Disabled = disabled;
		foreach (var button in _extraButtons) button.Disabled = disabled;
		_navigation?.Suspend(disabled);
	}
}
