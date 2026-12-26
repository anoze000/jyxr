using Game.Application;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

internal static class ReadingWindowLayout
{
	internal static void Open(Window window, Vector2I desired)
	{
		var viewport = window.GetParent().GetViewport();
		var parent = viewport as Window;
		if (!viewport.GuiEmbedSubwindows && parent?.IsEmbedded() != true)
		{
			window.PopupCenteredClamped(desired, 0.95f);
			return;
		}

		// Embedded windows use the parent's logical canvas, not the OS display size.
		var room = (Vector2I)viewport.GetVisibleRect().Size;
		var size = new Vector2I(Math.Min(desired.X, room.X * 95 / 100), Math.Min(desired.Y, room.Y * 95 / 100));
		window.Size = size;
		window.Position = (room - size) / 2 + (viewport.GuiEmbedSubwindows ? Vector2I.Zero : parent!.Position);
		window.Show();
	}
}

internal sealed partial class ReadingDocumentWindow : Window
{
	internal sealed class Host(Control owner) : IReadingDocumentHost
	{
		public ValueTask PresentDocumentAsync(ReadingDocumentPage page, CancellationToken token) =>
			PresentAsync(owner, page, token);
	}

	private sealed class Section(VBoxContainer box)
	{
		internal VBoxContainer Box { get; } = box;
		internal RichTextLabel? Body;
		internal RichTextLabel? Caption;
		internal Button? Index;
		internal TextureRect? Image;
		internal string? ImageLocale;
	}

