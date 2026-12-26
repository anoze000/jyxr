using Game.Core.Definitions;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

internal sealed partial class ReadingInspectorView
{
	private sealed class Card(InspectionLayer layer, Link origin)
	{
		internal InspectionLayer Layer => layer;
		internal Link Origin { get; set; } = origin;
		internal InspectionBox Anchor;
		internal readonly PanelContainer Box = new() { Name = "Explanation" };
		internal readonly Button Pin = new() { Name = "Pin", FocusMode = Control.FocusModeEnum.None };
		internal readonly Label Seal = new() { Name = "Depth", HorizontalAlignment = HorizontalAlignment.Center,
			VerticalAlignment = VerticalAlignment.Center, CustomMinimumSize = new(40, 40) };
		internal readonly Label Title = new() { ClipText = true, SizeFlagsHorizontal = Control.SizeFlags.ExpandFill };
		internal readonly RichTextLabel Text = new()
		{
			Name = "Body", ScrollActive = true, SizeFlagsVertical = Control.SizeFlags.ExpandFill,
			AutowrapMode = TextServer.AutowrapMode.WordSmart
		};
		internal ReadingLine? Drawn;
		internal ReadingTypography Style = null!;
		internal InspectionBox Bounds;
		internal bool PointerAnchor;
		internal Vector2 LocalPoint;
	}

	private readonly List<Card> _cards = [];
	private Vector2 _viewportSize;
	private string? _compactPath;

	private void StyleCard(Card card)
	{
		var locale = Game.TextLanguage;
		var spec = DefaultVisual.Select(VisualArea.Term, _preferences, locale)!;
		card.Box.Theme = JianghuTheme.Create(VisualArea.Term, _preferences, locale);
		card.Title.Theme = JianghuTheme.Reading(VisualArea.Term, _preferences, locale, "hint", "inspector.heading", true);
		card.Title.Theme.SetFontSize("font_size", "Label", 30);
		card.Text.Theme = JianghuTheme.Reading(VisualArea.Term, _preferences, locale, "hint", "inspector.body");
		card.Seal.AddThemeStyleboxOverride("normal", new StyleBoxFlat { BgColor = new Color(spec.Accent) });
		card.Seal.AddThemeColorOverride("font_color", new Color(spec.Paper));
		card.Style.Apply(ReadingLayout.Hint, _preferences);
	}

	private Card Create(InspectionLayer layer, Link link)
	{
		var card = new Card(layer, link);
		card.PointerAnchor = link.Index >= 0 && !_keyboard;
		card.LocalPoint = link.Control.GetGlobalTransformWithCanvas().AffineInverse() * _mouse;
		var column = new VBoxContainer();
		var heading = new HBoxContainer();
		heading.AddThemeConstantOverride("separation", 8);
		var close = new Button { Text = Game.Ui["code.readinginspectorview_cards_0001"], FocusMode = Control.FocusModeEnum.None };
		close.Name = "Close";
		card.Seal.Text = (_cards.Count + 1).ToString("00");
		card.Seal.AddThemeFontSizeOverride("font_size", 21);
		card.Seal.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
		card.Title.VerticalAlignment = VerticalAlignment.Center;
		card.Title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		card.Box.AddChild(column);
		column.AddChild(heading);
		heading.AddChild(card.Seal);
		heading.AddChild(card.Title);
		heading.AddChild(card.Pin);
		heading.AddChild(close);
		column.AddChild(card.Text);
		AddChild(card.Box);
		card.Style = new ReadingTypography(card.Text, "hint", "inspector.body");
		StyleCard(card);
		var themes = UIRoot.Instance.Themes;
		themes.Mount(card.Box, "inspector");
		themes.Identify(card.Box, "panel", "inspector.card");
		themes.Identify(card.Title, "label", "inspector.heading");
		themes.Identify(card.Text, "rich-text", "inspector.body");
		themes.Identify(card.Pin, "button", "inspector.pin");
		themes.Identify(close, "button", "inspector.close");
		card.Pin.Pressed += () => { State.TogglePin(layer); Render(); };
		close.Pressed += () => { State.Close(layer); Render(); };
		return card;
	}

