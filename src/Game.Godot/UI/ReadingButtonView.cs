using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// A page owns the action lifetime; a control only owns its input gesture.
// The independent help button remains focusable when the main button is locked.
internal sealed class ReadingButtonView : IDisposable
{
	private readonly ReadingButtonPage _page;
	private readonly string _key;
	private readonly BaseButton _button;
	private readonly RichTextLabel _caption;
	private readonly BaseButton? _help;
	private readonly Control _row;
	private readonly Shortcut? _shortcut;
	private readonly Control.FocusModeEnum _focus;
	private readonly Color _tint;
	private readonly ReadingInspectorView? _inspector;
	private bool _disposed, _armed, _ignoreDoubleClick;
	private ReadingLine? _drawn;
	private bool _drawnActive;
	private ReadingMotion? _drawnMotion;
	private (int Size, Font Face, bool Readable) _drawnType;
	private long _gesture;
	private long _skin;
	private ReadingButtonState _state = null!;
	internal bool Inspectable => _page.SupportsInspection(_key);
	internal IReadingText? ReadHelp(string target) => _disposed ? null : _page.InspectHelp(_key, target);
	internal event Action? Refreshed;
	public event Action<ButtonOutcome>? Finished;
	public event Action<ReadingButtonState>? HelpRequested;
	public ReadingButtonState State => _state;
	internal ReadingLine? Caption => _drawn;

	public ReadingButtonView(ReadingButtonPage page, string key, Control row, BaseButton button,
		RichTextLabel caption, BaseButton? help = null, ReadingInspectorView? inspector = null)
	{
		_page = page;
		_key = key;
		_row = row;
		_button = button;
		_caption = caption;
		_inspector = inspector;
		_help = help;
		_shortcut = button.Shortcut;
		_focus = button.FocusMode;
		_tint = caption.Modulate;
		button.ActionMode = BaseButton.ActionModeEnum.Release;
		caption.MouseFilter = Control.MouseFilterEnum.Ignore;
		caption.FocusMode = Control.FocusModeEnum.None;
		button.GuiInput += OnInput;
		button.ButtonDown += Down;
		button.ButtonUp += Up;
		button.Pressed += Submit;
		button.FocusExited += Cancel;
		button.MouseExited += Cancel;
		row.TreeExiting += Dispose;
		row.VisibilityChanged += Visibility;
		if (help != null) help.Pressed += Explain;
		page.Changed += Refresh;
		Refresh();
		inspector?.BindButton(this, button, help);
	}

	private void Visibility()
	{
		if (!_row.IsVisibleInTree()) Cancel();
	}

	internal void Refresh()
	{
		if (_disposed) return;
		_state = _page.Refresh(_key);
		bool active = _state.Visible && _state.Enabled && !_page.Busy;
		if (!active)
		{
			Cancel();
			if (_button.HasFocus()) _button.ReleaseFocus();
		}
		_button.Disabled = !active;
		_button.FocusMode = active ? _focus : Control.FocusModeEnum.None;
		_button.Shortcut = active ? _shortcut : null;
		_row.Visible = _state.Visible;
		_caption.Modulate = active ? _tint : _tint * new Color(0.65f, 0.65f, 0.65f);
		// A periodic availability check must not restart the caption's fade.
		if (_state.Label != null)
		{
			var next = ReadingTextView.Render(_caption, _state.Label, ReadingLayout.Label);
			var prefs = ReadingTypography.For(_caption);
			var motion = prefs.Motion;
			var metrics = (_caption.GetThemeFontSize("normal_font_size"), _caption.GetThemeFont("normal_font"), prefs.ReadableFont);
			if (_drawn == null || _drawn.Locale != next.Locale || active != _drawnActive || _drawnMotion != motion ||
				_drawnType != metrics || !_drawn.Runs.SequenceEqual(next.Runs))
			{
				_inspector?.Remove(_caption);
				var painted = ReadingTextView.Paint(_caption, next, active, motion);
				if (painted.Runs.Any(r => r.Inspection != null))
					_inspector?.BindText(_caption, painted, () => _state.Label as IInspectableText);
				_drawn = next;
				_drawnActive = active;
				_drawnMotion = motion;
				_drawnType = metrics;
			}
		}
		else
		{
			_inspector?.Remove(_caption);
			_caption.Clear();
			_drawn = null;
		}
		if (_help != null)
		{
			_help.Visible = _state.Visible && _state.Hint?.Trigger is ButtonHintTrigger.Click or ButtonHintTrigger.Both;
			_help.Disabled = _page.Busy || !_help.Visible;
			if (_help.Disabled && _help.HasFocus()) _help.ReleaseFocus();
		}
		Refreshed?.Invoke();
	}

	private void OnInput(InputEvent input)
	{
		if (input is InputEventMouseButton { ButtonIndex: MouseButton.Left, Pressed: true } mouse)
		{
			_ignoreDoubleClick = mouse.DoubleClick;
			if (_ignoreDoubleClick) Cancel();
		}
	}

	private void Down()
	{
		if (_ignoreDoubleClick || !_row.IsVisibleInTree() || _disposed || _armed) return;
		_gesture++;
		_skin = UIRoot.Instance.Themes.Revision;
		_armed = _page.Press(_state);
	}