	private readonly TaskCompletionSource _finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
	private readonly Dictionary<string, Section> _sections = [];
	private readonly List<ReadingButtonView> _views = [];
	private readonly Dictionary<RichTextLabel, ReadingTypography> _styles = [];
	private readonly Dictionary<RichTextLabel, ReadingLine> _painted = [];
	private readonly PanelContainer _paper = new() { Name = "Paper" };
	private readonly ScrollContainer _directory = new()
	{
		Name = "Directory", CustomMinimumSize = new(233, 0), FollowFocus = true,
		HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
	};
	private readonly VBoxContainer _index = new() { Name = "Contents", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
	private readonly Button _previous = new() { Name = "Previous" };
	private readonly Button _next = new() { Name = "Next" };
	private readonly Label _position = new() { Name = "Position", HorizontalAlignment = HorizontalAlignment.Center,
		CustomMinimumSize = new(108, 0), VerticalAlignment = VerticalAlignment.Center };
	private long _skin;
	private readonly VBoxContainer _content = new() { Name = "Content", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
	private readonly ScrollContainer _scroll = new()
	{
		Name = "Scroll", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
		HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled
	};
	private readonly Button _back = new() { Name = "Back", Text = Game.Ui["code.readingdocumentwindow_0001"] };
	private readonly Label _notice = new() { Name = "Notice", ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
	private readonly ColorRect _shield = new() { Name = "Prompt", Visible = false, Color = new("101816cf") };
	private readonly Button _cancel = new() { Name = "Cancel", Text = Game.Ui["code.readingdocumentwindow_0002"] };
	private Control _origin = null!;
	private ReadingDocumentPage _page = null!;
	private ReadingButtonPage _actions = null!;
	private ReadingInspectorView _inspector = null!;
	private RichTextLabel _heading = null!;
	private ReadingPreferences _preferences = null!;
	private string _locale = "";
	private Control? _focus;
	private double _refresh;
	private int _layout;
	private Control? _readingAnchor;
	private int _readingOffset;
	private bool _done;

	internal static async ValueTask PresentAsync(Control owner, ReadingDocumentPage page, CancellationToken token)
	{
		token.ThrowIfCancellationRequested();
		var window = new ReadingDocumentWindow
		{
			Name = "ReadingDocument", Title = Game.Ui["code.readingdocumentwindow_0003"], Exclusive = true, Transient = true,
			Visible = false, GuiEmbedSubwindows = owner.GetViewport().GuiEmbedSubwindows,
			_origin = owner, _page = page, Theme = owner.Theme ?? LocaleFonts.Live
		};
		var focus = owner.GetViewport().GuiGetFocusOwner();
		var state = Game.CaptureOwner();
		owner.AddChild(window);
		try
		{
			window.Build();
			ReadingWindowLayout.Open(window, new(1390, 900));
			window._back.GrabFocus();
			await window._finished.Task.WaitAsync(token);
		}
		finally
		{
			if (IsInstanceValid(window)) window.Finish();
			if (state.IsAlive(owner) && IsInstanceValid(focus) && focus.IsVisibleInTree()) focus.GrabFocus();
		}
	}

	private static StyleBoxFlat Surface(string color, int margin)
	{
		var surface = new StyleBoxFlat { BgColor = new Color(color), BorderColor = new Color("ad9464") };
		surface.SetBorderWidthAll(1);
		surface.SetContentMarginAll(margin);
		return surface;
	}

	private void Build()
	{
		CloseRequested += Back;
		_paper.Theme = JianghuTheme.Create(VisualArea.Document, ReadingTypography.Current, Game.TextLanguage);
		AddChild(_paper);
		UIRoot.Instance.Themes.Mount(_paper, "document");
		_paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		_paper.AddChild(stack);
		stack.AddThemeConstantOverride("separation", 14);
		stack.AddChild(new Control { CustomMinimumSize = new(0, 40) });
		var header = new HBoxContainer();
		stack.AddChild(header);
		_heading = Text(header, "Heading", 42, ReadingLayout.Label);
		_heading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_heading.FitContent = false;
		_heading.ScrollActive = true;
		_heading.CustomMinimumSize = new(0, 86);
		_heading.VerticalAlignment = VerticalAlignment.Center;
		_back.AddThemeFontSizeOverride("font_size", 22);
		_back.Pressed += Back;
		header.AddChild(_back);
		stack.AddChild(new ColorRect { Color = new("946B43"), CustomMinimumSize = new(0, 2) });
		var leaves = new HBoxContainer { SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		stack.AddChild(leaves);
		leaves.AddChild(_directory);
		_directory.AddChild(_index);
		var rule = new ColorRect { Color = new("946B43"), CustomMinimumSize = new(2, 0) };
		leaves.AddChild(rule);
		_scroll.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
		_scroll.FollowFocus = true;
		leaves.AddChild(_scroll);
		void Columns() => rule.Visible = _directory.Visible = Size.X >= 950;
		SizeChanged += Columns;
		Columns();
		_content.AddThemeConstantOverride("separation", 18);
		_scroll.AddChild(_content);
		var footer = new HBoxContainer();
		footer.AddThemeConstantOverride("separation", 6);
		stack.AddChild(footer);
		_previous.Pressed += () => Turn(false);
		_next.Pressed += () => Turn(true);
		footer.AddChild(_previous);
		footer.AddChild(_position);
		footer.AddChild(_next);
		_previous.AddThemeFontSizeOverride("font_size", 22);
		_next.AddThemeFontSizeOverride("font_size", 22);
		_position.AddThemeFontSizeOverride("font_size", 21);
		_scroll.GetVScrollBar().Changed += IndexPage;
		_scroll.GetVScrollBar().ValueChanged += _ =>
		{
			IndexPage();
			RememberPosition();
		};
		_notice.AddThemeFontSizeOverride("font_size", 19);
		_notice.Text = Game.Ui["code.readingdocumentwindow_0004"];
		footer.AddChild(_notice);
		if (_page.Context == ReadingContext.Game && Game.Session.History.Enabled)
			Tool(footer, "Recall", Game.Ui["code.readinghistorywindow_0002"], () => ReadingHistoryWindow.Open(_paper));
		Tool(footer, "RuntimeLanguageButton", Game.Display.Ui("language.runtime"), () => ModLauncher.LanguageWindow.OpenRuntime(_paper));
		Tool(footer, "Preferences", Game.Ui["code.readingpreferencespanel_0002"], () => ReadingPreferencesPanel.Open(_paper));

		_inspector = ReadingInspectorView.Attach(_paper, () => !_done && _page.IsCurrent);
		_actions = _page.AttachActions(Prompts());
		Game.OnLanguageChanged(this, () =>
		{
			if (_done || !_page.IsCurrent) return;
			foreach (var view in _views) view.CancelForInspection();
			Title = Game.Ui["code.readingdocumentwindow_0003"];
			_back.Text = Game.Ui["code.readingdocumentwindow_0001"];
			_notice.Text = Game.Ui["code.readingdocumentwindow_0004"];
			_cancel.Text = Game.Ui["code.readingdocumentwindow_0002"];
			_cancel.GetNode<Button>("../Yes").Text = Game.Ui["code.readingdocumentwindow_0007"];
			_cancel.GetNode<Button>("../No").Text = Game.Ui["code.readingdocumentwindow_0008"];
			if (footer.GetNodeOrNull<Button>("Recall") is { } recall) recall.Text = "　" + Game.Ui["code.readinghistorywindow_0002"] + "　";
			footer.GetNode<Button>("Preferences").Text = "　" + Game.Ui["code.readingpreferencespanel_0002"] + "　";
			footer.GetNode<Button>("RuntimeLanguageButton").Text = "　" + Game.Display.Ui("language.runtime") + "　";
			if (!_actions.Busy) Refresh();
		});
		foreach (var block in _page.Definition.Blocks) Mount(block);
		_page.Changed += Changed;
		_actions.Changed += Busy;
		Refresh();
	}

	private void Tool(Control parent, string key, string name, Action open)
	{
		var button = new Button { Name = key, Text = "　" + name + "　" };
		button.AddThemeFontSizeOverride("font_size", 20);
		button.Pressed += () => { if (!_done && !_actions.Busy) open(); };
		parent.AddChild(button);
	}

	private ReadingButtonPrompts Prompts()
	{
		AddChild(_shield);
		_shield.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var panel = new PanelContainer();
		panel.AddThemeStyleboxOverride("panel", Surface("20332f", 26));
		_shield.AddChild(panel);
		panel.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		panel.AnchorLeft = .10f;
		panel.AnchorRight = .90f;
		panel.AnchorTop = .22f;
		panel.AnchorBottom = .78f;
		var stack = new VBoxContainer();
		panel.AddChild(stack);
		var text = new RichTextLabel { Name = "Question", SizeFlagsVertical = Control.SizeFlags.ExpandFill };
		text.AddThemeFontSizeOverride("normal_font_size", 26);
		stack.AddChild(text);
		var bar = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		stack.AddChild(bar);
		var yes = new Button { Name = "Yes", Text = Game.Ui["code.readingdocumentwindow_0007"] };
		var no = new Button { Name = "No", Text = Game.Ui["code.readingdocumentwindow_0008"] };
		foreach (var button in new[] { yes, no, _cancel })
		{
			button.CustomMinimumSize = new(138, 48);
			button.AddThemeFontSizeOverride("font_size", 23);
			bar.AddChild(button);
		}
		return new(_shield, text, yes, no, _cancel, inspection: true);
	}

	private RichTextLabel Text(Control parent, string name, int size = 34, ReadingLayout layout = ReadingLayout.Body)
	{
		var text = new RichTextLabel
		{
			Name = name, FitContent = true, ScrollActive = false, SelectionEnabled = true,
			MouseFilter = Control.MouseFilterEnum.Pass, AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		parent.AddChild(text);
		if (name == "Body") UIRoot.Instance.Themes.Identify(text, "rich-text", "document.body");
		foreach (string face in new[] { "normal", "bold", "italics", "bold_italics" })
			text.AddThemeFontSizeOverride(face + "_font_size", size);
		var style = new ReadingTypography(text, layout == ReadingLayout.Body ? "document" : null, "document.body");
		style.Apply(layout, ReadingTypography.Current);
		_styles.Add(text, style);
		return text;
	}

	private void Mount(DocumentBlock block)
	{
		var box = new VBoxContainer { Name = "Part_" + block.Id.Replace('.', '_') };
		box.SetMeta("part", block.Id);
		_content.AddChild(box);
		var row = _sections[block.Id] = new(box);
		Control parent = box;
		if (block.Kind == DocumentKind.Quote)
		{
			var frame = new PanelContainer();
			var paper = Surface("00000000", 18);
			paper.BorderColor = new Color("987044");
			paper.BorderWidthLeft = 5;
			frame.AddThemeStyleboxOverride("panel", paper);
			box.AddChild(frame);
			parent = frame;
		}
		if (block.Kind == DocumentKind.Illustration)
		{
			row.Image = new TextureRect
			{
				Name = "Plate", ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered,
				MouseFilter = Control.MouseFilterEnum.Ignore, CustomMinimumSize = new(0, 230)
			};
			box.AddChild(row.Image);
		}
		if (block.Kind is DocumentKind.Action or DocumentKind.Note)
		{
			var bar = new HBoxContainer();
			box.AddChild(bar);
			var button = new Button { Name = "Action", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
			bar.AddChild(button);
			// Caption is a separate rich label. Do not put dark hover ink under it.
			foreach (var state in new[] { "hover", "pressed", "hover_pressed" })
			{
				var hover = Surface("96734020", 6);
				button.AddThemeStyleboxOverride(state, hover);
			}
			var caption = row.Caption = Text(button, "Caption", 23, ReadingLayout.Label);
			caption.SelectionEnabled = false;
			caption.MouseFilter = Control.MouseFilterEnum.Ignore;
			caption.HorizontalAlignment = HorizontalAlignment.Center;
			caption.VerticalAlignment = VerticalAlignment.Center;
			caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
			caption.OffsetLeft = 12;
			caption.OffsetRight = -12;
			button.CustomMinimumSize = new(0, 54);
			caption.MinimumSizeChanged += () => button.CustomMinimumSize = new(0, Math.Max(54, caption.GetContentHeight() + 16));
			if (block.Button is { } key)
			{
				var help = new Button { Text = "？", Name = "Help", CustomMinimumSize = new(56, 0) };
				bar.AddChild(help);
				button.ButtonDown += () => _focus = button;
				var view = new ReadingButtonView(_actions, key, box, button, caption, help, _inspector);
				_views.Add(view);
				view.Finished += result =>
				{
					if (_done || !_page.IsCurrent) return;
					_notice.Text = result.Status switch
					{
						ButtonStatus.Timeout => Game.Ui["code.readingdocumentwindow_0010"],
						ButtonStatus.Stale => Game.Ui["code.readingdocumentwindow_0011"],
						ButtonStatus.Cancelled => Game.Ui["code.readingdocumentwindow_0012"],
						ButtonStatus.Failed => Game.Ui["code.readingdocumentwindow_0013"],
						_ => _notice.Text
					};
				};
				return;
			}
			button.Pressed += () => { if (!_done && !_actions.Busy) _page.Toggle(block.Id); };
		}
		row.Body = Text(parent, "Body");
		if (row.Image != null) row.Body.HorizontalAlignment = HorizontalAlignment.Center;
	}

	private void Busy()
	{
		if (_done || !_page.IsCurrent) return;
		_inspector.Visible = !_actions.Busy;
		if (!_actions.Busy && IsInstanceValid(_focus) && _focus.IsVisibleInTree() && _focus.FocusMode != Control.FocusModeEnum.None)
			_focus.GrabFocus();
	}

	private void Changed()
	{
		if (_done) return;
		if (!_page.IsCurrent) { Finish(); return; }
		Refresh();
	}

	private void Paint(RichTextLabel label, IReadingText? text, string key, bool force,
		ReadingLayout layout = ReadingLayout.Body, string prefix = "")
	{
		label.Visible = text != null;
		if (text == null)
		{
			if (_painted.Remove(label))
			{
				_inspector.Remove(label);
				label.Clear();
			}
			return;
		}
		var line = ReadingTextView.Render(label, text, layout);
		if (prefix != "") line = line with { Runs = [new(prefix, ReadingStyle.Emphasis), .. line.Runs] };
		if (!force && _painted.TryGetValue(label, out var old) && line.Runs.SequenceEqual(old.Runs)) return;
		_inspector.Remove(label);
		_painted[label] = line;
		var painted = ReadingTextView.Paint(label, line);
		if (label.MouseFilter != Control.MouseFilterEnum.Ignore && painted.Runs.Any(r => r.Inspection != null))
			_inspector.BindText(label, painted, () => _page.Inspect(key));
	}

	private void RememberPosition()
	{
		if (_done) return;
		_readingAnchor = _sections.Values.Select(s => s.Box).FirstOrDefault(b =>
			b.Visible && b.Position.Y + b.Size.Y > _scroll.ScrollVertical);
		_readingOffset = _scroll.ScrollVertical - (int)(_readingAnchor?.Position.Y ?? 0);
	}

	private void Refresh()
	{
		var locale = Game.TextLanguage;
		var prefs = ReadingTypography.Current;
		bool force = prefs != _preferences || _locale != locale || _skin != UIRoot.Instance.Themes.Revision;
		var updates = _page.Refresh(force, locale);
		// A live skin can change label heights before this window's refresh tick.
		// Keep the last user scroll position in section coordinates.
		if (_readingAnchor == null || !_readingAnchor.Visible) RememberPosition();
		var anchor = _readingAnchor;
		int offset = _readingOffset;
		bool layoutChanged = force || updates.Count > 0;
		if (force)
		{
			_locale = locale;
			_preferences = prefs;
			_skin = UIRoot.Instance.Themes.Revision;
			_paper.Theme = JianghuTheme.Create(VisualArea.Document, prefs, locale);
			_previous.Text = Game.Ui["page.previous"];
			_next.Text = Game.Ui["page.next"];
			foreach (var (label, style) in _styles)
			{
				style.Restore();
				label.Theme = JianghuTheme.Reading(VisualArea.Document, prefs, locale,
					label.Name == "Caption" ? "option" : "document", "document.body", label == _heading);
				style.Apply(label == _heading || label.Name == "Caption" ? ReadingLayout.Label : ReadingLayout.Body, prefs);
			}
		}
		if (!_actions.Busy)
		{
			foreach (var view in _views)
			{
				var before = view.State;
				var caption = view.Caption;
				view.Refresh();
				var after = view.State;
				layoutChanged |= before.Visible != after.Visible || before.Hint?.Trigger != after.Hint?.Trigger ||
					caption != view.Caption;
			}
		}
		if (!layoutChanged) return;
		foreach (var change in updates)
		{
			if (change.Id == "")
			{
				Paint(_heading, change.Body, _page.Definition.Title, force, ReadingLayout.Label);
				continue;
			}
			var part = _page.Definition.Blocks.First(b => b.Id == change.Id);
			var row = _sections[change.Id];
			row.Box.Visible = change.Visible;
			if (row.Image != null && change.Visible && row.ImageLocale != locale)
			{
				row.ImageLocale = locale;
				row.Image.Texture = AssetResolver.LoadTexture(part.Image);
				row.Image.Visible = row.Image.Texture != null;
			}
			if (row.Caption != null)
				Paint(row.Caption, change.Label, part.Label!, force, ReadingLayout.Label, change.Body == null ? "＋　" : "−　");
			Paint(row.Body!, change.Body, part.Text ?? part.Reminder!, force);
			if (!force && part.After != null && change.Visible) _notice.Text = Game.Ui["code.readingdocumentwindow_0016"];
		}
		Contents();
		if (anchor != null) _ = RestoreAnchor(anchor, offset, ++_layout);
		else RememberPosition();
	}

	private void Contents()
	{
		int number = 0;
		foreach (var section in _sections.Values)
		{
			// Only quote the already painted, public text. Never resolve a hidden branch for the index.
			var text = section.Box.Visible ? (section.Caption ?? section.Body)?.GetParsedText().Trim() : null;
			if (string.IsNullOrEmpty(text))
			{
				section.Index?.Hide();
				continue;
			}
			if (section.Index == null)
			{
				var entry = section.Index = new Button
				{
					ClipText = true, Alignment = HorizontalAlignment.Left, CustomMinimumSize = new(0, 56),
					TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis
				};
				entry.AddThemeFontSizeOverride("font_size", 23);
				entry.Pressed += () =>
				{
					if (_done || _actions.Busy || !section.Box.Visible) return;
					_layout++;
					_scroll.ScrollVertical = (int)section.Box.Position.Y;
				};
				_index.AddChild(entry);
			}
			_index.MoveChild(section.Index, number);
			section.Index.Show();
			var first = text.Split('\n', 2)[0];
			var prefix = new System.Globalization.StringInfo(first);
			section.Index.Text = $"{++number:00}　" + (prefix.LengthInTextElements > 10
				? prefix.SubstringByTextElements(0, 10) + "…" : first);
		}
	}

	private void Turn(bool forward)
	{
		if (_done || _actions.Busy) return;
		_layout++;
		var bar = _scroll.GetVScrollBar();
		_scroll.ScrollVertical = StoryReadingLayout.Turn(_scroll.ScrollVertical,
			(int)bar.MaxValue, (int)bar.Page, forward);
	}

	private void IndexPage()
	{
		if (_done || !_position.IsInsideTree()) return;
		var bar = _scroll.GetVScrollBar();
		var (current, total) = StoryReadingLayout.Leaves(_scroll.ScrollVertical,
			(int)bar.MaxValue, (int)bar.Page);
		_position.Text = $"{current} / {total}";
		_previous.Disabled = bar.Value <= 0;
		_next.Disabled = bar.Value + bar.Page >= bar.MaxValue;
		_notice.TooltipText = _notice.Text;
	}

	private async Task RestoreAnchor(Control anchor, int offset, int layout)
	{
		// Containers settle from the innermost label outwards.
		var tree = GetTree();
		await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
		if (!IsInstanceValid(this) || _done || !IsInsideTree()) return;
		await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
		if (!IsInstanceValid(this) || _done || !IsInsideTree() || layout != _layout ||
			!IsInstanceValid(anchor) || !anchor.Visible) return;
		_scroll.ScrollVertical = Math.Max(0, (int)anchor.Position.Y + offset);
		RememberPosition();
	}

	private void Back()
	{
		if (_shield.Visible) _cancel.EmitSignal(BaseButton.SignalName.Pressed);
		else Finish();
	}

	public override void _Input(InputEvent input)
	{
		if (input is InputEventMouseButton { Pressed: true } && !_done) _layout++;
		if (_done || input is not InputEventKey { Pressed: true } key) return;
		if (key.Keycode == Key.F8 && !key.Echo && !_actions.Busy)
		{
			SetInputAsHandled();
			ModLauncher.LanguageWindow.OpenRuntime(_paper);
			return;
		}
		if (_inspector.Reading) return;
		if (key.Keycode == Key.Escape)
		{
			SetInputAsHandled();
			if (!key.Echo) Back();
		}
		else if (!_shield.Visible && key.Keycode is Key.Pageup or Key.Pagedown or Key.Home or Key.End)
		{
			SetInputAsHandled();
			if (key.Keycode is Key.Pageup or Key.Pagedown) Turn(key.Keycode == Key.Pagedown);
			else
			{
				_layout++;
				_scroll.ScrollVertical = key.Keycode == Key.Home ? 0 : (int)_scroll.GetVScrollBar().MaxValue;
			}
		}
	}

	public override void _Process(double delta)
	{
		if (_done) return;
		if (!_page.IsCurrent || !_origin.IsVisibleInTree()) { Finish(); return; }
		if (_actions.Busy || ReadingPreferencesPanel.IsOpen(_paper) || ReadingHistoryWindow.IsOpen(_paper) ||
			(_refresh -= delta) > 0) return;
		_refresh = .18;
		Refresh();
	}

	private void Finish()
	{
		if (_done) return;
		_done = true;
		_page.Changed -= Changed;
		if (_actions != null) _actions.Changed -= Busy;
		foreach (var view in _views) view.Dispose();
		_page.Close();
		if (IsInsideTree())
		{
			Hide();
			Name = "Retired" + GetInstanceId();
			QueueFree();
		}
		_finished.TrySetResult();
	}

	public override void _ExitTree()
	{
		if (!_done)
		{
			_done = true;
			_page.Changed -= Changed;
			_page.Close();
			_finished.TrySetCanceled();
		}
	}
}
