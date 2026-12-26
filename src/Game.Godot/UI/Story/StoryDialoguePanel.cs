using Game.Application;
using Game.Presentation.Reading;
using Game.Godot.Resources;
using Game.Core.Definitions;
using Godot;

namespace Game.Godot.UI.Story;

public partial class StoryDialoguePanel : Control
{
	private Game.StateOwner _owner;
	private double _autoRemaining;
	private double _heldRemaining;
	private static PresentationTiming Timing => Game.ContentRepository.Timing;
	private bool Waiting => _completionSource is { Task.IsCompleted: false };
	private TaskCompletionSource<bool>? _completionSource;
	private string _speaker = string.Empty;
	private string? _speakerLabelOverride;
	private string? _subtitleLocale;
	private string _narrator = "";
	private string _text = string.Empty;
	private IReadingText? _reading;
	private ReadingInspectorView? _inspector;
	private bool _awaitingTextRelease;
	private ReadingLine? _line;
	private ReadingPositions? _positions;
	private DialogueRhythm? _rhythm;
	private bool _lostFocus;
	private Button? _recall;
	private bool LanguageOpen => UIRoot.Instance.GetNodeOrNull<Window>("RuntimeLanguage") != null ||
		UIRoot.Instance.GetNodeOrNull<Window>("Themes") != null;
	private bool PausedForReading => _lostFocus || LanguageOpen || ReadingHistoryWindow.IsOpen(this) || ReadingPreferencesPanel.IsOpen(this) ||
		_inspector?.Reading == true || GetViewport().GuiGetFocusOwner() is LineEdit or TextEdit;
	private ReadingTypography _typography = null!;
	private ReadingPreferences _preferences = ReadingPreferences.Default;
	private Button? _readingSettings;
	private AvatarBox _avatarBox = null!;
	private Label _speakerLabel = null!;
	private RichTextLabel _contentLabel = null!;
	private Control _contentViewport = null!;
	private readonly List<DialoguePage> _pages = [];
	private Vector2 _measured;
	private int _pageIndex;
	private Button _skipButton = null!;
	private bool _isTyping;
	private bool _isSkipping;
	private double _typewriterProgress;
	private int _typewriterTargetCharacters;
	private sealed record DialoguePage(float Offset, int Start, int End);

	public int PresentationVersion { get; private set; }

