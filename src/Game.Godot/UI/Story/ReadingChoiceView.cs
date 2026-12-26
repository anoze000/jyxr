using Game.Application;
using Game.Core.Definitions;
using Game.Core.Story;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI.Story;

// The surrounding story panel owns cancellation, style and the lifetime of the request.
internal sealed class ReadingChoiceView : IDisposable
{
	private readonly StoryChoicePanel _panel;
	private readonly VBoxContainer _list;
	private readonly ScrollContainer _scroll;
	private readonly PackedScene _skin;
	private readonly ReadingInspectorView _inspector;
	private readonly IStoryOptionPage _page;
	private readonly StoryOptionCursor _cursor = new();
	private readonly Dictionary<int, StoryChoiceButton> _buttons = [];
	private readonly Action<int> _accept;
	private readonly Action<Exception> _fail;
	private bool _closed, _inactive;
	private double _remaining;
	private Key? _pressed;
	private int? _mouse;
	private long _gesture;
	private Button? _detail;
	private readonly Button _readingSettings;
	internal bool Inspecting => _inspector.Reading;
	private long _skinRevision = UIRoot.Instance.Themes.Revision;
	private ReadingPreferences _preferences = Game.UserSettings.Reading;
	private string _locale = Game.TextLanguage;

	internal ReadingChoiceView(StoryChoicePanel panel, VBoxContainer list, PackedScene skin, IStoryOptionPage page,
		Action<int> accept, Action<Exception> fail)
	{
		_panel = panel;
		_list = list;
		_scroll = (ScrollContainer)list.GetParent();
		_skin = skin;
		_page = page;
		_accept = accept;
		_fail = fail;
		_scroll.ScrollVertical = 0;
		_inspector = ReadingInspectorView.Attach(panel, () => !_closed && page.IsCurrent);
		_inspector.CancelPressOnInspect(Cancel);
		_readingSettings = ReadingPreferencesPanel.Entry(panel, Cancel);
		panel.GetWindow().FocusExited += Lost;
		panel.GetWindow().FocusEntered += Regained;
	}

	internal void Cancel()
	{
		_gesture++;
		_pressed = null;
		_mouse = null;
		_cursor.CancelPress();
	}

	private void Lost() { _inactive = true; Cancel(); }
	private void Regained() => _inactive = false;

	public void Dispose()
	{
		if (_closed) return;
		_closed = true;
		Cancel();
		_readingSettings.Hide();
		_readingSettings.QueueFree();
		_detail?.Hide();
		_detail?.QueueFree();
		_panel.GetWindow().FocusExited -= Lost;
		_panel.GetWindow().FocusEntered -= Regained;
		if (_inspector.IsInsideTree()) _inspector.Detach();
	}

	internal void Tick(double delta)
	{
		if (ReadingPreferencesPanel.IsOpen(_panel)) return;
		if ((_remaining -= delta) > 0) return;
		_remaining = 0.1;
		Refresh();
	}

	// A key or click delivered against the previous layout must be repeated after a change.
	private bool Refresh()
	{
		if (_closed || !_page.IsCurrent || _cursor.Submitted) return false;
		try
		{
			bool changed = _cursor.Refresh(_page.Refresh());
			if (_preferences != Game.UserSettings.Reading || _locale != Game.TextLanguage ||
				_skinRevision != UIRoot.Instance.Themes.Revision)
			{
				_locale = Game.TextLanguage;
				_preferences = Game.UserSettings.Reading;
				_skinRevision = UIRoot.Instance.Themes.Revision;
				_readingSettings.Text = Game.Ui["code.readingpreferencespanel_0002"];
			}
			else if (!changed) return true;
			Cancel();
			foreach (var button in _buttons.Values)
			{
				_inspector.Remove(button);
				_inspector.Remove(button.GetNode<RichTextLabel>("Caption"));
				button.Hide();
				button.QueueFree();
			}
			_buttons.Clear();
			int number = 0;
			foreach (var row in _cursor.Rows)
				Add(row, row.Enabled && !row.Cancel && number < 9 ? ++number : null);
			UpdateDetail();
			Focus();
		}
		catch (Exception error)
		{
			Cancel();
			_fail(error);
		}
		return false;
	}

