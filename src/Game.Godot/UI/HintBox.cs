using Godot;

namespace Game.Godot.UI;

public partial class HintBox : Control, IPanelBackHandler
{
	private RichTextLabel _contentLabel = null!;
	private BaseButton _ackButton = null!;
	private Control? _previous;
	private TaskCompletionSource _completion = null!;

	public override void _Ready()
	{
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_ackButton = GetNode<BaseButton>("%AckButton");
		JianghuTheme.InkAction(_ackButton, 43, register: false);
		var title = GetNode<Label>("Panel/TitleLabel");
		JianghuBook.Place(title, 176, 23, 864, 90);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		JianghuTheme.Caption(title, 55, true);
		_contentLabel.AddThemeConstantOverride("line_separation", 10);
		_contentLabel.AddThemeFontSizeOverride("normal_font_size", 36);
		_contentLabel.FocusMode = FocusModeEnum.All;
		_contentLabel.ScrollActive = true;
		PromptFocus.Link(_ackButton, _contentLabel);
		_ackButton.Pressed += HandleBack;
		Hide();
	}

	public async Task ShowHintAsync(string text, CancellationToken cancellationToken = default)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		if (_completion == null) _previous = GetViewport().GuiGetFocusOwner();
		Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Battle, locale: Game.TextLanguage);
		GetNode<Label>("Panel/AckButton/Label").Text = Game.Display.Ui("choice.confirm");
		GetNode<Label>("Panel/TitleLabel").Text = Game.Display.Ui("panel.hint");
		_completion?.TrySetResult();
		var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		_completion = completion;
		_contentLabel.Text = text;
		Show();
		MoveToFront();
		_contentLabel.ScrollToLine(0);
		_ackButton.GrabFocus();

		try
		{
			using var registration = cancellationToken.Register(static state =>
			{
				((TaskCompletionSource)state!).TrySetCanceled();
			}, completion);
			await completion.Task;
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
		_completion = null!;
		Hide();
		PromptFocus.Restore(ref _previous);
		completion?.TrySetResult();
	}

	public void HandleBack()
	{
		_completion?.TrySetResult();
	}
}
