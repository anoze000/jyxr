using Game.Application;
using Game.Application.Mods;
using Game.Core.Definitions;
using Godot;

namespace Game.Godot.UI;

// Owns just the opted-in column and its prompts. The scene still owns the
// background, logo, permanent exit and built-in game actions.
internal sealed class TitleNavigationView : IDisposable
{
	private readonly MainMenu _host;
	private readonly TitleNavigation _book;
	private readonly TitleStyle _style;
	private readonly Button _corner;
	private Texture2D _texture;
	private readonly Action<TitleRoute> _activate;
	private readonly List<(string Page, string? Focus)> _path = [];
	private readonly List<(ReadingButtonView View, JyButton Button)> _rows = [];
	private readonly ColorRect _prompt = new() { Name = "TitlePrompt", Visible = false, Color = new Color("121915b8") };
	private readonly ReadingButtonPrompts _prompts;
	private readonly Button _cancel = new() { Name = "Cancel", Text = Game.Ui["code.titlenavigationview_0001"] };
	private readonly GameSession _session = Game.Session;
	private ScrollContainer? _column;
	private ReadingInspectorView? _inspector;
	private ReadingButtonPage? _page;
	private bool _suspended, _disposed, _reading;
	private double _refresh;
	internal bool InSubpage => _path.Count > 1;
	internal bool CanReturn => !_reading && !_suspended && !_disposed && _page != null;
	private bool Alive => !_disposed && !_session.IsRetired && IsHostAlive();
	private bool IsHostAlive() => GodotObject.IsInstanceValid(_host) && _host.IsInsideTree() &&
		!_host.IsQueuedForDeletion() && ReferenceEquals(Game.Session,_session);

	internal TitleNavigationView(MainMenu host, TitleNavigation book, TitleStyle style, Button corner,
		Texture2D texture, Action<TitleRoute> activate)
	{
		_host = host;
		_book = book;
		_style = style;
		_corner = corner;
		_texture = texture;
		_activate = activate;
		_prompts = CreatePrompt();
		_path.Add((book.Root,null));
		Open();
	}

