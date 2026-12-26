using Game.Content.Themes;
using Game.Core.Model;
using Game.Godot.Resources;
using Game.Presentation.Collections;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

/// <summary>Projection of an already validated tree. Panels retain all game actions.</summary>
internal sealed partial class LayoutPage : Control
{
	internal Control? TitleSlot { get; private set; }
	private PageLayout _spec = null!;
	private PageCursor _cursor = null!;
	private Action<string> _activate = null!;
	private ThemePageMedia _media = null!;
	private readonly List<(string Field, Label View)> _labels = [];
	private readonly List<TextureRect> _portraits = [];
	private readonly List<(string Key, Button View)> _actions = [];
	private readonly List<RichTextLabel> _details = [];
	private readonly List<BoxContainer> _rows = [];
	private readonly List<Action> _arrange = [];
	private readonly List<Button> _cells = [];
	private readonly List<Button> _navigation = [];
	private readonly ScrollContainer _scroll = new() { Name = "SafeArea", FollowFocus = true };
	private PagePart? _items;
	private GridContainer? _grid;
	private Label? _counter;
	private Button? _prev, _next;
	private ReadingPreferences? _reading;
	private Vector2 _size;
	private Game.StateOwner _owner;
	private IReadOnlyList<InventoryEntry> _entries = [];
	private InventoryEntry? Selected => _cursor.Index >= 0 && _cursor.Index < _entries.Count ? _entries[_cursor.Index] : null;
	private bool Current => _owner.IsAlive(this) && IsVisibleInTree() && !GetParent().IsQueuedForDeletion();
	private bool CanOpen => _spec.Page == "shop" ? Product != null :
		Selected is { } e && Game.State.Inventory.ContainsEntry(e);

	internal void Setup(PageLayout spec, PageCursor cursor, Action<string> activate)
	{
		_spec = spec;
		_cursor = cursor;
		_activate = activate;
		_owner = Game.CaptureOwner();
		_media = new(this, spec.Theme);
		SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		var paper = new ColorRect { Color = new Color("201e1afa"), MouseFilter = MouseFilterEnum.Ignore };
		AddChild(paper);
		paper.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		paper.Visible = spec.Page != "title";
		AddChild(_scroll);
		_scroll.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		Build(spec.Root, _scroll);
		VisibilityChanged += Invalidate;
		GetWindow().FocusExited += Invalidate;
		TreeExiting += () => GetWindow().FocusExited -= Invalidate;
		UIRoot.Instance.Themes.Mount(this, spec.Page);
		Arrange();
		Game.OnLanguageChanged(this, () => { Invalidate(); _reading = null; });
	}

	internal void SetTitleSuspended(bool suspended)
	{
		Invalidate();
		foreach (var (_, action) in _actions) action.Disabled = suspended;
	}

	internal void FocusStart()
	{
		if (_cells.Count > 0) _cells[_cursor.Index - _cursor.Start].GrabFocus();
		else _actions.First(x => x.Key == "back").View.GrabFocus();
	}

	private static string Caption(string action) => action switch
	{
		"native" => Game.Ui["page.native"], "open" => Game.Ui["page.details"],
		"equipment" => Game.Display.Ui("origin.equipment"), "skills" => Game.Display.Ui("hero.skill"),
		"previous" => Game.Ui["page.prev_member"], "next" => Game.Ui["page.next_member"],
		_ => Game.Ui["code.readinginspectorview_cards_0001"]
	};

	private static Label TextLabel() => new()
	{
		AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore,
		SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center
	};

	private Button Key(string text, Action run)
	{
		var button = new Button
		{
			Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart,
			CustomMinimumSize = new(56, 56), SizeFlagsHorizontal = SizeFlags.ExpandFill,
			FocusMode = FocusModeEnum.All
		};
		Action? release = null;
		button.ButtonDown += () => release = Arm(button, run);
		button.ButtonUp += () =>
		{
			var held = release;
			Callable.From(() => { if (release == held) release = null; }).CallDeferred();
		};
		button.FocusExited += () => release = null;
		button.MouseExited += () => release = null;
		button.Pressed += () =>
		{
			var held = release;
			release = null;
			if (!button.Disabled && button.IsVisibleInTree() && !button.IsQueuedForDeletion()) held?.Invoke();
		};
		button.Draw += () =>
		{
			if (!button.HasFocus() || button.Disabled) return;
			var bounds = new Rect2(Vector2.Zero, button.Size).Grow(-4);
			if (!bounds.HasArea()) return;
			button.DrawRect(bounds, Colors.Black, false, 5);
			button.DrawRect(bounds, Colors.White, false, 2);
		};
		return button;
	}

