using Godot;

namespace Game.Godot.UI;

public enum ConfirmDialogTone
{
	Normal,
	Warning,
	Danger,
}

public partial class ConfirmDialog : Control, IPanelBackHandler
{
	private RichTextLabel _contentLabel = null!;
	private BaseButton _confirmButton = null!;
	private BaseButton _cancelButton = null!;
	private TaskCompletionSource<bool>? _completion;
	private Func<bool>? _current;
	private Control? _previous;
	private TaskCompletionSource<bool>? _press;

	public override void _Ready()
	{
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_confirmButton = GetNode<BaseButton>("%ConfirmButton");
		_cancelButton = GetNode<BaseButton>("%CancelButton");
		JianghuTheme.InkAction(_confirmButton, 44, register: false);
		JianghuTheme.InkAction(_cancelButton, 44, register: false);
		_contentLabel.AddThemeFontSizeOverride("normal_font_size", 34);
		_contentLabel.AddThemeConstantOverride("line_separation", 9);
		_contentLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_contentLabel.ScrollActive = true;
		_contentLabel.FocusMode = FocusModeEnum.All;
		_confirmButton.ButtonDown += () => _press = _completion;
		_confirmButton.Pressed += OnConfirmPressed;
		PromptFocus.Link(_cancelButton, _contentLabel, _confirmButton);
		_cancelButton.Pressed += HandleBack;
		SetProcess(false);
		Hide();
	}

	public async Task<bool> ShowConfirmAsync(
		string text,
		ConfirmDialogTone tone = ConfirmDialogTone.Normal,
		CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		_completion?.TrySetResult(false);
		var completion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		if (_completion == null) _previous = GetViewport().GuiGetFocusOwner();
		_completion = completion;
		_press = null;
		Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Battle, locale: Game.TextLanguage);
		_confirmButton.GetNode<Label>("Label").Text = Game.Ui["ui.confirm_dialog.text_0001"];
		_cancelButton.GetNode<Label>("Label").Text = Game.Ui["ui.confirm_dialog.text_0002"];
		_contentLabel.Text = text;
		var color = tone switch
		{
			ConfirmDialogTone.Warning => new Color("603008"),
			ConfirmDialogTone.Danger => new Color("821C15"),
			_ => new Color("291E18")
		};
		UIRoot.Instance.Themes.Restyle(_contentLabel,
			() => _contentLabel.AddThemeColorOverride("default_color", color));
		Show();
		MoveToFront();
		_contentLabel.ScrollToLine(0);
		_cancelButton.GrabFocus();
		var current = JianghuBook.Capture(this);
		_current = current;
		SetProcess(true);

		try
		{
			using var registration = cancellationToken.Register(static state =>
			{
				((TaskCompletionSource<bool>)state!).TrySetCanceled();
			}, completion);
			return await completion.Task && ReferenceEquals(_completion, completion) && current()
				&& UIRoot.Instance.CanRestoreFocus(this);
		}
		finally
		{
			if (ReferenceEquals(_completion, completion))
			{
				ResetImmediate();
			}
		}
	}

	public void ResetImmediate()
	{
		var completion = _completion;
		_completion = null;
		_press = null;
		_current = null;
		SetProcess(false);
		Hide();
		PromptFocus.Restore(ref _previous);
		completion?.TrySetResult(false);
	}

	public override void _Process(double delta)
	{
		if (_current != null && !_current()) HandleBack();
	}

	private void OnConfirmPressed()
	{
		if (_press == _completion && _current?.Invoke() == true) _completion?.TrySetResult(true);
	}

	public void HandleBack()
	{
		_completion?.TrySetResult(false);
	}
}

internal static class PromptFocus
{
	internal static void Link(params Control[] controls)
	{
		for (var i = 0; i < controls.Length; i++)
		{
			var node = controls[i];
			var prev = node.GetPathTo(controls[(i + controls.Length - 1) % controls.Length]);
			var next = node.GetPathTo(controls[(i + 1) % controls.Length]);
			node.FocusPrevious = node.FocusNeighborLeft = node.FocusNeighborTop = prev;
			node.FocusNext = node.FocusNeighborRight = node.FocusNeighborBottom = next;
		}
	}

	internal static void Restore(ref Control? previous)
	{
		var control = previous;
		previous = null;
		if (control != null && GodotObject.IsInstanceValid(control) && control.IsVisibleInTree() &&
			!control.IsQueuedForDeletion() && control.FocusMode != Control.FocusModeEnum.None &&
			control.GetViewport().GuiGetFocusOwner() == null) control.GrabFocus();
	}
}
