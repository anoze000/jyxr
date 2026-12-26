using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

// The page owns one inspector. Nothing is installed on the global input map.
internal sealed partial class ReadingInspectorView : CanvasLayer
{
	internal ReadingInspector State { get; } = new();
	internal float HeaderHeight => _entry.GetCombinedMinimumSize().Y + 14;
	internal bool Reading => !_closed && (State.Continuous || State.Layers.Count > 0);
	private Control _page = null!;
	private Func<bool> _current = null!;
	private Func<bool>? _available;
	private bool _closed, _swallowUp, _keyboard, _lostFocus;
	private double _refresh;
	private ReadingPreferences _preferences = ReadingPreferences.Default;
	private long _revision;

	private void Configure()
	{
		var next = ReadingTypography.Current;
		var revision = UIRoot.Instance.Themes.Revision;
		if (next == _preferences && revision == _revision) return;
		bool reflow = revision != _revision || next.Hint != _preferences.Hint || next.Palette != _preferences.Palette ||
			next.Motion != _preferences.Motion || next.ReadableFont != _preferences.ReadableFont;
		_revision = revision;
		_preferences = next;
		if (reflow)
		{
			foreach (var card in _cards)
			{
				StyleCard(card);
				card.Drawn = null;
			}
			_viewportSize = Vector2.Zero;
		}
		State.Configure(next);
	}
	private readonly HashSet<Key> _keys = [];
	private readonly Button _entry = new() { Name = "Inspect", FocusMode = Control.FocusModeEnum.None };
	private readonly Label _status = new() { MouseFilter = Control.MouseFilterEnum.Ignore, ClipText = true };
	private readonly Label _pointer = new() { Text = "?", MouseFilter = Control.MouseFilterEnum.Ignore, Visible = false };
	private Vector2 _mouse;

	internal static ReadingInspectorView Attach(Control page, Func<bool> current, Func<bool>? available = null)
	{
		var view = new ReadingInspectorView { _page = page, _current = current, Layer = 110, Name = "ReadingInspector" };
		view._available = available;
		page.AddChild(view);
		return view;
	}

	public override void _Ready()
	{
		ChildEnteredTree += LocaleFonts.Attach;
		_entry.Theme = JianghuTheme.ReadingTool();
		AddChild(_entry);
		_entry.AddThemeFontSizeOverride("font_size", 22);
		UIRoot.Instance.Themes.Mount(_entry, "inspector");
		AddChild(_status);
		AddChild(_pointer);
		_status.AddThemeColorOverride("font_color", new Color("ffdf98"));
		_pointer.AddThemeColorOverride("font_color", new Color("ffdf98"));
		_pointer.AddThemeFontSizeOverride("font_size", 24);
		foreach (var label in new[] { _status, _pointer })
		{
			label.AddThemeColorOverride("font_outline_color", Colors.Black);
			label.AddThemeConstantOverride("outline_size", 6);
		}
		Configure();
		Game.OnLanguageChanged(this, Clear);
		_entry.Pressed += Switch;
		_page.VisibilityChanged += Visibility;
		GetWindow().FocusExited += LostFocus;
		GetWindow().FocusEntered += RegainedFocus;
		Visibility();
	}

	private void Visibility()
	{
		Visible = _page.IsVisibleInTree() && _available?.Invoke() != false;
		if (!Visible) Clear();
		else Render();
	}

	private void LostFocus()
	{
		_lostFocus = true;
		Clear();
	}

	private void RegainedFocus() => _lostFocus = false;

	private void Clear()
	{
		foreach (var cancel in _cancelPress) cancel();
		State.Reset();
		_hot.Clear();
		_selected = null;
		_returnFocus = null;
		_swallowUp = false;
		_keys.Clear();
		if (!_closed && IsInsideTree()) Render();
	}

	internal void Detach()
	{
		if (_closed) return;
		_closed = true;
		SetProcessInput(false);
		SetProcess(false);
		Clear();
		Hide();
		DisconnectSources();
		QueueFree();
	}

	private void DisconnectSources()
	{
		_page.VisibilityChanged -= Visibility;
		GetWindow().FocusExited -= LostFocus;
		GetWindow().FocusEntered -= RegainedFocus;
		foreach (var disconnect in _disconnect) disconnect();
		foreach (var detach in _unbind.Values) detach();
		_disconnect.Clear();
		_unbind.Clear();
		_links.Clear();
	}

	public override void _ExitTree()
	{
		ChildEnteredTree -= LocaleFonts.Attach;
		if (_closed) return;
		_closed = true;
		DisconnectSources();
	}

	private void Switch()
	{
		foreach (var cancel in _cancelPress) cancel();
		_selected = null;
		State.ToggleMode();
		Render();
	}

	private Card? Containing(Control? control) =>
		control == null ? null : _cards.Find(c => c.Box == control || c.Box.IsAncestorOf(control));

