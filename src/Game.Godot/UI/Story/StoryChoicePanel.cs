using Game.Core.Definitions;
using Game.Core.Story;
using Game.Godot.Resources;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI.Story;

public partial class StoryChoicePanel : Control, IPanelBackHandler
{
	private TaskCompletionSource<int?>? _completionSource;
	private bool _originalBbcode;
	private IStoryOptionPage? _page;
	private ReadingChoiceView? _reading;
	private global::Game.Application.StoryRequestTicket? _focusTicket;
	private int _focusIndex = -1;
	private int _focusScroll;
	private Button? _recall;
	private Game.StateOwner _requestOwner;
	private string _speaker = string.Empty;
	private string _text = string.Empty;
	private IReadOnlyList<string> _options = [];
	private AvatarBox _avatarBox = null!;
	private RichTextLabel _questionLabel = null!;
	private VBoxContainer _choiceContainer = null!;
	private BaseButton _closeButton = null!;
	private ReadingTypography _promptStyle = null!;
	private ReadingPreferences? _styled;
	private long _revision;
	private string? _locale;

	[Export]
	public PackedScene ChoiceButtonScene { get; set; } = null!;

	public bool AllowCancel { get; private set; }

	public override void _Ready()
	{
		_avatarBox = GetNode<AvatarBox>("%AvatarBox");
		_questionLabel = GetNode<RichTextLabel>("%QuestionLabel");
		_promptStyle = new(_questionLabel, "body", "choice");
		_originalBbcode = _questionLabel.BbcodeEnabled;
		_choiceContainer = GetNode<VBoxContainer>("%ChoiceContainer");
		_closeButton = GetNode<BaseButton>("%CloseButton");
		_closeButton.Pressed += HandleBack;
		Apply();
	}

	public async Task<int?> ShowAsync(
		string? speaker,
		string? text,
		IReadOnlyList<string> options,
		bool allowCancel = false,
		CancellationToken cancellationToken = default,
		IStoryOptionPage? page = null, bool music = false)
	{
		ArgumentNullException.ThrowIfNull(options);
		if (options.Count == 0 && !allowCancel)
		{
			throw new InvalidOperationException("Choice panel requires at least one option.");
		}

		cancellationToken.ThrowIfCancellationRequested();
		var owner = _requestOwner = Game.CaptureOwner();
		SetProcess(true);
		// The cancellation token belongs only to the new choice.
		_completionSource?.TrySetCanceled(CancellationToken.None);
		var completion = new TaskCompletionSource<int?>(TaskCreationOptions.RunContinuationsAsynchronously);
		_completionSource = completion;
		AllowCancel = allowCancel;
		_speaker = speaker?.Trim() ?? string.Empty;
		_text = text ?? string.Empty;
		_options = options;
		CloseReading();
		var ticket = owner.Session.Execution.Pending;
		if (ticket == null || ticket != _focusTicket) { _focusIndex = -1; _focusScroll = 0; }
		_focusTicket = ticket;
		_page = page;

		try
		{
			if (IsInsideTree())
			{
				Apply(music);
			}

			Show();
			_reading?.Focus();
			if (_page == null)
			{
				var choices = _choiceContainer.GetChildren().OfType<StoryChoiceButton>()
					.Where(b => b.Visible && !b.IsQueuedForDeletion()).ToArray();
				if (choices.Length > 0) choices[Math.Clamp(_focusIndex, 0, choices.Length - 1)].GrabFocus();
				else if (AllowCancel) _closeButton.GrabFocus();
			}
			using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
			var result = await completion.Task;
			if (!owner.IsAlive(this) || !ReferenceEquals(_completionSource, completion))
				throw new OperationCanceledException("选项已失效。");
			return result;
		}
		finally
		{
			if (ReferenceEquals(_completionSource, completion))
			{
				HidePanel();
			}
		}
	}

	public override void _Process(double delta)
	{
		if (_completionSource == null) SetProcess(false);
		else if (!_requestOwner.IsAlive(this) || _page is { IsCurrent: false }) HidePanel();
		else if (!ReadingHistoryWindow.IsOpen(this))
		{
			if (_styled != ReadingTypography.Current || _locale != Game.TextLanguage ||
				_revision != UIRoot.Instance.Themes.Revision)
			{
				CancelGesture();
				StyleQuestion();
				if (_page == null)
					foreach (var row in _choiceContainer.GetChildren().OfType<StoryChoiceButton>())
						if (row.Visible && !row.IsQueuedForDeletion()) row.StyleCaption();
			}
			_reading?.Tick(delta);
		}
	}

	public override void _Input(InputEvent input)
	{
		if (_completionSource != null && IsVisibleInTree() && _questionLabel.ScrollActive &&
			input is InputEventKey { CtrlPressed: true, Keycode: Key.Pageup or Key.Pagedown } key &&
			!ReadingHistoryWindow.IsOpen(this) && !ReadingPreferencesPanel.IsOpen(this) && _reading?.Inspecting != true)
		{
			CancelGesture();
			GetViewport().SetInputAsHandled();
			if (key.Pressed) _questionLabel.GetVScrollBar().Value +=
				(key.Keycode == Key.Pagedown ? 1 : -1) * _questionLabel.Size.Y * .85;
			return;
		}
		if (_reading != null && !ReadingHistoryWindow.IsOpen(this) && IsVisibleInTree() && _requestOwner.IsAlive(this))
			_reading.Input(input);
	}

	internal void CancelGesture() => _reading?.Cancel();

	private void Recall()
	{
		if (_completionSource is not { Task.IsCompleted: false } || !_requestOwner.IsAlive(this) ||
			_requestOwner.Session.Execution.Pending?.IsTimedChoice == true) return;
		_reading?.Cancel();
		ReadingHistoryWindow.Open(this);
	}