	internal void CancelForInspection()
	{
		bool held = _armed;
		Cancel();
		// Godot will not receive the release consumed by the inspector.
		if (held && !_button.Disabled)
		{
			_button.Disabled = true;
			_button.Disabled = false;
		}
	}

	private void Up()
	{
		_ignoreDoubleClick = false;
		// Godot may emit ButtonUp before Pressed; retire an unconsumed press after the signal group.
		var gesture = _gesture;
		Callable.From(() =>
		{
			if (!_disposed && _armed && gesture == _gesture) Cancel();
		}).CallDeferred();
	}

	private async void Submit()
	{
		if (!_armed || _disposed || !_row.IsVisibleInTree()) return;
		if (_skin != UIRoot.Instance.Themes.Revision) { Cancel(); return; }
		_armed = false;
		var result = _page.ReleaseAsync(_key);
		var outcome = await result;
		if (!_disposed && (_page.IsCurrent || outcome.Status == ButtonStatus.Left)) Finished?.Invoke(outcome);
	}

	private void Explain()
	{
		if (_disposed || !_row.IsVisibleInTree() || _page.Busy) return;
		Refresh();
		if (_state.Visible && _state.Hint?.Trigger is ButtonHintTrigger.Click or ButtonHintTrigger.Both)
			HelpRequested?.Invoke(_state);
	}

	private void Cancel()
	{
		if (_armed) _page.CancelPress(_key);
		_armed = false;
	}

	public void Dispose()
	{
		if (_disposed) return;
		_disposed = true;
		Cancel();
		_button.GuiInput -= OnInput;
		_button.ButtonDown -= Down;
		_button.ButtonUp -= Up;
		_button.Pressed -= Submit;
		_button.FocusExited -= Cancel;
		_button.MouseExited -= Cancel;
		_row.TreeExiting -= Dispose;
		_row.VisibilityChanged -= Visibility;
		if (_help != null) _help.Pressed -= Explain;
		_page.Changed -= Refresh;
	}
}

// The owning screen supplies its layout and localized button captions.
internal sealed class ReadingButtonPrompts(Control panel, RichTextLabel text, BaseButton yes,
	BaseButton no, BaseButton cancel, bool inspection = false) : IReadingButtonPrompts
{
	private TaskCompletionSource<ButtonAnswer>? _current;
	private readonly ReadingTypography _typography = new(text);

	public ValueTask<ButtonAnswer> AskAsync(IReadingText prompt, CancellationToken token) =>
		Present(prompt, true, token);

	public async ValueTask ShowAsync(IReadingText prompt, CancellationToken token)
	{
		if (await Present(prompt, false, token) != ButtonAnswer.Yes) throw new OperationCanceledException();
	}

	private async ValueTask<ButtonAnswer> Present(IReadingText prompt, bool asking, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		var done = new TaskCompletionSource<ButtonAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
		void Accept() => done.TrySetResult(ButtonAnswer.Yes);
		void Reject() => done.TrySetResult(ButtonAnswer.No);
		void Close() => done.TrySetResult(ButtonAnswer.Cancel);
		void Visibility() { if (!panel.IsVisibleInTree()) Close(); }
		_typography.Apply(ReadingLayout.Hint, ReadingTypography.Current);
		var rendered = ReadingTextView.Show(text, prompt, ReadingLayout.Hint);
		if (asking && rendered.Diagnostic != null)
		{
			_typography.Restore();
			throw new InvalidOperationException(rendered.Diagnostic);
		}
		_current?.TrySetCanceled();
		_current = done;
		no.Visible = asking;
		panel.Show();
		ReadingInspectorView? inspector = null;
		if (inspection && prompt is IInspectableText binding && rendered.Runs.Any(r => r.Inspection != null))
		{
			inspector = ReadingInspectorView.Attach(panel, () => binding.IsCurrent && !done.Task.IsCompleted);
			inspector.BindText(text, rendered, () => binding);
		}
		yes.Pressed += Accept;
		no.Pressed += Reject;
		cancel.Pressed += Close;
		panel.TreeExiting += Close;
		panel.VisibilityChanged += Visibility;
		using var registration = token.Register(() => done.TrySetCanceled(token));
		try
		{
			cancel.GrabFocus();
			return await done.Task;
		}
		finally
		{
			if (GodotObject.IsInstanceValid(inspector) && inspector.IsInsideTree()) inspector.Detach();
			if (GodotObject.IsInstanceValid(yes)) yes.Pressed -= Accept;
			if (GodotObject.IsInstanceValid(no)) no.Pressed -= Reject;
			if (GodotObject.IsInstanceValid(cancel)) cancel.Pressed -= Close;
			if (GodotObject.IsInstanceValid(panel))
			{
				panel.TreeExiting -= Close;
				panel.VisibilityChanged -= Visibility;
				if (ReferenceEquals(_current, done))
				{
					_current = null;
					panel.Hide();
					if (GodotObject.IsInstanceValid(text))
					{
						_typography.Restore();
						text.Clear();
					}
				}
			}
		}
	}
}
