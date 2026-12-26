using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;
using static Game.Godot.UI.ModLauncher.LibraryStyle;

namespace Game.Godot.UI.ModLauncher;

internal sealed partial class LanguageWindow : Window
{
	private static readonly string[] BuiltIn = ["zh-Hans", "zh-Hant", "en"];
	private readonly OptionButton _global = Picker("Global");
	private readonly OptionButton _game = Picker("Game");
	private readonly Label _heading = Caption("", 34, Gold);
	private readonly Label _globalLabel = Caption("", 23, Muted);
	private readonly Label _gameLabel = Caption("", 23, Muted);
	private readonly Label _effect = Body("Effect", Muted);
	private readonly Label _report = Body("Coverage", Text);
	private readonly Label _error = Body("Error", new Color("ffb494"));
	private readonly Button _reset = new() { Name = "Reset" };
	private readonly Button _apply = new() { Name = "Apply", CustomMinimumSize = new(155, 54) };
	private readonly Button _cancel = new() { Name = "Cancel", CustomMinimumSize = new(155, 54) };
	private readonly List<string> _choices = [];
	private ModContext? _target;
	private string? _draftGlobal;
	private string? _draftGame;
	private LanguageAvailability? _available;
	private GameLanguages? _runtime;
	private Game.StateOwner _owner;
	private long _revision;
	private DialogueLanguages _dialogue = new();
	private readonly List<OptionButton> _dialoguePickers = [];

	internal static void OpenRuntime(Control parent)
	{
		if (!Game.IsInitialized || Game.Session.IsRetired || parent.GetNodeOrNull<Window>("RuntimeLanguage") != null ||
			Game.ContentRepository is not InMemoryContentRepository { PrimaryLanguages: { } available }) return;
		if (UIRoot.Instance.IsBattleActive)
		{
			UIRoot.Instance.ShowSuggestion(Game.Display.Ui("language.wait"));
			return;
		}
		var saved = new LauncherSettingsStore(Game.PrimaryMod.ProjectDataRoot.LauncherSettingsPath).LoadOrEmpty().Languages;
		var languageRevision = Game.LanguageRevision;
		var window = new LanguageWindow
		{
			Name = "RuntimeLanguage", Exclusive = true, Transient = true, Visible = false,
			GuiEmbedSubwindows = parent.GetViewport().GuiEmbedSubwindows, Theme = parent.Theme,
			_runtime = available, _target = Game.PrimaryMod, _draftGlobal = saved?.Global,
			_draftGame = saved?.Games.GetValueOrDefault(Game.PrimaryMod.ModId),
			_dialogue = Game.Dialogue,
			_owner = Game.CaptureOwner(), _revision = Game.Session.DisplayRevision
		};
		var focus = parent.GetViewport().GuiGetFocusOwner();
		window.TreeExited += () =>
		{
			if (window._owner.IsAlive(parent) && focus != null && IsInstanceValid(focus) && focus.IsVisibleInTree() &&
				focus.FocusMode != Control.FocusModeEnum.None && focus is not BaseButton { Disabled: true })
				focus.GrabFocus();
		};
		parent.AddChild(window);
		window._commit = (_, _, selection) =>
		{
			try { return !UIRoot.Instance.IsBattleActive && Game.ApplyLanguage(window._owner, window._revision,
				selection, window._dialogue, languageRevision); }
			catch (Exception error) { Game.Logger.Error("应用语言失败。", error); return false; }
		};
		window.Build();
		window.Refresh();
		ReadingWindowLayout.Open(window, new(1000, window._dialoguePickers.Count == 0 ? 620 : 750));
		window._game.GrabFocus();
	}

	public override void _Process(double delta)
	{
		if (_runtime != null && !_closed && !_owner.IsCurrent) Finish();
	}
	private LauncherText _text = new(null);
	private bool _loading, _failed, _closed;
	private string? _failureDetail;
	private Func<string?, string?, string?, bool> _commit = null!;

	private static OptionButton Picker(string name) =>
		new() { Name = name, FitToLongestItem = false, CustomMinimumSize = new(0, 56) };

	private static Label Body(string name, Color color)
	{
		var label = Caption("", 22, color);
		label.Name = name;
		label.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		return label;
	}

	internal async void Open(ModContext? game, ModLoadout? loadout, LauncherLanguages? saved,
		Func<string?, string?, string?, bool> commit)
	{
		_target = game;
		_commit = commit;
		_draftGlobal = saved?.Global;
		_draftGame = game == null ? null : saved?.Games.GetValueOrDefault(game.ModId);
		_loading = loadout != null;
		_failed = game != null && loadout == null;
		_failureDetail = null;
		Build();
		Refresh();
		ReadingWindowLayout.Open(this, new(1000, 770));
		_global.GrabFocus();
		if (loadout == null) return;
		try
		{
			var inputs = GameRuntimeBootstrap.ContentInputs(loadout);
			var availability = await Task.Run(() => LanguageAvailability.Inspect(inputs));
			if (!Alive()) return;
			_available = availability;
		}
		catch (Exception e)
		{
			if (!Alive()) return;
			_failed = true;
			_failureDetail = e.Message;
			GD.PushWarning(e.Message);
		}
		_loading = false;
		RefreshGame();
	}

