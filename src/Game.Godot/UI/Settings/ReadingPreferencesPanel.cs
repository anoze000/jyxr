using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// A modal, page-owned draft. Preview samples never invoke story bindings, time or audio.
internal sealed partial class ReadingPreferencesPanel : Window
{
	private Control _page = null!;
	private Control? _focus;
	private Game.StateOwner _owner;
	private ReadingPreferences _draft = null!;
	private readonly List<Action> _update = [];
	private readonly List<Action> _preview = [];
	private readonly Button _apply = new() { Name = "Apply", Text = Game.Ui["code.readingpreferencespanel_0001"] };
	private readonly Label _notice = new();
	private bool _done;
	private DialogueRhythm? _trial;
	private RichTextLabel? _trialText;

	internal static Button Entry(Control page, Action? before = null)
	{
		var entry = new Button { Name = "ReadingSettings", Text = Game.Ui["code.readingpreferencespanel_0002"], FocusMode = Control.FocusModeEnum.None };
		entry.Theme = JianghuTheme.ReadingTool();
		entry.Shortcut = new Shortcut { Events = [new InputEventKey { Keycode = Key.F6 }] };
		entry.AddThemeFontSizeOverride("font_size", 25);
		page.AddChild(entry);
		entry.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
		entry.OffsetLeft = -210;
		entry.OffsetRight = -26;
		entry.OffsetTop = 16;
		entry.OffsetBottom = 68;
		entry.Pressed += () =>
		{
			if (!page.IsVisibleInTree() || IsOpen(page) || ReadingHistoryWindow.IsOpen(page)) return;
			before?.Invoke();
			Open(page);
		};
		return entry;
	}

	internal static bool IsOpen(Control page) => page.GetNodeOrNull<ReadingPreferencesPanel>("ReadingPreferences")?.Visible == true;

	internal static void Open(Control page)
	{
		if (IsOpen(page)) return;
		var window = new ReadingPreferencesPanel
		{
			Name = "ReadingPreferences", Title = Game.Ui["code.readingpreferencespanel_0003"], Exclusive = true, Transient = true, Visible = false,
			_page = page, _owner = Game.CaptureOwner(), _focus = page.GetViewport().GuiGetFocusOwner(),
			_draft = Game.UserSettings.Reading, Theme = page.Theme ?? LocaleFonts.Live
		};
		page.AddChild(window);
		ReadingWindowLayout.Open(window, new(1160, 760));
		window._apply.GrabFocus();
	}

