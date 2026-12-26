using Game.Application.Formatters;
using Game.Core.Definitions;
using Godot;

namespace Game.Godot.UI;

// Display-only information. No item, skill or navigation command is attached to a row.
internal sealed partial class InfoPanel : PanelContainer
{
	private readonly InfoCursor _cursor = new();
	private readonly Button[] _choices = new Button[InfoCursor.PageSize];
	private readonly Label _count = new() { HorizontalAlignment = HorizontalAlignment.Center };
	private readonly Label _detail = new() { AutowrapMode = TextServer.AutowrapMode.WordSmart,
		SizeFlagsHorizontal = SizeFlags.ExpandFill, MouseFilter = MouseFilterEnum.Ignore };
	private readonly ScrollContainer _scroll = new() { HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled };
	private readonly Button _previous = MakeButton(Game.Ui["page.previous"]);
	private readonly Button _next = MakeButton(Game.Ui["page.next"]);
	private ReadingInspectorView? _inspector;
	private RuleTextView? _binding;
	private Func<InfoPanelFormatter, IReadOnlyList<InfoRow>>? _read;
	private Game.StateOwner _owner;
	private Presentation.Reading.ReadingPreferences? _reading;
	internal InfoCursor Cursor => _cursor;

	private static Button MakeButton(string text)
	{
		var button = new Button { Text = text, CustomMinimumSize = new Vector2(114, 48) };
		button.AddThemeFontSizeOverride("font_size", 25);
		return button;
	}

	public static Button Switch(Control parent, string title, float x, float y, Action pressed)
	{
		var button = MakeButton(title);
		button.Name = "InfoSwitch";
		button.Position = new Vector2(x, y);
		button.Size = new Vector2(180, 58);
		button.Pressed += () =>
		{
			if (button.IsVisibleInTree() && !button.IsQueuedForDeletion()) pressed();
		};
		parent.AddChild(button);
		return button;
	}