	private void Build(PagePart part, Control parent)
	{
		Control node;
		switch (part.Kind)
		{
			case "column" or "row":
				var group = new BoxContainer { Vertical = part.Kind == "column" };
				if (!group.Vertical) _rows.Add(group);
				group.AddThemeConstantOverride("separation", part.Gap);
				node = group;
				break;
			case "menu":
				node = TitleSlot = new Control { CustomMinimumSize = new(440, 300) };
				break;
			case "rich":
				node = Rich(part);
				break;
			case "text":
				var label = TextLabel();
				_labels.Add((part.Field!, label));
				node = label;
				break;
			case "detail":
				var detail = new RichTextLabel
				{
					FitContent = true, BbcodeEnabled = true, ScrollActive = false,
					AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore
				};
				_details.Add(detail);
				node = detail;
				break;
			case "button":
				string action = part.Action!;
				var button = Key(Caption(action), () => Run(action));
				_actions.Add((action, button));
				if (part.Binding != null) BindButton(part, button);
				node = button;
				break;
			case "collection":
				node = Collection(part);
				break;
			case "canvas":
				node = new VBoxContainer();
				break;
			default:
				node = new Control { CustomMinimumSize = new(0, 180), ClipContents = true };
				break;
		}
		node.Name = part.Id;
		node.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		node.SizeFlagsStretchRatio = part.Weight;
		if (_spec.Page == "title" && part.Kind is ("menu" or "row" or "column") ||
			part.Kind is "collection" or "canvas" or "detail" ||
			part.Children.Any(x => x.Kind is "collection" or "canvas" or "detail"))
			node.SizeFlagsVertical = SizeFlags.ExpandFill;
		parent.AddChild(node);
		if (part.Kind == "canvas") Canvas(part, node);
		else if (part.Kind is "portrait" or "image")
			Art(part, node).SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		else foreach (var child in part.Children) Build(child, node);
	}

	private Control Art(PagePart part, Control parent)
	{
		if (part.Kind == "portrait")
		{
			var portrait = new TextureRect
			{
				ExpandMode = TextureRect.ExpandModeEnum.IgnoreSize, MouseFilter = MouseFilterEnum.Ignore,
				StretchMode = TextureRect.StretchModeEnum.KeepAspectCentered
			};
			parent.AddChild(portrait);
			_portraits.Add(portrait);
			return portrait;
		}
		var view = _media.AddImage(part.Slot!);
		if (view == null)
		{
			view = new Control { MouseFilter = MouseFilterEnum.Ignore };
			parent.AddChild(view);
		}
		else view.Reparent(parent, false);
		return view;
	}

	private void Canvas(PagePart part, Control column)
	{
		var clip = new Control
		{
			Name = "Clip", ClipContents = true, MouseFilter = MouseFilterEnum.Pass,
			SizeFlagsVertical = SizeFlags.ExpandFill
		};
		var plane = new Control
		{
			Name = "Plane", Size = new(part.Box.Width, part.Box.Height),
			ClipContents = true, MouseFilter = MouseFilterEnum.Ignore
		};
		column.AddChild(clip);
		clip.AddChild(plane);
		void Fit()
		{
			if (clip.Size.X <= 0 || clip.Size.Y <= 0) return;
			var fit = new CanvasFit(clip.Size.X, clip.Size.Y, part.Box.Width, part.Box.Height, part.Fit == "cover");
			plane.Position = new(fit.X, fit.Y);
			plane.Scale = Vector2.One * fit.Scale;
		}
		clip.Resized += Fit;
		_arrange.Add(() =>
		{
			clip.CustomMinimumSize = new(0, Math.Clamp(Size.Y * 0.56f, 160, Math.Max(160, part.Box.Height)));
			Fit();
		});
		foreach (var child in part.Children)
		{
			var box = child.Box;
			var frame = new Control
			{
				Name = child.Id, Position = new(box.X, box.Y), Size = new(box.Width, box.Height),
				ClipContents = true, MouseFilter = MouseFilterEnum.Ignore
			};
			plane.AddChild(frame);
			if (child.Kind == "text")
			{
				var label = TextLabel();
				frame.AddChild(label);
				label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
				var copy = TextLabel();
				copy.Name = child.Id + "_reading";
				column.AddChild(copy);
				_labels.Add((child.Field!, label));
				_labels.Add((child.Field!, copy));
				void Reflow()
				{
					var rect = new Rect2(plane.Position + frame.Position * plane.Scale, frame.Size * plane.Scale);
					bool outside = !new Rect2(Vector2.Zero, clip.Size).Encloses(rect);
					copy.Visible = outside || label.GetCombinedMinimumSize().Y > frame.Size.Y ||
						plane.Scale.X < 0.75f || ReadingTypography.Current.Palette != ReadingPalette.Original;
					label.Visible = !copy.Visible;
				}
				clip.Resized += Reflow;
				label.MinimumSizeChanged += Reflow;
				_arrange.Add(Reflow);
				continue;
			}
			Control? picture = child.Kind == "portrait" || child.Slot != null ? Art(child, frame) : null;
			picture?.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
			if (child.Kind is "hotspot" or "block")
			{
				var hit = new PageHotspot { Name = "Hit" };
				Action? release = null;
				if (child.Action is { } key)
				{
					hit.Arm = () => release = Arm(hit, () => Run(key));
					_shortcuts.Add((key, frame, hit));
				}
				hit.Configure(child, picture as TextureRect, child.Action == null ? null : () =>
				{
					var held = release;
					release = null;
					held?.Invoke();
				});
				frame.AddChild(hit);
				hit.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
			}
		}
	}