	private bool Alive() => !_closed && IsInstanceValid(this) && IsInsideTree() && !IsQueuedForDeletion();

	private void AddDialoguePickers(VBoxContainer stack, GameLanguages languages)
	{
		var repository = (InMemoryContentRepository)Game.ContentRepository;
		var subtitles = languages.Choices.Concat(repository.LanguagePacks.SelectMany(p => p.Entries.Values)
				.Where(e => !e.Stale).Select(e => e.Language))
			.Concat(repository.ReadingTexts.Entries.Values.SelectMany(t => t.Lines.Keys).Distinct()
				.Select(LanguageTag.TryNormalize).OfType<string>()).Distinct().Order(StringComparer.Ordinal).ToList();
		var voices = AssetResolver.Media.VoiceLanguages.ToList();
		var row = new HBoxContainer();
		row.AddThemeConstantOverride("separation", 16);
		void Add(string name, string title, List<string> tags, string? saved, Action<string?> update)
		{
			var column = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			row.AddChild(column);
			column.AddChild(Caption(title, 23, Muted));
			var picker = Picker(name);
			_dialoguePickers.Add(picker);
			column.AddChild(picker);
			ButtonStyle(picker, false, 23);
			picker.GetPopup().AddThemeFontSizeOverride("font_size", 23);
			picker.AddItem(Game.Display.Ui("language.follow_text"));
			if (saved != null && !tags.Contains(saved)) tags.Add(saved);
			foreach (var tag in tags)
				picker.AddItem(tag switch
				{
					DialogueLanguages.Original => Game.Display.Ui("language.original_voice"),
					DialogueLanguages.Muted => Game.Display.Ui("language.no_voice"),
					_ => LauncherText.Name(tag)
				});
			picker.Select(saved == null ? 0 : tags.IndexOf(saved) + 1);
			picker.ItemSelected += i => update(i == 0 ? null : tags[(int)i - 1]);
		}
		if (subtitles.Count > 1 || _dialogue.Subtitles != null)
			Add("Subtitles", Game.Display.Ui("language.subtitles"), subtitles, _dialogue.Subtitles, s => _dialogue = _dialogue with { Subtitles = s });
		if (repository.Sounds.VoiceKeys.Count != 0 || _dialogue.Voice != null)
			Add("Voice", Game.Display.Ui("language.voice"), [DialogueLanguages.Original, DialogueLanguages.Muted, .. voices],
				_dialogue.Voice, s => _dialogue = _dialogue with { Voice = s });
		if (_dialoguePickers.Count > 0) stack.AddChild(row);
		else row.Free();
	}