	private void UpdateDetail()
	{
		if (_page is not IStoryCheckDetail preference || !_cursor.Rows.Any(r => r.AdjustableCheck))
		{
			_detail?.Hide();
			return;
		}
		if (_detail == null)
		{
			_detail = new Button { Name = "CheckDetail", FocusMode = Control.FocusModeEnum.None };
			_panel.AddChild(_detail);
			_detail.SetAnchorsPreset(Control.LayoutPreset.CenterBottom);
			_detail.Position = _panel.Size * new Vector2(0.5f, 1) - new Vector2(165, 125);
			_detail.CustomMinimumSize = new(330, 56);
			_detail.Pressed += () =>
			{
				if (_closed || !_page.IsCurrent || _inspector.State.Continuous) return;
				Cancel();
				Game.UserSettings.SetReading(Game.UserSettings.Reading with
				{
					Detail = (CheckDisclosure)(((int)preference.Detail + 1) % 4)
				});
				Refresh();
				UpdateDetail();
			};
		}
		var level = preference.Detail switch
		{
			CheckDisclosure.Name => Game.Ui["reading.name"], CheckDisclosure.Band => Game.Ui["reading.band"],
			CheckDisclosure.Exact => Game.Ui["reading.exact"], _ => Game.Ui["reading.hidden"]
		};
		_detail.Text = Game.Ui["choice.limit", level];
		_detail.Show();
	}