	public override void _Process(double delta)
	{
		if (_closed) return;
		if (_available != null && Visible != (_page.IsVisibleInTree() && _available())) Visibility();
		if (!Visible) return;
		if (!_current()) { Detach(); return; }
		if (_lostFocus || ReadingPreferencesPanel.IsOpen(_page) || ReadingHistoryWindow.IsOpen(_page)) return;
		Configure();
		var hovered = GetViewport().GuiGetHoveredControl();
		var link = _keyboard ? null : Find(hovered);
		State.Hover(link?.Target);
		if (State.Layers.Count > 0 && (_refresh -= delta) <= 0)
		{
			State.Refresh();
			_refresh = 0.10;
		}
		State.Advance(delta * 1000, Containing(hovered)?.Layer);
		Render();
	}

	private Link? Current(Control? hovered, Control? focus) =>
		_selected ?? (_keyboard ? Find(focus) : Find(hovered)) ??
		(Containing(hovered) ?? _cards.LastOrDefault())?.Origin ?? Find(focus);

	public override void _Input(InputEvent input)
	{
		if (_closed || !Visible || _available?.Invoke() == false) return;
		if (!_current()) { Detach(); return; }
		if (_lostFocus || ReadingPreferencesPanel.IsOpen(_page) || ReadingHistoryWindow.IsOpen(_page)) return;
		Configure();
		var vp = GetViewport();
		var focus = vp.GuiGetFocusOwner();
		var hovered = vp.GuiGetHoveredControl();
		var card = Containing(hovered);
		if (input is InputEventMouseMotion motion)
		{
			_mouse = motion.Position;
			_pointer.Position = _mouse + new Vector2(14, 4);
			_keyboard = false;
			_selected = null;
			return;
		}
		if (input is InputEventMouseButton mouse)
		{
			_mouse = mouse.Position;
			_keyboard = false;
			if (mouse.ButtonIndex is MouseButton.WheelDown or MouseButton.WheelUp)
			{
				_hot.Clear();
				State.Scroll(card?.Layer);
				Render();
				return;
			}
			if (mouse.ButtonIndex == MouseButton.Left && _swallowUp && !mouse.Pressed)
			{
				_swallowUp = false;
				vp.SetInputAsHandled();
				return;
			}
			if (hovered == _entry || card != null && hovered is BaseButton or ScrollBar) return;
			var link = Find(hovered);
			if (mouse.ButtonIndex == MouseButton.Left && mouse.Pressed &&
				(link?.Clickable == true || State.Continuous))
			{
				_swallowUp = true;
				Inspect(link);
				vp.SetInputAsHandled();
			}
			else if (State.Continuous || card != null) vp.SetInputAsHandled();
			return;
		}
		if (focus is LineEdit or TextEdit) return;
		if (input is InputEventKey key)
		{
			var code = key.Keycode;
			if (!key.Pressed && _keys.Remove(code) || key.Echo && _keys.Contains(code))
			{
				vp.SetInputAsHandled();
				return;
			}
			if (key.Pressed && !key.Echo && !key.CtrlPressed && !key.AltPressed && !key.MetaPressed)
			{
				var gesture = code is >= Key.A and <= Key.Z
					? _preferences.Match((char)code, key.ShiftPressed) : InspectionGesture.None;
				if (gesture == InspectionGesture.Continuous) Switch();
				else if (gesture == InspectionGesture.Pin)
				{
					var target = Current(hovered, focus);
					if (target == null && !State.Continuous) return;
					Inspect(target, true);
				}
				else if (code == Key.Escape && Reading)
				{
					State.Back();
					Render();
					// Once the final card is dismissed, Enter belongs to the page again.
					if (!Reading) _selected = null;
				}
				else if (code == Key.Tab && (Reading || _links.Any(l => l.Index >= 0 && l.Available)))
				{
					_keyboard = true;
					Navigate(key.ShiftPressed);
					Render();
				}
				else if (code is Key.Enter or Key.KpEnter or Key.Space && (State.Continuous || _selected != null))
					Inspect(Current(hovered, focus));
				else if (code is Key.Up or Key.Down or Key.Pageup or Key.Pagedown && _cards.Count > 0)
				{
					var bar = _cards[^1].Text.GetVScrollBar();
					bar.Value += (code is Key.Up or Key.Pageup ? -1 : 1) *
						(code is Key.Pageup or Key.Pagedown ? bar.Page : 36);
				}
				else if (!State.Continuous) return;
				_keys.Add(code);
				vp.SetInputAsHandled();
				return;
			}
		}
		if (State.Continuous)
		{
			if (input is not InputEventKey && input.IsActionPressed("ui_accept")) Inspect(Current(hovered, focus));
			vp.SetInputAsHandled();
		}
	}
}