	private void CloseReading()
	{
		ReadingHistoryWindow.Dismiss(this);
		_recall?.Hide();
		if (_reading != null) (_focusIndex, _focusScroll) = _reading.Position;
		_reading?.Dispose();
		_reading = null;
		_page = null;
	}

	public void HandleBack()
	{
		if (AllowCancel && !ReadingHistoryWindow.IsOpen(this))
		{
			Complete(_completionSource, null);
		}
	}

	public override void _ExitTree()
	{
		CloseReading();
		_completionSource?.TrySetCanceled();
		_completionSource = null;
	}

	private void StyleQuestion()
	{
		_styled = ReadingTypography.Current;
		_locale = Game.TextLanguage;
		_revision = UIRoot.Instance.Themes.Revision;
		_promptStyle.Restore();
		_questionLabel.Theme = JianghuTheme.Reading(VisualArea.Document, _styled, _locale, "body", "choice");
		_promptStyle.Apply(ReadingLayout.Body, _styled);
		_questionLabel.ScrollActive = false;
		bool bold = ChoiceButtonScene.ResourcePath.EndsWith("story_bold_choice_button.tscn", StringComparison.Ordinal);
		var rect = StoryReadingLayout.Choice(_questionLabel.GetContentHeight(), bold);
		_questionLabel.Size = new(_questionLabel.Size.X, rect.Prompt);
		_questionLabel.ScrollActive = _questionLabel.GetContentHeight() > rect.Prompt;
		_questionLabel.MouseFilter = _questionLabel.ScrollActive ? MouseFilterEnum.Pass : MouseFilterEnum.Ignore;
		var scroll = (ScrollContainer)_choiceContainer.GetParent();
		scroll.Position = new(scroll.Position.X, rect.ListTop);
		scroll.Size = new(scroll.Size.X, rect.ListHeight);
		if (_recall != null) ReadingHistoryWindow.Configure(_recall, _requestOwner.Session.Execution.Pending?.IsTimedChoice == true);
	}

	private void Apply(bool music = false)
	{
		if (!IsInsideTree())
		{
			return;
		}

		var (_, portrait) = AssetResolver.ResolveSpeakerPresentation(_speaker);
		_avatarBox.Visible = portrait is not null;
		_avatarBox.SetAvatarTexture(portrait);
		_questionLabel.BbcodeEnabled = _page == null && _originalBbcode;
		_questionLabel.Text = _text;
		if (_completionSource == null) return;
		StyleQuestion();
		_questionLabel.ScrollToLine(0);
		var scroll = (ScrollContainer)_choiceContainer.GetParent();
		scroll.FollowFocus = _page == null;
		_closeButton.Visible = AllowCancel;
		if (_completionSource != null && _requestOwner.Session.History.Enabled)
		{
			_recall ??= ReadingHistoryWindow.Entry(this, Recall);
			ReadingHistoryWindow.Configure(_recall, _requestOwner.Session.Execution.Pending?.IsTimedChoice == true);
		}

		foreach (var child in _choiceContainer.GetChildren())
		{
			if (child is Control old) old.Hide();
			child.QueueFree();
		}

		if (_page != null && _completionSource is { } request)
		{
			_reading = new(this, _choiceContainer, ChoiceButtonScene, _page,
				i => Complete(request, i), error => request.TrySetException(error));
			_reading.Tick(0);
			_reading.Restore(_focusIndex, _focusScroll);
			return;
		}

		scroll.ScrollVertical = 0;
		for (var index = 0; index < _options.Count; index += 1)
		{
			var button = CreateButton(_options[index], index);
			_choiceContainer.AddChild(button);
			var themes = UIRoot.Instance.Themes;
			// Music uses the choice presenter, but owns only the transient track rows.
			if (music) themes.Mount(button, "music");
			themes.Identify(button, "ink-button", music ? null : button.FontTarget);
			button.StyleCaption();
		}
	}

	private StoryChoiceButton CreateButton(string text, int index)
	{
		if (ChoiceButtonScene is null)
		{
			throw new InvalidOperationException("ChoiceButtonScene is not assigned.");
		}

		var instance = ChoiceButtonScene.Instantiate();
		if (instance is not StoryChoiceButton button)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Choice button scene root must be StoryChoiceButton.");
		}

		button.Configure(text);
		var completion = _completionSource;
		button.FocusEntered += () =>
		{
			if (completion == _completionSource) _focusIndex = index;
		};
		long skin = UIRoot.Instance.Themes.Revision;
		button.ButtonDown += () => skin = UIRoot.Instance.Themes.Revision;
		button.Pressed += () =>
		{
			if (skin == UIRoot.Instance.Themes.Revision) Complete(completion, index);
		};
		return button;
	}

	private void Complete(TaskCompletionSource<int?>? completion, int? index)
	{
		if (ReadingHistoryWindow.IsOpen(this) || completion is null || !ReferenceEquals(_completionSource, completion) ||
			!completion.TrySetResult(index))
		{
			return;
		}

		foreach (var child in _choiceContainer.GetChildren())
		{
			if (child is BaseButton button)
			{
				button.Disabled = true;
			}
		}
	}

	public void HidePanel()
	{
		CloseReading();
		_completionSource?.TrySetCanceled();
		_completionSource = null;
		SetProcess(false);
		AllowCancel = false;
		Hide();
		_promptStyle.Restore();
		_questionLabel.Theme = null;
		foreach (var button in _choiceContainer.GetChildren().OfType<StoryChoiceButton>())
			if (!button.IsQueuedForDeletion()) button.QueueFree();
		_avatarBox.SetAvatarTexture(null);
	}
}