	private void Render()
	{
		int common = 0;
		while (common < _cards.Count && common < State.Layers.Count &&
			_cards[common].Layer == State.Layers[common]) common++;
		bool layout = common != _cards.Count || common != State.Layers.Count;
		while (_cards.Count > common)
		{
			var old = _cards[^1];
			_cards.RemoveAt(_cards.Count - 1);
			Forget(old.Text);
			old.Box.Hide();
			old.Box.QueueFree();
			if (_keyboard && _links.Contains(old.Origin)) _selected = old.Origin;
			// Do not undo a new selection made outside the popup while its hint was open.
			var active = GetViewport().GuiGetFocusOwner();
			if (_cards.Count == 0 && (active == null || old.Box.IsAncestorOf(active)) &&
				_returnFocus is { } focus && IsInstanceValid(focus) &&
				focus.IsVisibleInTree() && focus.GetFocusModeWithOverride() is Control.FocusModeEnum.All or Control.FocusModeEnum.Click)
				focus.GrabFocus();
		}
		for (int i = 0; i < State.Layers.Count; i++)
		{
			var layer = State.Layers[i];
			if (i == _cards.Count)
			{
				var link = _links.Find(l => ReferenceEquals(l.Target, layer.Source));
				if (link == null) { State.Close(layer); break; }
				if (i == 0) _returnFocus = GetViewport().GuiGetFocusOwner();
				_cards.Add(Create(layer, link));
			}
			var card = _cards[i];
			var pin = layer.Pinned ? Game.Ui["code.readinginspectorview_cards_0002"] : Game.Ui["code.readinginspectorview_cards_0003"];
			if (card.Pin.Text != pin)
			{
				card.Pin.Text = pin;
				UIRoot.Instance.Themes.Mark(card.Box, Content.Themes.VisualState.Pinned, layer.Pinned);
				layout = true;
			}
			if (card.Drawn != null && card.Drawn.Runs.SequenceEqual(layer.Line.Runs)) continue;
			var scroll = card.Text.GetVScrollBar().Value;
			card.Drawn = layer.Line;
			var painted = ReadingTextView.Paint(card.Text, layer.Line);
			BindText(card.Text, painted, card.Origin.Binding, layer);
			if (i + 1 < _cards.Count)
			{
				var child = _cards[i + 1];
				var restored = _links.Find(l => l.Control == card.Text && l.Target.Term == child.Layer.Source.Term);
				if (restored != null) child.Origin = restored;
			}
			card.Text.GetVScrollBar().Value = scroll;
		}

		var size = GetViewport().GetVisibleRect().Size;
		if (_cards.Count > 0 && IsInstanceValid(_cards[0].Origin.Control))
		{
			var root = _cards[0];
			var source = root.Origin.Control;
			var transform = source.GetGlobalTransformWithCanvas();
			var rect = transform * new Rect2(Vector2.Zero, source.Size);
			var at = transform * root.LocalPoint.Clamp(Vector2.Zero, source.Size);
			var anchor = root.PointerAnchor ? new InspectionBox((int)at.X - 6, (int)at.Y - 12, 12, 24)
				: new InspectionBox((int)rect.Position.X, (int)rect.Position.Y, (int)rect.Size.X, (int)rect.Size.Y);
			// The dialogue frame includes the speaker and skip control above its text.
			// Use the visible frame, not the full (possibly scrolled) content label.
			if (_page is Story.StoryDialoguePanel dialogue)
			{
				var skip = dialogue.GetNode<Button>("%SkipButton");
				int y = (int)skip.GetGlobalTransformWithCanvas().Origin.Y;
				anchor = new(0, y, (int)size.X, Math.Max(1, (int)size.Y - y));
			}
			layout |= anchor != root.Anchor;
			root.Anchor = anchor;
		}
		_entry.Text = Game.Ui[State.Continuous ? "inspect.leave" : "inspect.enter", _preferences.Continuous];
		_entry.TooltipText = Game.Ui["code.readinginspectorview_cards_0006", _preferences.Pin, _preferences.Continuous];
		_entry.Position = new Vector2(8, 6);
		_entry.Size = _entry.GetCombinedMinimumSize();
		_status.Position = new Vector2(_entry.Size.X + 16, 8);
		_status.Size = new Vector2(Math.Max(0, size.X - _status.Position.X - 8), 28);
		_status.Text = (State.Notice == null ? null : State.SummaryText is { } summary
			? Game.Ui["inspect.limit", ReadingInspector.Limit, summary] : Game.Ui["inspect.none"]) ?? _selected?.Target.Caption ??
			_compactPath ?? (State.Continuous ? Game.Ui["code.readinginspectorview_cards_0007"] : "");
		_pointer.Visible = State.Continuous;
		if (!layout && _viewportSize == size) return;
		_viewportSize = size;
		int top = (int)_entry.Size.Y + 12;
		var boxes = new List<InspectionBox>();
		var names = new List<string>();
		bool single = false;
		foreach (var card in _cards)
		{
			var source = _cards[0].Anchor;
			var anchor = source with { Y = source.Y - top };
			card.Bounds = InspectionLayout.Place(Math.Max(1,(int)size.X), Math.Max(1,(int)size.Y - top),
				anchor, card.Layer.Source.Options.Panel, boxes, out var compact,
				card.Text.GetThemeFontSize("normal_font_size"), card.Text.GetThemeConstant("line_separation"));
			boxes.Add(card.Bounds);
			single |= compact;
			names.Add(card.Layer.Source.Caption.ReplaceLineEndings(" "));
			card.Title.Text = names[^1];
			card.Title.TooltipText = string.Join(" › ", names);
			card.Box.Position = new Vector2(card.Bounds.X, card.Bounds.Y + top);
			card.Box.Size = new Vector2(card.Bounds.Width, card.Bounds.Height);
		}
		foreach (var card in _cards) card.Box.Visible = !single || card == _cards[^1];
		_compactPath = single && names.Count > 1 ? string.Join(" › ", names) : null;
	}
}