	public override void _Ready()
	{
		CloseRequested += Cancel;
		_page.VisibilityChanged += Visibility;
		var paper = new PanelContainer { Theme = JianghuTheme.Create(VisualArea.Dialogue, _draft, Game.TextLanguage) };
		AddChild(paper);
		UIRoot.Instance.Themes.Mount(paper, "reading");
		paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 15);
		paper.AddChild(stack);
		LabelOf(stack, Game.Ui["reading.title"], 26);
		var scroll = new ScrollContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill, FollowFocus = true };
		stack.AddChild(scroll);
		var columns = new HBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		columns.AddThemeConstantOverride("separation", 32);
		scroll.AddChild(columns);
		var form = new VBoxContainer();
		form.AddThemeConstantOverride("separation", 10);
		columns.AddChild(form);
		var samples = new VBoxContainer { SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		columns.AddChild(samples);
		BuildForm(form);
		Sample(samples, Game.Ui["reading.body"], ReadingLayout.Body, 34);
		Sample(samples, Game.Ui["reading.option"], ReadingLayout.Label, 32);
		Sample(samples, Game.Ui["reading.hint"], ReadingLayout.Hint, 20);
		MotionControls(form);
		var footer = new HBoxContainer();
		footer.AddThemeConstantOverride("separation", 18);
		stack.AddChild(footer);
		_notice.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_notice.ClipText = true;
		_notice.AddThemeFontSizeOverride("font_size", 19);
		_notice.AddThemeColorOverride("font_color", new Color("eed299"));
		footer.AddChild(_notice);
		var reset = new Button { Name = "Reset", Text = Game.Ui["code.readingpreferencespanel_0011"] };
		var cancel = new Button { Name = "Cancel", Text = Game.Ui["code.readingpreferencespanel_0012"] };
		foreach (var button in new[] { reset, cancel, _apply })
		{
			button.CustomMinimumSize = new(128, 48);
			button.AddThemeFontSizeOverride("font_size", 22);
			footer.AddChild(button);
		}
		reset.Pressed += () => { _draft = ReadingPreferences.Default; Refresh(); };
		cancel.Pressed += Cancel;
		_apply.Pressed += Save;
		Refresh();
	}

	private static void LabelOf(Control parent, string text, int size)
	{
		var label = new Label { Text = text };
		label.AddThemeFontSizeOverride("font_size", size);
		label.AddThemeColorOverride("font_color", new Color("f1d9a6"));
		parent.AddChild(label);
	}

	private void Sample(Control parent, string title, ReadingLayout layout, int size)
	{
		LabelOf(parent, Game.Ui["reading.preview", title], 20);
		var sample = new RichTextLabel
		{
			Name = layout + "Preview", CustomMinimumSize = new Vector2(380, 130),
			SizeFlagsVertical = Control.SizeFlags.ExpandFill
		};
		parent.AddChild(sample);
		sample.AddThemeFontSizeOverride("normal_font_size", size);
		sample.AddThemeColorOverride("default_color", Colors.White);
		var typography = new ReadingTypography(sample);
		var line = layout switch
		{
			ReadingLayout.Body => new ReadingLine(layout,
				[new(Game.Ui["sample.rain"], Motion: GlyphMotion.Fade), new(Game.Ui["sample.lights"], Motion: GlyphMotion.Sway),
				 new(Game.Ui["sample.cross"], ReadingStyle.Emphasis, Motion: GlyphMotion.Whisper)], Game.Ui.Language),
			ReadingLayout.Label => new ReadingLine(layout,
				[new(Game.Ui["sample.wait"], Motion: GlyphMotion.Tremble), new(Game.Ui["sample.fare"])], Game.Ui.Language),
			_ => new ReadingLine(layout, [new(Game.Ui["sample.hint"], Motion: GlyphMotion.Whisper)], Game.Ui.Language)
		};
		_preview.Add(() =>
		{
			typography.Apply(layout, _draft);
			DialogueRhythm? clock = null;
			if (layout == ReadingLayout.Body)
			{
				var positions = new ReadingPositions(line);
				_trial = clock = new DialogueRhythm(positions, _draft.Motion.Punctuation);
				_trialText = sample;
				clock.Begin(0, positions.Length, _draft.CharactersPerSecond ?? Game.ContentRepository.Timing.DialogueCps,
					Game.Settings.DialogueTypewriterEnabled && _draft.Motion.Typewriter);
			}
			ReadingTextView.Paint(sample, line, motion: _draft.Motion, rhythm: clock);
			if (clock != null) sample.VisibleCharacters = clock.Visible;
		});
	}

	public override void _Process(double delta)
	{
		if (_done || !Visible || _trial == null || _trialText == null) return;
		_trial.Advance(delta);
		if (_trialText.VisibleCharacters != _trial.Visible) _trialText.VisibleCharacters = _trial.Visible;
	}

	private void MotionControls(Control form)
	{
		LabelOf(form, Game.Ui["reading.motion"], 21);
		var grid = new GridContainer { Columns = 3 };
		form.AddChild(grid);
		void Toggle(string id, string name, Func<ReadingMotion, bool> read, Func<ReadingMotion, bool, ReadingMotion> write)
		{
			var button = new CheckBox { Name = id, Text = name, CustomMinimumSize = new Vector2(136, 42) };
			button.AddThemeFontSizeOverride("font_size", 19);
			button.AddThemeColorOverride("font_color", new Color("f1d9a6"));
			grid.AddChild(button);
			_update.Add(() => button.SetPressedNoSignal(read(_draft.Motion)));
			button.Toggled += enabled =>
			{
				_draft = _draft with { Motion = write(_draft.Motion, enabled) };
				Refresh();
			};
		}
		Toggle("Typewriter", Game.Ui["reading.type"], m => m.Typewriter, (m,b) => m with { Typewriter = b });
		Toggle("Punctuation", Game.Ui["reading.pause"], m => m.Punctuation, (m,b) => m with { Punctuation = b });
		Toggle("Fade", Game.Ui["reading.fade"], m => m.Fade, (m,b) => m with { Fade = b });
		Toggle("Tremble", Game.Ui["reading.shake"], m => m.Tremble, (m,b) => m with { Tremble = b });
		Toggle("Sway", Game.Ui["reading.sway"], m => m.Sway, (m,b) => m with { Sway = b });
		Toggle("Whisper", Game.Ui["reading.whisper"], m => m.Whisper, (m,b) => m with { Whisper = b });
		Toggle("Reduced", Game.Ui["reading.reduced"], m => m.Reduced, (m,b) => m with { Reduced = b });
		var replay = new Button { Name = "Replay", Text = Game.Ui["code.readingpreferencespanel_0027"] };
		replay.AddThemeFontSizeOverride("font_size", 19);
		replay.Pressed += Refresh;
		grid.AddChild(replay);
		if (!Game.Settings.DialogueTypewriterEnabled) LabelOf(form, Game.Ui["reading.off"], 18);
	}

	private void BuildForm(Control form)
	{
		var grid = new GridContainer { Columns = 3 };
		grid.AddThemeConstantOverride("h_separation", 14);
		grid.AddThemeConstantOverride("v_separation", 10);
		form.AddChild(grid);
		foreach (var heading in new[] { Game.Ui["reading.layout"], Game.Ui["reading.size"], Game.Ui["reading.space"] }) LabelOf(grid, heading, 21);
		void Field(string id, string[] items, Func<int> read, Action<int> write)
		{
			var select = new OptionButton { Name = id, CustomMinimumSize = new(166, 42), FitToLongestItem = false };
			select.AddThemeFontSizeOverride("font_size", 20);
			select.GetPopup().AddThemeFontSizeOverride("font_size", 20);
			foreach (var item in items) select.AddItem(item);
			grid.AddChild(select);
			select.ItemSelected += i => { write((int)i); Refresh(); };
			_update.Add(() => select.Select(read()));
		}
		void Number(string id, int[] choices, Func<int?> read, Action<int?> write, string suffix = "")
		{
			int[] values = read() is int current ? choices.Append(current).Distinct().Order().ToArray() : choices;
			Field(id, [Game.Ui["reading.follow"], .. values.Select(v => v + suffix)],
				() => read() is int n ? Array.IndexOf(values, n) + 1 : 0, i => write(i == 0 ? null : values[i-1]));
		}
		void Metrics(ReadingLayout layout, string name, Action<ReadingMetrics> write)
		{
			LabelOf(grid, name, 21);
			ReadingMetrics Get() => _draft.Metrics(layout);
			Number(layout + "Size", [16,20,24,28,32,36,40,44,48,52,56,60,64],
				() => Get().Size, n => write(Get() with { Size = n }));
			Number(layout + "Gap", [0,2,4,6,8,10,12,16,20,24],
				() => Get().Gap, n => write(Get() with { Gap = n }));
		}
		Metrics(ReadingLayout.Body, Game.Ui["reading.body"], v => _draft = _draft with { Body = v });
		Metrics(ReadingLayout.Label, Game.Ui["reading.option"], v => _draft = _draft with { Option = v });
		Metrics(ReadingLayout.Hint, Game.Ui["reading.hint"], v => _draft = _draft with { Hint = v });
		void Row(string name, string a, string b)
		{
			LabelOf(grid, name, 20);
			LabelOf(grid, a, 19);
			LabelOf(grid, b, 19);
		}
		Row(Game.Ui["reading.display"], Game.Ui["reading.palette"], Game.Ui["reading.speed"]);
		LabelOf(grid, "", 18);
		Field("Palette", [Game.Ui["reading.original"],Game.Ui["reading.night"],Game.Ui["reading.contrast"]], () => (int)_draft.Palette, i => _draft = _draft with { Palette = (ReadingPalette)i });
		Number("Speed", [1,5,10,15,20,30,40,60,90,120], () => _draft.CharactersPerSecond,
			n => _draft = _draft with { CharactersPerSecond = n }, Game.Ui["reading.cps"]);
		Row(Game.Ui["reading.hover"], Game.Ui["reading.mode"], Game.Ui["reading.delay"]);
		LabelOf(grid, "", 18);
		Field("Hover", [Game.Ui["reading.follow"],Game.Ui["reading.now"],Game.Ui["reading.later"],Game.Ui["reading.manual"]], () => (int)_draft.Hover, i => _draft = _draft with { Hover = (HoverTiming)i });
		int[] delays = new[] { 50,100,200,300,500,750,1000,1500,2000,3000,_draft.DelayMs }.Distinct().Order().ToArray();
		Field("Delay", delays.Select(d => d + Game.Ui["reading.ms"]).ToArray(), () => Array.IndexOf(delays, _draft.DelayMs),
			i => _draft = _draft with { DelayMs = delays[i] });
		var delay = grid.GetNode<OptionButton>("Delay");
		_update.Add(() => delay.Disabled = _draft.Hover != HoverTiming.Delayed);
		Row(Game.Ui["reading.keys"], Game.Ui["reading.pin"], Game.Ui["reading.continuous"]);
		LabelOf(grid, "", 18);
		var keys = (from prefix in new[] { "", "Shift+" } from ch in "ABCDEFGHIJKLMNOPQRSTUVWXYZ" select prefix + ch).ToArray();
		Field("Pin", keys, () => Array.IndexOf(keys, _draft.Pin), i => _draft = _draft with { Pin = keys[i] });
		Field("Continuous", keys, () => Array.IndexOf(keys, _draft.Continuous), i => _draft = _draft with { Continuous = keys[i] });
		LabelOf(grid, Game.Ui["reading.check"], 20);
		Field("Detail", [Game.Ui["reading.hidden"],Game.Ui["reading.name"],Game.Ui["reading.band"],Game.Ui["reading.exact"]], () => (int)_draft.Detail, i => _draft = _draft with { Detail = (CheckDisclosure)i });
		LabelOf(grid, Game.Ui["reading.max"], 18);
		LabelOf(grid, Game.Ui["reading.font"], 20);
		Field("ReadableFont", [Game.Ui["reading.follow"],Game.Ui["reading.readable"]],
			() => _draft.ReadableFont ? 1 : 0, i => _draft = _draft with { ReadableFont = i == 1 });
	}

	private void Refresh()
	{
		foreach (var update in _update) update();
		foreach (var draw in _preview) draw();
		_apply.Disabled = !_draft.KeysValid;
		_notice.Text = _apply.Disabled ? Game.Ui["code.readingpreferencespanel_0060"] : Game.Ui["code.readingpreferencespanel_0061"];
	}

	public override void _Input(InputEvent input)
	{
		if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
		{
			SetInputAsHandled();
			Cancel();
		}
	}

	private void Save()
	{
		if (_done || !_draft.KeysValid || !_owner.IsAlive(_page) || !_page.IsVisibleInTree()) return;
		Game.UserSettings.SetReading(_draft);
		Cancel();
	}

	private void Visibility() { if (!_page.IsVisibleInTree()) Cancel(); }
	public override void _ExitTree() => _page.VisibilityChanged -= Visibility;

	private void Cancel()
	{
		if (_done) return;
		_done = true;
		Hide();
		QueueFree();
		if (IsInstanceValid(_focus) && _focus.IsVisibleInTree() && _owner.IsAlive(_page)) _focus.GrabFocus();
	}
}
