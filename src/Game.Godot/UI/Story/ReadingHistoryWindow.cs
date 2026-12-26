using Game.Application;
using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// The child window only receives a copy of the public rows.
internal sealed partial class ReadingHistoryWindow : Window
{
	private Control _page = null!;
	private Control? _focus;
	private Game.StateOwner _owner;
	private bool _done;

	internal static bool IsOpen(Control page) =>
		page.GetNodeOrNull<ReadingHistoryWindow>("ReadingHistory")?.Visible == true;

	internal static Button Entry(Control page, Action open)
	{
		var button = new Button { Name = "Recall", FocusMode = Control.FocusModeEnum.None };
		button.Theme = JianghuTheme.ReadingTool();
		button.Shortcut = new Shortcut { Events = [new InputEventKey { Keycode = Key.F5 }] };
		button.AddThemeFontSizeOverride("font_size", 23);
		page.AddChild(button);
		button.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.TopRight);
		button.OffsetLeft = -480;
		button.OffsetRight = -226;
		button.OffsetTop = 16;
		button.OffsetBottom = 68;
		button.Pressed += open;
		return button;
	}

	internal static void Configure(Button button, bool timed)
	{
		button.Disabled = timed;
		button.Text = timed ? Game.Ui["code.readinghistorywindow_0001"] : Game.Ui["code.readinghistorywindow_0002"];
		button.TooltipText = timed ? Game.Ui["code.readinghistorywindow_0003"] : Game.Ui["code.readinghistorywindow_0004"];
		button.Show();
	}

	internal static void Open(Control page, ReadingEntry? current = null)
	{
		var session = Game.Session;
		if (!page.IsVisibleInTree() || !session.History.Enabled || session.Execution.Pending?.IsTimedChoice == true ||
			IsOpen(page) || ReadingPreferencesPanel.IsOpen(page)) return;
		var window = new ReadingHistoryWindow
		{
			Name = "ReadingHistory", Title = Game.Ui["code.readinghistorywindow_0005"], Exclusive = true, Transient = true, Visible = false,
			_page = page, _owner = Game.CaptureOwner(), _focus = page.GetViewport().GuiGetFocusOwner(), Theme = page.Theme ?? LocaleFonts.Live
		};
		page.AddChild(window);
		var rows = session.History.Snapshot().ToList();
		if (current != null) rows.Add(current);
		window.ShowRows(rows);
	}

	private void ShowRows(List<ReadingEntry> rows)
	{
		CloseRequested += Close;
		_page.VisibilityChanged += CheckPage;
		var prefs = ReadingTypography.Current;
		var paper = new PanelContainer { Theme = JianghuTheme.Create(VisualArea.Document, prefs, Game.TextLanguage) };
		AddChild(paper);
		UIRoot.Instance.Themes.Mount(paper, "history");
		paper.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var stack = new VBoxContainer();
		stack.AddThemeConstantOverride("separation", 16);
		paper.AddChild(stack);
		var top = new HBoxContainer();
		stack.AddChild(top);
		var heading = new Label { Text = Game.Ui["code.readinghistorywindow_0006"], SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		heading.ThemeTypeVariation = JianghuTheme.Heading;
		heading.AddThemeFontSizeOverride("font_size", 32);
		top.AddChild(heading);
		var back = new Button { Name = "Back", Text = Game.Ui["code.readinghistorywindow_0007"] };
		back.AddThemeFontSizeOverride("font_size", 23);
		back.Pressed += Close;
		top.AddChild(back);
		var text = new RichTextLabel
		{
			Name = "Entries", SizeFlagsVertical = Control.SizeFlags.ExpandFill, BbcodeEnabled = false,
			ScrollActive = true, SelectionEnabled = true, FocusMode = Control.FocusModeEnum.All
		};
		stack.AddChild(text);
		text.Theme = JianghuTheme.Reading(VisualArea.Document, prefs, Game.TextLanguage, "body", "history:rich-text");
		new ReadingTypography(text, "body", "history:rich-text").Apply(ReadingLayout.Body, Game.UserSettings.Reading);
		if (rows.Count == 0) text.AddText(Game.Ui["history.none"]);
		for (int i = rows.Count - 1; i >= 0; i--)
		{
			var row = rows[i];
			if (i != rows.Count - 1) text.AddText("\n\n");
			text.PushColor(new Color(DefaultVisual.Select(VisualArea.Document, prefs, Game.TextLanguage)!.Accent));
			text.AddText(row.Heading);
			text.Pop();
			text.AddText("\n" + ReadingPositions.ForDisplay(row.Text));
			if (!string.IsNullOrEmpty(row.Quote)) text.AddText(Game.Ui["history.quote"] + ReadingPositions.ForDisplay(row.Quote));
			if (!string.IsNullOrEmpty(row.Receipt)) text.AddText(Game.Ui["history.receipt"] + row.Receipt);
		}
		ReadingWindowLayout.Open(this, new(1100, 720));
		text.GrabFocus();
	}

	public override void _Input(InputEvent input)
	{
		if (input is InputEventKey { Keycode: Key.Escape, Pressed: true, Echo: false })
		{
			SetInputAsHandled();
			Close();
		}
	}

	public override void _Process(double delta) => CheckPage();
	private void CheckPage()
	{
		if (!_owner.IsAlive(_page) || !_page.IsVisibleInTree()) Close();
	}

	public override void _ExitTree() => _page.VisibilityChanged -= CheckPage;

	internal static void Dismiss(Control page) => page.GetNodeOrNull<ReadingHistoryWindow>("ReadingHistory")?.Close(false);
	private void Close() => Close(true);
	private void Close(bool restore)
	{
		if (_done) return;
		_done = true;
		Hide();
		Name = "ClosedHistory" + GetInstanceId();
		QueueFree();
		if (restore && _owner.IsAlive(_page) && IsInstanceValid(_focus) && _focus.IsVisibleInTree())
			_focus.GrabFocus();
	}
}