	private Control Collection(PagePart part)
	{
		_items = part;
		var list = new VBoxContainer();
		_grid = new GridContainer { Name = "Cells", Columns = part.Columns };
		_grid.AddThemeConstantOverride("h_separation", part.Gap);
		_grid.AddThemeConstantOverride("v_separation", part.Gap);
		list.AddChild(_grid);
		var nav = new BoxContainer { Name = "Pager" };
		_rows.Add(nav);
		list.AddChild(nav);
		_prev = Key(Game.Ui["page.previous"], () => Turn(-1));
		_counter = TextLabel();
		_counter.HorizontalAlignment = HorizontalAlignment.Center;
		_next = Key(Game.Ui["page.next"], () => Turn(1));
		_navigation.AddRange([_prev, _next]);
		nav.AddChild(_prev);
		nav.AddChild(_counter);
		nav.AddChild(_next);
		return list;
	}

	private void Turn(int step)
	{
		if (!Current || !_cursor.Turn(step)) return;
		DrawItems(true);
	}

	internal void Inventory(IReadOnlyList<InventoryEntry> entries)
	{
		bool focus = _cells.Any(x => x.HasFocus());
		_entries = entries;
		_cursor.Bind(entries.Select(x => x.EntryNumber), _items!.PageSize, !_owner.IsCurrent);
		_owner = Game.CaptureOwner();
		DrawItems(focus);
	}

	private void DrawItems(bool focus)
	{
		Invalidate();
		foreach (var old in _cells)
		{
			_grid!.RemoveChild(old);
			old.QueueFree();
		}
		_cells.Clear();
		long revision = _cursor.Revision;
		for (int i = 0; i < _cursor.Visible; i++)
		{
			int slot = i;
			int index = _cursor.Start + i;
			var entry = _entries.ElementAtOrDefault(index);
			long id = entry?.EntryNumber ?? _productKeys[_products[index].ProductId];
			string name = entry == null ? _products[index].DisplayName : Game.Display.Name(entry.Definition);
			if (entry is StackInventoryEntry { Quantity: > 1 } stack) name += $" ×{stack.Quantity}";
			else if (entry is EquipmentInstanceInventoryEntry) name += $" ◇ {entry.EntryNumber}";
			void Choose()
			{
				if (!Current || entry != null && !Game.State.Inventory.ContainsEntry(entry) ||
					_cursor.Selected == id || !_cursor.Select(slot, id, revision)) return;
				UpdateSelection();
			}
			var button = Key(name, Choose);
			button.Pressed += () => button.SetPressedNoSignal(_cursor.Selected == id);
			button.Name = $"Entry{id}";
			button.FocusEntered += Choose;
			_grid!.AddChild(button);
			_cells.Add(button);
		}
		_prev!.Disabled = _cursor.Page == 0;
		_next!.Disabled = _cursor.Page + 1 >= _cursor.Pages;
		_counter!.Text = _cursor.Count > 0 ? $"{_cursor.Page + 1} / {_cursor.Pages}" : Game.Display.Ui("panel.empty_items");
		UpdateSelection();
		Arrange();
		if (focus) FocusStart();
	}

	private void UpdateSelection()
	{
		for (int i = 0; i < _cells.Count; i++)
		{
			bool chosen = _cursor.Index == _cursor.Start + i;
			var cell = _cells[i];
			cell.ToggleMode = true;
			cell.SetPressedNoSignal(chosen);
		}
		foreach (var (key, button) in _actions)
			if (key == "open") button.Disabled = !CanOpen;
		foreach (var (field, view) in _labels)
			view.Text = field switch
			{
				"title" => CollectionTitle,
				"count" => Game.Display.Ui("bag.count", _cursor.Count),
				_ => SelectionName
			};
		if (_details.Count > 0)
		{
			var content = Selected is { } selected ? DetailPanelContentFactory.CreateInventoryEntry(selected) : null;
			foreach (var detail in _details) detail.Text = content?.BbCode ?? "";
		}
		RefreshCollection();
	}