	private ReadingButtonPrompts CreatePrompt()
	{
		_host.AddChild(_prompt);
		_prompt.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var box = new PanelContainer { CustomMinimumSize = new Vector2(810,320) };
		var paper = new StyleBoxFlat { BgColor = new Color("202b28fa"), BorderColor = new Color("cfb47d") };
		paper.SetContentMarginAll(28);
		paper.SetBorderWidthAll(2);
		paper.SetCornerRadiusAll(12);
		box.AddThemeStyleboxOverride("panel",paper);
		_prompt.AddChild(box);
		box.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.Center);
		var column = new VBoxContainer();
		box.AddChild(column);
		var text = new RichTextLabel
		{
			Name = "Question", SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
		};
		text.AddThemeFontSizeOverride("normal_font_size",34);
		text.AddThemeFontSizeOverride("bold_font_size",34);
		column.AddChild(text);
		var actions = new HBoxContainer { Alignment = BoxContainer.AlignmentMode.Center };
		actions.AddThemeConstantOverride("separation",30);
		column.AddChild(actions);
		var yes = new Button { Name = "Yes", Text = Game.Ui["code.titlenavigationview_0002"] };
		var no = new Button { Name = "No", Text = Game.Ui["code.titlenavigationview_0003"] };
		foreach (var button in new[] {yes,no,_cancel})
		{
			button.CustomMinimumSize = new Vector2(170,60);
			button.AddThemeFontSizeOverride("font_size",27);
			actions.AddChild(button);
		}
		return new(_prompt,text,yes,no,_cancel,inspection:true);
	}

	private void Open()
	{
		ClosePage();
		if (!Alive || _suspended) return;
		var (id,focus) = _path[^1];
		var spec = _book.Pages.Single(p => p.Id == id);
		var page = _book.OpenPage(_session,id,_prompts);
		_page = page;
		var scroll = new ScrollContainer
		{
			Name = "TitleScroll", FollowFocus = true, HorizontalScrollMode = ScrollContainer.ScrollMode.Disabled,
			FocusMode = Control.FocusModeEnum.None, MouseFilter = Control.MouseFilterEnum.Pass
		};
		_column = scroll;
		var slot = _host.MenuSlot;
		(slot ?? _host).AddChild(scroll);
		UIRoot.Instance.Themes.Mount(scroll, "navigation");
		var column = new VBoxContainer { Name = "TitlePage", MouseFilter = Control.MouseFilterEnum.Ignore,
			SizeFlagsHorizontal = Control.SizeFlags.ExpandFill, SizeFlagsVertical = Control.SizeFlags.ShrinkBegin };
		scroll.AddChild(column);
		_host.MoveChild(_prompt,-1);
		scroll.SetAnchorsAndOffsetsPreset(slot == null ? Control.LayoutPreset.Center : Control.LayoutPreset.FullRect);
		column.AddThemeConstantOverride("separation",_style.Spacing);
		void Place()
		{
			if (_page != page || slot != null) return;
			var rect = Presentation.Reading.ReadingMenuBounds.Fit((int)_host.Size.X, (int)_host.Size.Y,
				_style.MenuX, _style.MenuTop, _style.ButtonWidth);
			scroll.Size = new(rect.Width, rect.Height);
			scroll.Position = new(rect.X, rect.Y);
			Callable.From(() =>
			{
				if (!Alive || _page != page || _host.GetViewport().GuiGetFocusOwner() is not { } item) return;
				if (scroll.IsAncestorOf(item)) scroll.EnsureControlVisible(item);
			}).CallDeferred();
		}
		Place();
		_host.Resized += Place;
		scroll.TreeExiting += () => _host.Resized -= Place;
		int height = _style.HeightFor(spec.Buttons.Count);
		if (spec.Buttons.Any(page.SupportsInspection))
			_inspector = ReadingInspectorView.Attach(column, () => Alive && page.IsCurrent);

		foreach (var key in spec.Buttons) AddRow(column,page,key,height);
		_corner.Text = spec.Fallback == "back" ? Game.Ui["code.titlenavigationview_0004"] : Game.Ui["code.titlenavigationview_0005"];
		page.Changed += BusyChanged;
		Refresh();
		if (focus != null) Focus(focus);
	}

	private void AddRow(VBoxContainer column, ReadingButtonPage page, string key, int height)
	{
		var row = new Control { CustomMinimumSize = new Vector2(0,height) };
		row.SetMeta("title_key",key);
		column.AddChild(row);
		var button = new JyButton
		{
			Name = "Action", TextureNormal = _texture, IgnoreTextureSize = true,
			StretchMode = TextureButton.StretchModeEnum.Scale, FocusMode = Control.FocusModeEnum.All
		};
		if (_style.ButtonTint != null) button.SelfModulate = new Color(_style.ButtonTint);
		row.AddChild(button);
		button.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		var caption = new RichTextLabel
		{
			Name = "Caption", ScrollActive = false, AutowrapMode = TextServer.AutowrapMode.WordSmart,
			HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center
		};
		if (_style.TextColor != null) caption.AddThemeColorOverride("default_color",new Color(_style.TextColor));
		button.AddChild(caption);
		UIRoot.Instance.Themes.Identify(button, "ink-button");
		caption.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
		caption.OffsetBottom = -height * .09f;
		var help = new Button { Name = "Help", Text = "？", Flat = true };
		help.AddThemeFontSizeOverride("font_size",Math.Min(height/2,32));
		row.AddChild(help);
		help.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.CenterRight);
		int side = Math.Min(height - 4,52);
		help.OffsetRight = -4;
		help.OffsetLeft = -side - 4;
		help.OffsetTop = -side/2f;
		help.OffsetBottom = side/2f;
		var view = new ReadingButtonView(page,key,row,button,caption,help,_inspector);
		_rows.Add((view,button));
		var typography = new ReadingTypography(caption, "title", "navigation:ink-button");
		(ReadingLine? Line, int Width, bool Help, string Language, Presentation.Reading.ReadingPreferences Prefs)? last = null;
		void Fit()
		{
			if (!row.Visible || row.Size.X <= 0 || _page != page) return;
			var prefs = ReadingTypography.Current;
			var key = (view.Caption, (int)row.Size.X, help.Visible, Game.TextLanguage, prefs);
			if (last == key) return;
			if (last != null) view.CancelForInspection();
			last = key;
			int size = prefs.Option.Size ?? _style.FontSize ?? Math.Min(height / 2,60);
			int inset = help.Visible ? side + 4 : 8;
			caption.OffsetLeft = help.Visible && row.Size.X < inset * 4 ? 8 : inset;
			caption.OffsetRight = -inset;
			typography.Apply(ReadingLayout.Label, prefs with { Option = prefs.Option with { Size = size } });
			if (!caption.HasThemeConstantOverride("outline_size"))
			{
				caption.AddThemeConstantOverride("outline_size", 4);
				caption.AddThemeColorOverride("font_outline_color", Colors.Black);
			}
			if (view.Caption is { } line) ReadingTextView.Paint(caption, line, !button.Disabled);
			int needed = caption.GetContentHeight() + (int)Math.Ceiling(height * .09) + 4;
			row.CustomMinimumSize = new(0, Math.Max(height, needed));
			if (button.HasFocus() || help.HasFocus())
				Callable.From(() =>
				{
					if (Alive && _page == page && row.IsVisibleInTree() && (button.HasFocus() || help.HasFocus()))
						_column?.EnsureControlVisible(row);
				}).CallDeferred();
		}
		Fit();
		row.Resized += Fit;
		view.Refreshed += Fit;
		view.Finished += result =>
		{
			if (!Alive || _page != page || !page.IsCurrent || _suspended) return;
			_path[^1] = (_path[^1].Page,key);
			if (result.Status != ButtonStatus.Completed || result.Result == null)
			{
				if (result.Status == ButtonStatus.Failed && result.Diagnostic != null) Game.Logger.Warning(result.Diagnostic);
				Focus(key);
				return;
			}
			var target = _book.Resolve(result.Result);
			switch (target.Action)
			{
				case "completed": Refresh(); Focus(key); break;
				case "back": Return(); break;
				case "document": ReadDocument(target.Document!, key); break;
				case "page":
					int prior = _path.FindIndex(p => p.Page == target.Page);
					if (prior >= 0) _path.RemoveRange(prior + 1,_path.Count - prior - 1);
					else _path.Add((target.Page!,null));
					Open();
					break;
				default: _activate(target); break;
			}
		};
	}

	private async void ReadDocument(string document, string key)
	{
		if (_reading || !Alive) return;
		_reading = true;
		_corner.Disabled = true;
		var page = _page;
		_column?.Hide();
		try
		{
			await ReadingDocumentPage.OpenAsync(_session, document, ReadingContext.Title,
				new ReadingDocumentWindow.Host(_host));
		}
		catch (OperationCanceledException) { }
		catch (Exception error) { if (Alive) Game.Logger.Warning(error.Message); }
		finally
		{
			_reading = false;
			if (Alive && page == _page && !_suspended)
			{
				_corner.Disabled = false;
				_column?.Show();
				Refresh();
				Focus(key);
			}
		}
	}

	private void Focus(string key)
	{
		var target = _rows.FirstOrDefault(p => p.View.State.Key == key).Button;
		if (target != null && !target.Disabled && target.IsVisibleInTree()) target.GrabFocus();
		else _corner.GrabFocus();
	}

	private void BusyChanged()
	{
		if (_page == null || _column == null || !Alive) return;
		_corner.Disabled = _page.Busy;
		_column.Visible = !_page.Busy;
	}

	private void Refresh()
	{
		foreach (var (view,_) in _rows) view.Refresh();
		if (_rows.All(r => !r.View.State.Enabled) && !_corner.Disabled && !_corner.HasFocus()) _corner.GrabFocus();
	}

	internal void Localize(Texture2D texture)
	{
		if (!Alive) return;
		_texture = texture;
		foreach (var (_, button) in _rows) UIRoot.Instance.Themes.Restyle(button, () => button.TextureNormal = texture);
		var spec = _book.Pages.Single(p => p.Id == _path[^1].Item1);
		_corner.Text = spec.Fallback == "back" ? Game.Ui["code.titlenavigationview_0004"] : Game.Ui["code.titlenavigationview_0005"];
		_cancel.Text = Game.Ui["code.titlenavigationview_0001"];
		_cancel.GetNode<Button>("../Yes").Text = Game.Ui["code.titlenavigationview_0002"];
		_cancel.GetNode<Button>("../No").Text = Game.Ui["code.titlenavigationview_0003"];
		foreach (var (view, _) in _rows) view.CancelForInspection();
		if (_page is { Busy: false } && !_suspended) Refresh();
	}

	internal void Tick(double delta)
	{
		if (!Alive || _reading || _suspended || !_host.IsVisibleInTree()) return;
		if (_page?.IsCurrent != true) { Open(); return; }
		if (_page.Busy || (_refresh -= delta) > 0) return;
		_refresh = .2;
		Refresh();
	}

	internal bool Scroll(InputEvent input)
	{
		if (!CanReturn || _column == null || _page!.Busy || _inspector?.Reading == true ||
			input is not InputEventKey { Pressed: true, Keycode: Key.Pageup or Key.Pagedown } key ||
			!_column.GetVScrollBar().Visible) return false;
		_column.ScrollVertical = Math.Max(0, _column.ScrollVertical +
			(int)(_column.Size.Y * .85f) * (key.Keycode == Key.Pageup ? -1 : 1));
		return true;
	}

	internal void Return()
	{
		if (!CanReturn || !Alive) return;
		if (_page!.Busy)
		{
			if (_prompt.Visible) _cancel.EmitSignal(BaseButton.SignalName.Pressed);
			return;
		}
		if (InSubpage)
		{
			_path.RemoveAt(_path.Count-1);
			Open();
		}
		else _activate(new("mods","mods"));
	}

	internal void Suspend(bool suspended)
	{
		if (_suspended == suspended || _disposed) return;
		_suspended = suspended;
		if (suspended) ClosePage();
		else Open();
	}

	private void ClosePage()
	{
		if (_page == null) return;
		_page.Changed -= BusyChanged;
		foreach (var (view,_) in _rows) view.Dispose();
		_rows.Clear();
		_page.Dispose();
		_page = null;
		if (GodotObject.IsInstanceValid(_inspector) && _inspector.IsInsideTree()) _inspector.Detach();
		_inspector = null;
		if (GodotObject.IsInstanceValid(_column) && _column.IsInsideTree())
		{
			_column.Hide();
			_column.Name = "Retired";
			_column.QueueFree();
		}
		_column = null;
	}

	public void Dispose()
	{
		_disposed = true;
		ClosePage();
	}
}