	public override void _Ready()
	{
		_avatarBox = GetNode<AvatarBox>("%AvatarBox");
		_speakerLabel = GetNode<Label>("%SpeakerLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		_typography = new ReadingTypography(_contentLabel, "dialogue", "dialogue.body");
		_contentViewport = GetNode<Control>("%ContentViewport");
		_skipButton = GetNode<Button>("%SkipButton");
		_skipButton.Text = Game.Ui["code.storydialoguepanel_0001"];

		_skipButton.Pressed += RequestSkip;
		GetWindow().FocusExited += LostFocus;
		GetWindow().FocusEntered += RegainedFocus;
		SetProcess(false);
		Apply();
	}

	private void LostFocus()
	{
		_lostFocus = true;
		_heldRemaining = 0;
	}

	private void RegainedFocus() => _lostFocus = false;

	private string? _interfaceLocale;
	private int? _heldPosition;

	public override void _Process(double delta)
	{
		if (!Waiting || !_owner.IsAlive(this))
		{
			if (Waiting) ResetImmediate();
			else SetProcess(false);
			return;
		}
		if (_interfaceLocale != Game.TextLanguage)
		{
			_interfaceLocale = Game.TextLanguage;
			_skipButton.Text = Game.Ui["code.storydialoguepanel_0001"];
			if (_readingSettings != null) _readingSettings.Text = Game.Ui["code.readingpreferencespanel_0002"];
			if (_recall?.Visible == true) ReadingHistoryWindow.Configure(_recall, false);
		}
		if (_lostFocus || LanguageOpen || ReadingHistoryWindow.IsOpen(this))
		{
			_heldRemaining = 0;
			return;
		}
		if (_line != null)
		{
			if (PausedForReading)
			{
				_heldRemaining = 0;
				return;
			}
		}
		if (_heldPosition.HasValue)
			ReflowTheme();
		if (_preferences.Hint != Game.UserSettings.Reading.Hint)
			_preferences = _preferences with { Hint = Game.UserSettings.Reading.Hint };
		if (_measured != _contentViewport.Size || _preferences != Game.UserSettings.Reading)
			Reflow();
		_rhythm?.Advance(delta);
		if (_line != null && _heldRemaining > 0 && !Input.IsActionPressed("ui-ctrl")) _heldRemaining = 0;
		if (_heldRemaining > 0 && (_heldRemaining -= delta * 1000) <= 0)
		{
			Complete();
			return;
		}
		if (!_isTyping)
		{
			if (_autoRemaining > 0 && (_autoRemaining -= delta * 1000) <= 0) Advance();
			return;
		}

		if (_rhythm != null)
		{
			_contentLabel.VisibleCharacters = _rhythm.Visible;
			if (_rhythm.Complete) RevealCurrentPage();
			return;
		}

		_typewriterProgress += delta * Timing.DialogueCps;
		var visibleCharacters = Math.Min(
			_typewriterTargetCharacters,
			Math.Max(1, (int)Math.Floor(_typewriterProgress)));
		int start = _pages[_pageIndex].Start;
		_contentLabel.VisibleCharacters = _positions!.Reveal(start, visibleCharacters);

		if (visibleCharacters >= _typewriterTargetCharacters)
		{
			RevealCurrentPage();
		}
	}

	public override void _GuiInput(InputEvent @event)
	{
		OnAdvanceGuiInput(@event);
	}

	public override void _UnhandledInput(InputEvent @event)
	{
		if (!Visible || !Waiting || PausedForReading || @event is InputEventKey { Echo: true })
		{
			return;
		}

		if (@event.IsActionPressed("ui-ctrl"))
		{
			Complete();
			AcceptEvent();
			return;
		}

		if (@event.IsActionPressed("ui_accept") ||
			@event.IsActionPressed("ui_select") ||
			@event.IsActionPressed("ui_text_submit"))
		{
			Advance();
			AcceptEvent();
		}
	}

	public async Task ShowAsync(string? speaker, string? text, CancellationToken cancellationToken = default,
		IReadingText? reading = null, string? speakerLabel = null, string? lineKey = null, string? subtitleLocale = null)
	{
		cancellationToken.ThrowIfCancellationRequested();
		_subtitleLocale = subtitleLocale ?? Game.TextLanguage;
		Configure(speaker, text, reading, speakerLabel);
		var version = PresentationVersion;
		try
		{
			if (!_isSkipping && !cancellationToken.IsCancellationRequested && Game.ContentRepository.Sounds.Enabled)
				Game.Audio.Present(this, new(SoundEvent.Dialogue, Detail: _speaker, Line: lineKey),
					() => PresentationVersion == version && !cancellationToken.IsCancellationRequested &&
						_completionSource?.Task.IsCompleted == false);
			await AwaitCompletionAsync(cancellationToken);
			if (PresentationVersion != version || !_owner.IsAlive(this))
				throw new OperationCanceledException("对白所属场景已结束。");
		}
		finally
		{
			if (IsInstanceValid(this) && IsInsideTree() && PresentationVersion == version) _ = HideWhenIdleAsync(version);
		}
	}

	private async Task HideWhenIdleAsync(int version)
	{
		if (!IsInsideTree())
		{
			return;
		}

		await ToSignal(GetTree().CreateTimer(0.01d), SceneTreeTimer.SignalName.Timeout);
		if (GodotObject.IsInstanceValid(this) && IsInsideTree() && PresentationVersion == version)
		{
			HidePanel();
		}
	}

	private void Configure(string? speaker, string? text, IReadingText? reading, string? speakerLabel)
	{
		ReadingHistoryWindow.Dismiss(this);
		_completionSource?.TrySetCanceled();
		_owner = Game.CaptureOwner();
		_heldRemaining = 0;
		_autoRemaining = 0;
		_speaker = speaker?.Trim() ?? string.Empty;
		_heldPosition = null;
		_speakerLabelOverride = speakerLabel;
		_text = reading == null ? text ?? string.Empty : string.Empty;
		_reading = reading;
		_completionSource = new(TaskCreationOptions.RunContinuationsAsynchronously);
		PresentationVersion += 1;

		if (_isSkipping)
		{
			_completionSource.TrySetResult(true);
			HidePanel();
			return;
		}

		if (IsInsideTree())
		{
			Apply();
		}

		Show();
		SetProcess(true);
	}

	private async Task AwaitCompletionAsync(CancellationToken cancellationToken = default)
	{
		cancellationToken.ThrowIfCancellationRequested();
		var completion = _completionSource;
		if (completion is null)
		{
			throw new InvalidOperationException("Dialogue panel must be configured before awaiting completion.");
		}

		using var registration = cancellationToken.Register(() => completion.TrySetCanceled(cancellationToken));
		if (!completion.Task.IsCompleted && !PausedForReading && Input.IsActionPressed("ui-ctrl")) _heldRemaining = 100;

		await completion.Task;
	}

	private void StyleLine(string language)
	{
		_contentLabel.Theme = JianghuTheme.Reading(VisualArea.Dialogue, _preferences, language,
			"dialogue", "dialogue.body");
		_speakerLabel.Theme = JianghuTheme.Reading(VisualArea.Dialogue, _preferences, language,
			"dialogue", "dialogue.speaker", true);
	}

	private void Apply()
	{
		if (!IsInsideTree())
		{
			return;
		}

		var (displayName, portrait) = AssetResolver.ResolveSpeakerPresentation(_speaker, _subtitleLocale);
		// A visible line keeps the language and pagination of its own subtitle
		// snapshot, even if the next line will use a different interface language.
		var language = _subtitleLocale ?? Game.TextLanguage;
		_preferences = ReadingTypography.Current;
		_typography.Restore();
		StyleLine(language);
		displayName = _speakerLabelOverride ?? displayName;
		var hasSpeaker = !string.IsNullOrWhiteSpace(displayName);

		_avatarBox.Visible = portrait is not null;
		_avatarBox.SetAvatarTexture(portrait);
		_speakerLabel.Visible = hasSpeaker;
		_speakerLabel.Text = ReadingTypography.Printable(_speakerLabel.GetThemeFont("font"), displayName ?? "");
		_speakerLabel.TooltipText = _speakerLabel.Text;
		_narrator = Game.IsInitialized ? Game.Display.Ui("narrative.narrator") : "";
		EndInspection();
		_line = null;
		_positions = null;
		_rhythm = null;
		_typography.Apply(ReadingLayout.Body, _preferences, language);
		_readingSettings?.Hide();
		if (_reading == null)
		{
			_contentLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			_contentLabel.Text = _text;
			_positions = ReadingPositions.FromParsed(_contentLabel.GetParsedText());
		}
		else
		{
			var locale = _subtitleLocale ?? Game.TextLanguage;
			_line = ReadingTextView.ResolveIcons(ReadingTextView.Render(_contentLabel, _reading, ReadingLayout.Body, locale), locale);
			_positions = new ReadingPositions(_line);
			PaintDialogue();
			if (_line.Diagnostic is { } diagnostic) Game.Logger.Warning(diagnostic);
			_readingSettings ??= ReadingPreferencesPanel.Entry(this, () => _heldRemaining = 0);
			_readingSettings.Text = Game.Ui["code.readingpreferencespanel_0002"];
			_readingSettings.Show();
		}
		_recall?.Hide();
		if (Waiting && _owner.Session.History.Enabled)
		{
			_recall ??= ReadingHistoryWindow.Entry(this, Recall);
			ReadingHistoryWindow.Configure(_recall, false);
		}
		_interfaceLocale = Game.TextLanguage;
		_skipButton.Text = Game.Ui["code.storydialoguepanel_0001"];
		BuildPages();
		ShowPage(0);
	}

	private ReadingEntry? VisibleEntry()
	{
		// A challenge receipt is recorded once by the paired save, never by its dialogue.
		if (!_owner.Session.History.Enabled || _owner.Session.Execution.Pending?.Owner == "battle_reward")
			return null;
		int count = _contentLabel.VisibleCharacters;
		if (count <= 0) return null;
		string text;
		if (_line != null) text = ReadingPositions.ReadPrefix(_line, _positions!.Boundary(count));
		else
		{
			var parsed = _contentLabel.GetParsedText();
			int length = 0;
			foreach (var rune in parsed.EnumerateRunes())
			{
				if (count-- <= 0) break;
				length += rune.Utf16SequenceLength;
			}
			text = parsed[..length];
		}
		return string.IsNullOrWhiteSpace(text) ? null :
			new(_speakerLabel.Visible ? _speakerLabel.Text : _narrator, text);
	}

	private void Recall()
	{
		if (!Waiting || !_owner.IsAlive(this) || !IsVisibleInTree()) return;
		_heldRemaining = 0;
		ReadingHistoryWindow.Open(this, VisibleEntry());
	}

	private void PaintDialogue()
	{
		_rhythm = new DialogueRhythm(_positions!, _line!.Punctuation && _preferences.Motion.Punctuation);
		ReadingTextView.Paint(_contentLabel, _line, motion: _preferences.Motion, rhythm: _rhythm, iconLocale: _subtitleLocale);
	}

	// Repaint the same snapshot. Never re-evaluate the story or play the voice twice.
	private void Reflow()
	{
		int anchor = _contentLabel.VisibleCharacters;
		bool typing = _isTyping;
		double auto = _autoRemaining;
		_preferences = Game.UserSettings.Reading;
		_typography.Restore();
		StyleLine(_subtitleLocale ?? Game.TextLanguage);
		_typography.Apply(ReadingLayout.Body, _preferences, _subtitleLocale);
		if (_line != null)
		{
			PaintDialogue();
		}
		BuildPages();
		int index = _pages.FindIndex(page => typing ? page.End > anchor : page.End >= anchor);
		if (index < 0) index = _pages.Count - 1;
		ShowPage(index, anchor);
		if (!typing && !_isTyping) _autoRemaining = auto;
	}

	internal void ReflowTheme()
	{
		if (!Waiting || !_owner.IsAlive(this) || _positions == null || _pages.Count == 0) return;
		_awaitingTextRelease = false;
		// A pinned term belongs to the current page. Changing the page under it
		// would invalidate its binding (and close every descendant) on refresh.
		int anchor = _heldPosition ?? _contentLabel.VisibleCharacters;
		if (_inspector?.Reading == true)
		{
			_heldPosition = anchor;
			// Show only complete lines during inspection, even if the new font
			// would otherwise leave half a line at the bottom of the frame.
			_contentLabel.VisibleCharacters = -1;
			int visible = anchor;
			for (int i = 0; i < _contentLabel.GetLineCount(); i++)
			{
				if (_contentLabel.GetLineOffset(i) + _contentLabel.GetLineHeight(i) +
					_contentLabel.Position.Y <= _contentViewport.Size.Y) continue;
				visible = Math.Min(anchor, _positions.Boundary(_contentLabel.GetLineRange(i).X));
				break;
			}
			_contentLabel.VisibleCharacters = visible;
			return;
		}
		_heldPosition = null;
		BuildPages();
		_pageIndex = _pages.FindIndex(p => _isTyping ? p.End > anchor : p.End >= anchor);
		if (_pageIndex < 0) _pageIndex = _pages.Count - 1;
		var page = _pages[_pageIndex];
		// A completed page still waits for the same advance. Never skip unread text
		// when a smaller font would have fitted additional lines.
		if (!_isTyping && anchor < page.End)
		{
			_pages.Insert(_pageIndex + 1, page with { Start = anchor });
			_pages[_pageIndex] = page = page with { End = anchor };
		}
		_contentLabel.Position = new(0, -page.Offset);
		_contentLabel.VisibleCharacters = anchor;
		if (_rhythm != null)
			_rhythm.Repage(page.Start, page.End, _preferences.CharactersPerSecond ?? Timing.DialogueCps);
		else if (_isTyping)
		{
			_typewriterProgress = _positions.Count(page.Start, anchor) + _typewriterProgress % 1;
			_typewriterTargetCharacters = _positions.Count(page.Start, page.End);
		}
	}

	private void BuildPages()
	{
		_pages.Clear();
		_measured = _contentViewport.Size;
		_contentLabel.VisibleCharacters = -1;
		_contentLabel.Position = Vector2.Zero;
		_contentLabel.Size = _contentViewport.Size;
		var lineCount = _contentLabel.GetLineCount();
		var characterCount = _contentLabel.GetTotalCharacterCount();
		var firstLine = 0;
		while (firstLine < lineCount)
		{
			var offset = _contentLabel.GetLineOffset(firstLine);
			var nextLine = firstLine + 1;
			while (nextLine < lineCount &&
				_contentLabel.GetLineOffset(nextLine) - offset + _contentLabel.GetLineHeight(nextLine)
				<= _contentViewport.Size.Y)
			{
				nextLine++;
			}

			var start = firstLine == 0 ? 0 : _contentLabel.GetLineRange(firstLine).X;
			var end = nextLine < lineCount ? _contentLabel.GetLineRange(nextLine).X : characterCount;
			_pages.Add(new DialoguePage(offset, _positions?.Boundary(start) ?? start, _positions?.Boundary(end) ?? end));
			firstLine = nextLine;
		}

		if (_pages.Count == 0)
		{
			_pages.Add(new DialoguePage(0, 0, 0));
		}

		// Keep one shaped document so BBCode spans and wrapping survive page changes.
		_contentLabel.Size = new Vector2(_contentViewport.Size.X,
			Math.Max(_contentViewport.Size.Y, _contentLabel.GetContentHeight()));
	}

	private void EndInspection()
	{
		_awaitingTextRelease = false;
		_inspector?.Detach();
		_inspector = null;
	}

	private void ShowPage(int index, int? anchor = null)
	{
		EndInspection();
		if (_line != null && _line.Runs.Any(r => r.Inspection != null) && _reading is IInspectableText binding)
		{
			int version = PresentationVersion;
			_inspector = ReadingInspectorView.Attach(this, () => Waiting && _owner.IsAlive(this) &&
				PresentationVersion == version && binding.IsCurrent);
			_inspector.BindText(_contentLabel, _line, () => binding, onPage: (start, end) =>
				end > _pages[_pageIndex].Start && start < _pages[_pageIndex].End && start < (_heldPosition ?? _contentLabel.VisibleCharacters));
		}
		_autoRemaining = 0;
		_pageIndex = index;
		_contentLabel.Position = new Vector2(0, -_pages[index].Offset);

		if (_completionSource is null || _pages[index].End == _pages[index].Start)
		{
			RevealCurrentPage();
			return;
		}

		bool typewriter = Game.Settings.DialogueTypewriterEnabled;
		if (_rhythm != null)
		{
			var page = _pages[index];
			_rhythm.Begin(page.Start, page.End, _preferences.CharactersPerSecond ?? Timing.DialogueCps,
				typewriter && _preferences.Motion.Typewriter, anchor);
			_isTyping = !_rhythm.Complete;
			if (!_isTyping) RevealCurrentPage();
			else
			{
				_contentLabel.VisibleCharacters = _rhythm.Visible;
				SetProcess(true);
			}
			return;
		}

		if (typewriter)
		{
			StartTypewriter(anchor);
			return;
		}

		RevealCurrentPage();
	}

	private void OnAdvanceGuiInput(InputEvent @event)
	{
		// The label resolves a first click (without a preceding hover) on
		// release. Let a term consume it before advancing the surrounding page.
		if (_inspector != null && @event is InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse)
		{
			if (mouse.Pressed)
			{
				_awaitingTextRelease = !mouse.DoubleClick && GetViewport().GuiGetHoveredControl() == _contentLabel;
				if (_awaitingTextRelease) { AcceptEvent(); return; }
			}
			else if (_awaitingTextRelease)
			{
				_awaitingTextRelease = false;
				if (GetViewport().GuiGetHoveredControl() == _contentLabel) Advance();
				AcceptEvent();
				return;
			}
		}
		if (!IsAdvanceInput(@event) || _line != null && @event is InputEventMouseButton { DoubleClick: true })
		{
			return;
		}

		Advance();
		AcceptEvent();
	}

	private static bool IsAdvanceInput(InputEvent @event) =>
		@event is InputEventMouseButton
		{
			Pressed: true,
			ButtonIndex: MouseButton.Left
		};

	private void StartTypewriter(int? anchor)
	{
		var page = _pages[_pageIndex];
		var start = Math.Clamp(anchor ?? page.Start, page.Start, page.End);
		if (start == page.End) { RevealCurrentPage(); return; }
		_typewriterProgress = _positions!.Count(page.Start, start);
		_typewriterTargetCharacters = _positions.Count(page.Start, page.End);
		_contentLabel.VisibleCharacters = start;
		_isTyping = true;
		SetProcess(true);
	}

	private void RevealCurrentPage()
	{
		_isTyping = false;
		_autoRemaining = Waiting ? Timing.AutoPageMs : 0;
		if (_autoRemaining > 0 && _rhythm != null && _preferences.Motion.Fade)
			_autoRemaining += _rhythm.RemainingFadeMs;
		SetProcess(Waiting);
		_contentLabel.VisibleCharacters = _pages.Count == 0 ? 0 : _pages[_pageIndex].End;
	}

	private void Advance()
	{
		if (!Visible || !Waiting || !_owner.IsAlive(this) || PausedForReading) return;

		if (_isTyping)
		{
			_rhythm?.Finish();
			RevealCurrentPage();
			return;
		}

		if (_pageIndex + 1 < _pages.Count)
		{
			ShowPage(_pageIndex + 1);
			return;
		}

		Complete();
	}

	private void RequestSkip()
	{
		if (!Waiting || !Visible || !_owner.IsAlive(this) || PausedForReading) return;
		_isSkipping = true;
		Complete();
	}

	public void StopSkipping() => _isSkipping = false;

	private void Complete()
	{
		if (!Waiting) return;
		if (!_owner.IsAlive(this)) { ResetImmediate(); return; }
		EndInspection();
		var entry = VisibleEntry();
		if (Game.ContentRepository.Sounds.Enabled) Game.Audio.StopBoundSounds(this);
		if (_completionSource?.TrySetResult(true) == true && entry != null)
			_owner.Session.History.RecordDialogue(_owner.Generation, entry.Heading, entry.Text);
		RevealCurrentPage();
	}

	public void ResetImmediate()
	{
		var completion = _completionSource;
		_completionSource = null;
		PresentationVersion += 1;
		StopSkipping();
		HidePanel();
		completion?.TrySetCanceled();
	}

	public override void _ExitTree()
	{
		GetWindow().FocusExited -= LostFocus;
		GetWindow().FocusEntered -= RegainedFocus;
		_completionSource?.TrySetCanceled();
		_completionSource = null;
	}

	public void HidePanel()
	{
		ReadingHistoryWindow.Dismiss(this);
		_recall?.Hide();
		EndInspection();
		_line = null;
		_positions = null;
		_rhythm = null;
		_typography.Restore();
		_contentLabel.Theme = null;
		_speakerLabel.Theme = null;
		_readingSettings?.Hide();
		_completionSource?.TrySetCanceled();
		RevealCurrentPage();
		Hide();
		if (_reading != null) _contentLabel.Clear();
		_reading = null;
		_avatarBox.SetAvatarTexture(null);
	}
}