	internal InventoryEntry? OpenEntry() => Current && CanOpen ? Selected : null;

	internal void Character(Texture2D? portrait, Func<string, string> text, Dictionary<string, ExpressionValue> inputs)
	{
		_owner = Game.CaptureOwner();
		foreach (var view in _portraits) view.Texture = portrait;
		foreach (var (field, label) in _labels) label.Text = text(field);
		Project(inputs);
		Arrange();
	}

	public override void _Process(double delta)
	{
		if (_spec == null || !Current) return;
		if (_size != Size || _reading != ReadingTypography.Current) Arrange();
		else if (_theme != UIRoot.Instance.Themes.Revision)
		{
			// The skin already repainted existing nodes. Rebinding would drop pinned hints.
			_theme = UIRoot.Instance.Themes.Revision;
			Invalidate();
		}
		if (_spec.Page == "shop" && _balance != Balance) RefreshCollection();
	}

	private void Arrange()
	{
		Invalidate();
		_theme = UIRoot.Instance.Themes.Revision;
		_size = Size;
		var prefs = _reading = ReadingTypography.Current;
		int inset = Math.Min(_spec.Inset, (int)Math.Min(Size.X, Size.Y) / 8);
		_scroll.OffsetLeft = inset;
		_scroll.OffsetTop = _inspector == null ? inset : Math.Max(inset, _inspector.HeaderHeight);
		_scroll.OffsetRight = -inset;
		_scroll.OffsetBottom = _spec.Page == "title" ? -Math.Max(inset, 125) : -inset;
		int fontSize = prefs.Body.Size ?? 30;
		int buttonSize = prefs.Option.Size ?? prefs.Body.Size ?? 28;
		float width = Size.X - inset * 2;
		bool narrow = width < _spec.CollapseAt || Math.Max(fontSize, buttonSize) >= 44;
		foreach (var row in _rows) row.Vertical = narrow;
		if (_grid != null)
			_grid.Columns = narrow ? 1 : Math.Min(_items!.Columns, Math.Max(1, (int)width / Math.Max(180, buttonSize * 6)));
		var theme = UIRoot.Instance.Themes;
		foreach (var (key, action) in _actions) action.Text = Caption(key);
		if (_prev != null)
		{
			_prev.Text = Game.Ui["page.previous"];
			_next!.Text = Game.Ui["page.next"];
		}
		foreach (var view in _actions.Select(a => a.View).Concat(_cells).Concat(_navigation)) SetSize(view, buttonSize);
		foreach (var (_, view) in _labels) SetSize(view, fontSize);
		if (_counter != null) SetSize(_counter, fontSize);
		foreach (var detail in _details)
			theme.Restyle(detail, () =>
			{
				detail.AddThemeFontSizeOverride("normal_font_size", fontSize);
				detail.AddThemeConstantOverride("line_separation", prefs.Body.Gap ?? 4);
			});
		foreach (var apply in _arrange) apply();
		RenderBindings();
		LinkFocus();

		void SetSize(Control view, int px) => theme.Restyle(view, () =>
		{
			view.AddThemeFontSizeOverride("font_size", px);
			if (prefs.ReadableFont) view.AddThemeFontOverride("font", FontLibrary.Readable);
			else view.RemoveThemeFontOverride("font");
			if (view is Label) view.AddThemeConstantOverride("line_spacing", prefs.Body.Gap ?? 4);
		});
	}

	private void LinkFocus()
	{
		if (_spec.Page == "title") return; // Include the live menu and the native corner in ordinary Tab traversal.
		var keys = _scroll.FindChildren("*", "Button", true, false).OfType<Button>().Where(b => !b.Disabled && b.Visible).ToArray();
		for (int i = 0; i < keys.Length; i++)
		{
			var key = keys[i];
			key.FocusPrevious = key.GetPathTo(keys[(i + keys.Length - 1) % keys.Length]);
			key.FocusNext = key.GetPathTo(keys[(i + 1) % keys.Length]);
			key.FocusNeighborLeft = key.FocusPrevious;
			key.FocusNeighborRight = key.FocusNext;
			int step = _cells.Contains(key) ? Math.Min(_grid!.Columns, _cells.Count) : 1;
			key.FocusNeighborTop = key.GetPathTo(keys[(i + keys.Length - step % keys.Length) % keys.Length]);
			key.FocusNeighborBottom = key.GetPathTo(keys[(i + step) % keys.Length]);
		}
	}
}