	private void Build()
	{
		AutoTranslateMode = AutoTranslateModeEnum.Disabled;
		CloseRequested += Finish;
		var paper = new PanelContainer { Name = "Paper" };
		paper.AddThemeStyleboxOverride("panel", Box(Ink, 30, Rule));
		AddChild(paper);
		var themes = GetParent() switch
		{
			ModLauncherPanel launcher => launcher.Themes,
			UIRoot ui => ui.Themes,
			_ => null
		};
		themes?.Mount(paper, "language");
		paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 13);
		paper.AddChild(stack);
		Heading(_heading);
		stack.AddChild(_heading);
		stack.AddChild(_effect);
		stack.AddChild(new HSeparator());
		_gameLabel.ClipText = true;
		stack.AddChild(_globalLabel);
		stack.AddChild(_global);
		stack.AddChild(_gameLabel);
		stack.AddChild(_game);
		if (_runtime != null) AddDialoguePickers(stack, _runtime);
		foreach (var picker in new[] { _global, _game })
		{
			ButtonStyle(picker, false, 25);
			picker.GetPopup().AddThemeFontSizeOverride("font_size", 23);
		}
		_global.ItemSelected += index =>
		{
			_draftGlobal = index == 0 ? null : BuiltIn[(int)index - 1];
			Refresh();
		};
		_game.ItemSelected += index =>
		{
			_draftGame = index == 0 ? null : _choices[(int)index - 1];
			RefreshReport();
		};
		var scroll = new ScrollContainer
		{
			SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			FocusMode = Control.FocusModeEnum.All
		};
		stack.AddChild(scroll);
		scroll.AddChild(_report);
		_error.Hide();
		stack.AddChild(_error);
		var actions = new HBoxContainer();
		actions.AddThemeConstantOverride("separation", 16);
		stack.AddChild(actions);
		actions.AddChild(_reset);
		actions.AddChild(new Control { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill });
		actions.AddChild(_cancel);
		actions.AddChild(_apply);
		ButtonStyle(_reset);
		ButtonStyle(_cancel);
		ButtonStyle(_apply, true);
		_reset.Pressed += () =>
		{
			if (_runtime == null) _draftGlobal = null;
			_draftGame = null;
			_dialogue = new();
			foreach (var picker in _dialoguePickers) picker.Select(0);
			Refresh();
		};
		_cancel.Pressed += Finish;
		_apply.Pressed += () =>
		{
			if (!Alive()) return;
			if (_commit(_target?.ModId, _draftGlobal, _draftGame)) Finish();
			else
			{
				_error.Text = _text.Get("language.save_error");
				_error.Show();
			}
		};
	}

	private void Refresh()
	{
		_text = new LauncherText(_runtime == null ? _draftGlobal : Game.Ui.Language);
		Theme = _runtime == null ? JianghuTheme.Create(Presentation.Reading.VisualArea.Launcher, locale: _text.Language) : LocaleFonts.Live;
		_global.GetPopup().Theme = _game.GetPopup().Theme = Theme;
		foreach (var picker in _dialoguePickers) picker.GetPopup().Theme = Theme;
		Title = _heading.Text = _text.Get("language.title");
		_global.Visible = _globalLabel.Visible = _runtime == null;
		_effect.Text = _runtime == null ? _text.Get("language.effect") : Game.Display.Ui("language.effect");
		_globalLabel.Text = _text.Get("language.global");
		_global.Clear();
		_global.AddItem(_text.Get("language.legacy"));
		foreach (var tag in BuiltIn) _global.AddItem(LauncherText.Name(tag));
		_global.Select(_draftGlobal == null ? 0 : Array.IndexOf(BuiltIn, _draftGlobal) + 1);
		_reset.Text = _text.Get("language.reset");
		_cancel.Text = _text.Get("language.cancel");
		_apply.Text = _text.Get("language.apply");
		if (_error.Visible) _error.Text = _text.Get("language.save_error");
		RefreshGame();
	}

	private void RefreshGame()
	{
		_game.Visible = _gameLabel.Visible = _target != null;
		_gameLabel.Text = _text.Get("language.game", _target == null ? "" : _text.Listing(_target).Name);
		_gameLabel.TooltipText = _gameLabel.Text;
		_choices.Clear();
		if (_runtime == null) _choices.AddRange(BuiltIn);
		else _choices.AddRange(_runtime.Choices);
		foreach (var tag in _available?.Languages ?? [])
			if (!BuiltIn.Contains(tag)) _choices.Add(tag);
		if (_draftGame != null && !_choices.Contains(_draftGame)) _choices.Add(_draftGame);
		_game.Clear();
		_game.AddItem(_text.Get("language.inherit"));
		foreach (var tag in _choices) _game.AddItem(LauncherText.Name(tag));
		_game.Select(_draftGame == null ? 0 : _choices.IndexOf(_draftGame) + 1);
		_game.Disabled = _loading;
		RefreshReport();
	}

	private void RefreshReport()
	{
		var request = _draftGame ?? _draftGlobal;
		if (_runtime != null)
		{
			var actual = _runtime.Resolve(request) ?? TranslationServer.GetLocale();
			_report.Text = Game.Display.Ui("language.target", LauncherText.Name(actual),
				string.Join("、", _runtime.Choices.Select(LauncherText.Name)));
			if (_dialoguePickers.Count > 0) _report.Text += "\n" + Game.Display.Ui("language.dialogue");
			return;
		}
		if (_target == null || _loading || _failed || _available == null)
		{
			_report.Text = _text.Get(_target == null ? "language.offline" : _loading ? "language.wait" : "language.error");
			if (_failed && _failureDetail != null) _report.Text += "\n" + _failureDetail;
			return;
		}
		var tag = _available.Primary.Resolve(request) ?? LanguageTag.TryNormalize(TranslationServer.GetLocale());
		var lines = new List<string>();
		if (tag != null)
			lines.Add($"{_text.Listing(_target).Name} → {LauncherText.Name(tag)}");
		if (request != null && tag != request) lines.Add(_text.Get("language.retained"));
		var totals = tag == null ? [] : _available.For(tag).ToArray();
		if (tag != null && totals.Length > 0)
		{
			lines.Add(_text.Get("language.total", LauncherText.Name(tag), totals.Sum(c => c.Total)));
			lines.Add(_text.Get("language.counts", totals.Sum(c => c.Exact), totals.Sum(c => c.Parent), totals.Sum(c => c.Missing)));
		}
		else lines.Add(_text.Get("language.direct"));

		if (_available.StaleCount > 0) lines.Add(_text.Get("language.stale", _available.StaleCount));
		if (_available.InlineLanguages.Count > 0)
			lines.Add(_text.Get("language.inline", string.Join(", ", _available.InlineLanguages)));
		foreach (var c in totals)
			lines.Add(_text.Get("language.line", c.Target, c.Exact + c.Parent, c.Total, LauncherText.Name(c.DefaultLanguage)));
		if (totals.Length > 0) lines.Add(_text.Get("language.note"));
		_report.Text = string.Join("\n", lines);
	}

	public override void _UnhandledInput(InputEvent e)
	{
		if (e.IsActionPressed("ui_cancel"))
		{
			SetInputAsHandled();
			Finish();
		}
	}

	private void Finish()
	{
		if (_closed) return;
		_closed = true;
		Hide();
		QueueFree();
	}
}