	private void Add(StoryOptionRow row, int? number)
	{
		int index = row.Index;
		var button = _skin.Instantiate<StoryChoiceButton>();
		button.SetMeta("story_index", index);
		button.Disabled = !row.Enabled;
		button.FocusMode = row.Enabled ? Control.FocusModeEnum.All : Control.FocusModeEnum.None;
		_list.AddChild(button);
		_buttons.Add(index, button);
		var original = button.GetNode<RichTextLabel>("%ChoiceLabel");
		original.Hide();
		var caption = new RichTextLabel
		{
			Name = "Caption", Position = original.Position, Size = original.Size,
			HorizontalAlignment = original.HorizontalAlignment, VerticalAlignment = VerticalAlignment.Center,
			ScrollActive = false, MouseFilter = Control.MouseFilterEnum.Ignore,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		button.AddChild(caption);
		caption.Theme = JianghuTheme.Reading(VisualArea.Dialogue, _preferences, _locale, "option", button.FontTarget);
		caption.AddThemeFontSizeOverride("normal_font_size", original.GetThemeFontSize("normal_font_size"));
		caption.AddThemeConstantOverride("outline_size", 4);
		caption.AddThemeColorOverride("font_outline_color", Colors.Black);
		new ReadingTypography(caption, "option", button.FontTarget).Apply(ReadingLayout.Label, _preferences);
		UIRoot.Instance.Themes.Identify(button, "ink-button", button.FontTarget);
		var line = row.Label != null ? ReadingTextView.Render(caption, row.Label, ReadingLayout.Label)
			: new ReadingLine(ReadingLayout.Label, [new(row.Text)], "");
		if (Game.Session.History.Enabled && _page is IStoryReadingCapture capture)
		{
			var preview = row.Summary ?? (row.Revision > 0 ? row.Help : null);
			capture.Presented(index, row.Revision, line.PlainText, preview == null ? null :
				ReadingTextView.Render(caption, preview, ReadingLayout.Hint).PlainText);
		}
		var prefix = number != null ? $"[{number}]  " : !row.Enabled ? Game.Ui["choice.locked"] : "";
		if (prefix.Length != 0)
			line = line with { Runs = [new(prefix, ReadingStyle.Emphasis), .. line.Runs] };
		if (row.Summary is { } summary)
		{
			var detail = ReadingTextView.Render(caption, summary, ReadingLayout.Hint);
			line = line with { Runs = [.. line.Runs, new("\n"), .. detail.Runs] };
		}
		line = ReadingTextView.Paint(caption, line, row.Enabled);
		if (!row.Enabled) caption.Modulate = new Color("ababab");
		int height = Math.Max((int)caption.Size.Y, caption.GetContentHeight() + 8);
		button.SizeCaption(caption, height, button.CustomMinimumSize, 20);
		button.FocusEntered += () =>
		{
			if (_buttons.GetValueOrDefault(index) == button) _cursor.FocusOn(index);
		};
		StoryOptionRow? Current() => _page.IsCurrent ? _cursor.Rows.FirstOrDefault(r => r.Index == index) : null;
		if (line.Runs.Any(run => run.Inspection != null))
			_inspector.BindText(caption, line, () => Current()?.Label as IInspectableText);
		if (row.Hint is not { } hint) return;
		var term = new ReadingTerm(hint.Text.Split(':')[0], "option", hint.Text);
		var target = new InspectionTarget(term, index, row.Text,
			new(hint.Trigger == ButtonHintTrigger.Click ? null : hint.DelayMs, hint.Panel),
			() => Current()?.Help is { } help ? ReadingTextView.Render(caption, help, ReadingLayout.Hint) : null);
		_inspector.BindControl(button, target, !row.Enabled && hint.Trigger != ButtonHintTrigger.Hover,
			() => Current()?.Help as IInspectableText);
	}

	internal (int Index, int Scroll) Position => (_cursor.Focus, _scroll.ScrollVertical);

	internal void Restore(int index, int scroll)
	{
		if (index < 0) return;
		_cursor.FocusOn(index);
		_scroll.ScrollVertical = scroll;
		Focus();
	}

	internal void Focus()
	{
		if (!_panel.IsVisibleInTree() || !_buttons.TryGetValue(_cursor.Focus, out var button)) return;
		button.GrabFocus();
		foreach (var (index, other) in _buttons)
			other.SelfModulate = index == _cursor.Focus ? new Color("ffde96") : Colors.White;
		_scroll.EnsureControlVisible(button);
		Callable.From(() =>
		{
			if (!_closed && _page.IsCurrent && _buttons.GetValueOrDefault(_cursor.Focus) == button)
				_scroll.EnsureControlVisible(button);
		}).CallDeferred();
	}

	private int? Hovered()
	{
		var hovered = _panel.GetViewport().GuiGetHoveredControl();
		if (hovered == null) return null;
		foreach (var (index, button) in _buttons)
			if (button == hovered || button.IsAncestorOf(hovered)) return index;
		return null;
	}

	private void Release(int index)
	{
		if (_cursor.Release(index) is int answer) _accept(answer);
		Cancel();
	}

	internal void Input(InputEvent input)
	{
		if (ReadingPreferencesPanel.IsOpen(_panel) || _inactive || _closed || !_page.IsCurrent || _cursor.Submitted) return;
		var viewport = _panel.GetViewport();
		if (_inspector.State.Continuous) { Cancel(); return; }
		if (input is InputEventMouseMotion && _mouse is int pressed && Hovered() != pressed) Cancel();
		if (input is InputEventMouseButton mouse)
		{
			if (mouse.ButtonIndex is MouseButton.WheelDown or MouseButton.WheelUp) { Cancel(); return; }
			if (mouse.ButtonIndex != MouseButton.Left) return;
			int? hit = Hovered();
			if (hit == null && !_mouse.HasValue) return;
			// Let a rich caption deliver MetaClicked before committing the row.
			// An inspection, cancellation or refresh disarms that same gesture.
			bool caption = viewport.GuiGetHoveredControl() is RichTextLabel && hit.HasValue;
			if (!caption) viewport.SetInputAsHandled();
			if (!Refresh()) return;
			if (mouse.Pressed)
			{
				Cancel();
				if (!mouse.DoubleClick && hit is int index && _cursor.Press(index))
				{
					_mouse = index;
					Focus();
				}
			}
			else if (_mouse is int down && hit == down)
			{
				if (caption)
				{
					var gesture = _gesture;
					Callable.From(() =>
					{
						if (_gesture == gesture && _mouse == down && Refresh()) Release(down);
					}).CallDeferred();
				}
				else Release(down);
			}
			else Cancel();
			return;
		}
		if (input is not InputEventKey key || viewport.GuiGetFocusOwner() is LineEdit or TextEdit) return;
		var code = key.Keycode;
		int digit = code switch
		{
			>= Key.Key1 and <= Key.Key9 => (int)code - (int)Key.Key0,
			>= Key.Kp1 and <= Key.Kp9 => (int)code - (int)Key.Kp0,
			_ => 0
		};
		bool enter = code is Key.Enter or Key.KpEnter or Key.Space;
		bool escape = code == Key.Escape;
		bool move = code is Key.Up or Key.Down or Key.Pageup or Key.Pagedown or Key.Home or Key.End or Key.Tab;
		if (!enter && !escape && !move && digit == 0) return;
		viewport.SetInputAsHandled();
		if (key.AltPressed || key.MetaPressed || key.CtrlPressed) { Cancel(); return; }
		if (key.Echo && !move || !Refresh()) return;
		if (_inspector.State.Layers.Any(layer => layer.Pinned)) { Cancel(); return; }
		if (!key.Pressed)
		{
			if (_pressed == code) Release(_cursor.Focus);
			return;
		}
		if (_pressed == code) return;
		Cancel();
		if (move)
		{
			if (!_buttons.TryGetValue(_cursor.Focus, out var current)) return;
			int page = Math.Max(1, (int)(_scroll.Size.Y / Math.Max(1, current.Size.Y)));
			int step = code switch
			{
				Key.Up => -1, Key.Tab when key.ShiftPressed => -1,
				Key.Pageup => -page, Key.Pagedown => page,
				Key.Home => -_buttons.Count, Key.End => _buttons.Count, _ => 1
			};
			_cursor.Move(step);
			Focus();
			return;
		}
		int? target = escape ? _cursor.Rows.FirstOrDefault(r => r.Cancel)?.Index
			: enter ? _cursor.Focus : _cursor.Shortcut(digit);
		if (target is int value && _cursor.Press(value))
		{
			_pressed = code;
			Focus();
		}
	}
}