	public override void _Ready()
	{
		Name = "InfoPanel";
		void Paper() => Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Journal, _reading = ReadingTypography.Current, Game.TextLanguage);
		Paper();
		Game.OnLanguageChanged(this, () =>
		{
			Paper();
			_previous.Text = Game.Ui["page.previous"];
			_next.Text = Game.Ui["page.next"];
			Paint(false);
		});
		var columns = new HBoxContainer();
		columns.AddThemeConstantOverride("separation", 24);
		AddChild(columns);
		var list = new VBoxContainer { SizeFlagsHorizontal = SizeFlags.ExpandFill };
		list.AddThemeConstantOverride("separation", 6);
		columns.AddChild(list);
		for (int i = 0; i < _choices.Length; i++)
		{
			int index = i;
			var button = MakeButton("");
			button.Name = $"Choice{i}";
			button.Alignment = HorizontalAlignment.Left;
			button.ClipText = true;
			button.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			button.CustomMinimumSize = new(114, 63);
			button.Pressed += () => Choose(index);
			_choices[i] = button;
			list.AddChild(button);
		}
		var nav = new HBoxContainer();
		list.AddChild(new Control { SizeFlagsVertical = SizeFlags.ExpandFill });
		list.AddChild(nav);
		_previous.Name = "Previous";
		_next.Name = "Next";
		_previous.Pressed += () => TurnPage(-1);
		_next.Pressed += () => TurnPage(1);
		_count.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		_count.AddThemeFontSizeOverride("font_size", 22);
		_count.ThemeTypeVariation = JianghuTheme.Number;
		nav.AddChild(_previous);
		nav.AddChild(_count);
		nav.AddChild(_next);
		_scroll.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		columns.AddChild(_scroll);
		_detail.Name = "Explanation";
		_scroll.AddChild(_detail);
		VisibilityChanged += OnVisibility;
		TreeExiting += () => { _binding?.Dispose(); _binding = null; };
		Paint(false);
	}

	public override void _Process(double delta)
	{
		if (IsVisibleInTree() && _reading != ReadingTypography.Current)
			Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Journal, _reading = ReadingTypography.Current, Game.TextLanguage);
	}

	internal void Bind(Func<InfoPanelFormatter, IReadOnlyList<InfoRow>> read, bool reset = false)
	{
		_binding?.Dispose();
		_binding = null;
		_owner = Game.CaptureOwner();
		_read = read;
		if (reset) { _cursor.Replace([]); Paint(false); }
		OnVisibility();
	}

	private void OnVisibility()
	{
		_inspector?.Detach();
		_inspector = null;
		_binding?.Dispose();
		_binding = null;
		if (_read == null || !IsVisibleInTree() || !_owner.IsAlive(this)) return;
		_binding = new RuleTextView(this, Refresh);
	}

	private void Refresh(RuleTextFormatter text)
	{
		if (_read == null || !_owner.IsAlive(this)) return;
		var before = _cursor.Current?.Identity;
		var focused = _choices.Any(b => b.HasFocus());
		var rows = _read(new InfoPanelFormatter(Game.State, Game.ContentRepository, text));
		bool inspectable = rows.Any(r => r.InspectionPackage != null);
		if (!inspectable && _inspector != null)
		{
			_inspector.Detach();
			_inspector = null;
		}
		// A reopened panel has new input bindings even when its data is unchanged.
		bool attach = inspectable && _inspector == null;
		if (attach) _inspector = ReadingInspectorView.Attach(this, () => CanNavigate);
		if (_cursor.Replace(rows) || attach)
		{
			if (before != _cursor.Current?.Identity) _scroll.ScrollVertical = 0;
			Paint(focused);
		}
	}

	private bool CanNavigate => IsVisibleInTree() && _owner.IsAlive(this) && _binding?.IsCurrent == true;

	private void Choose(int index)
	{
		if (!CanNavigate || _cursor.Visible.ElementAtOrDefault(index) is not { } row) return;
		Refresh(RuleTextView.Formatter(this));
		if (!_cursor.Select(row.Identity)) return;
		_scroll.ScrollVertical = 0;
		Paint(true);
	}

	private void TurnPage(int delta)
	{
		if (!CanNavigate) return;
		Refresh(RuleTextView.Formatter(this));
		if (!_cursor.Move(delta)) return;
		_scroll.ScrollVertical = 0;
		Paint(true);
	}

	private void Paint(bool focus)
	{
		var visible = _cursor.Visible.ToArray();
		for (int i = 0; i < _choices.Length; i++)
		{
			var button = _choices[i];
			button.Visible = i < visible.Length;
			if (!button.Visible) { _inspector?.Remove(button); continue; }
			var row = visible[i];
			bool selected = _cursor.Current?.Identity == row.Identity;
			button.Text = (selected ? "◆  " : "    ") + row.Text.Replace('\n', ' ');
			button.TooltipText = row.InspectionPackage == null ? row.Text : "";
			if (_inspector != null && row.InspectionPackage is { } package)
			{
				var identity = row.Identity;
				var frame = Game.Session.Conditions.Capture(ReadingContext.Game);
				_inspector.BindControl(button, new(new(package, "info", identity.Line), identity,
					row.InspectionTitle ?? row.Text, new(Panel: true), () => CanNavigate ?
						frame.InspectRow(identity, () => _cursor.Rows) : null), false);
			}
			else _inspector?.Remove(button);
			UIRoot.Instance.Themes.Restyle(button, () => button.AddThemeColorOverride("font_color", selected ? new Color("f4cf82") : Colors.White));
			if (focus && selected) button.GrabFocus();
		}
		_count.Text = Game.Ui["code.infopanel_0004", _cursor.Page, _cursor.Pages];
		_previous.Disabled = _cursor.Page <= 1;
		_next.Disabled = _cursor.Page >= _cursor.Pages;
		_detail.Text = _cursor.Current?.Detail ?? Game.Ui["code.infopanel_0005"];
	}
}
