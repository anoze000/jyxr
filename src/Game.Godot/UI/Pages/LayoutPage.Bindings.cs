using Game.Application;
using Game.Content.Themes;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Presentation.Reading;
using Godot;

namespace Game.Godot.UI;

internal sealed partial class LayoutPage
{
	private readonly Dictionary<string, long> _productKeys = new(StringComparer.Ordinal);
	private IReadOnlyList<ShopProductView> _products = [];
	private Func<ShopProductView, bool>? _canBuy;
	private string? _shop;
	private string CollectionTitle => _shop ?? Game.Display.Ui("panel.inventory");
	private string SelectionName => Product?.DisplayName ?? (Selected == null ? "" : Game.Display.Name(Selected.Definition));
	internal ShopProductView? Product => _cursor.Index >= 0 && _cursor.Index < _products.Count ? _products[_cursor.Index] : null;
	private (long, long) _balance;
	private static (long, long) Balance => (Game.State.Currency.Revision, Game.Profile.YuanbaoRevision);
	private long _theme, _revision, _gesture;
	private readonly List<(string Key, Control Frame, PageHotspot Hit)> _shortcuts = [];
	private readonly Dictionary<string, string> _routes = new();
	private readonly List<(PagePart Part, RichTextLabel Label, Button? Button)> _bound = [];
	private ReadingConditionFrame? _snapshot;
	private ReadingInspectorView? _inspector;

	internal void Shop(string title, IReadOnlyList<ShopProductView> products, Func<ShopProductView, bool> canBuy)
	{
		_shop = title;
		_products = products;
		_canBuy = canBuy;
		// Intern product ids for the F98 numeric cursor. Never use the row index as an identity.
		foreach (var product in products) _productKeys.TryAdd(product.ProductId, _productKeys.Count + 1L);
		_cursor.Bind(products.Select(p => _productKeys[p.ProductId]), _items!.PageSize, !_owner.IsCurrent);
		DrawItems(false);
	}

	private void RefreshCollection()
	{
		_balance = Balance;
		if (_bound.Count == 0) { Invalidate(); return; }
		var inputs = new Dictionary<string, ExpressionValue>
		{
			["title"] = ExpressionValue.FromString(CollectionTitle),
			["count"] = ExpressionValue.FromNumber(_cursor.Count),
			["selected"] = ExpressionValue.FromString(SelectionName),
			["hasSelection"] = ExpressionValue.FromBoolean(CanOpen)
		};
		if (_shop == null)
			inputs.Add("quantity", ExpressionValue.FromNumber(Selected is StackInventoryEntry s ? s.Quantity : Selected == null ? 0 : 1));
		else inputs.Add("canBuy", ExpressionValue.FromBoolean(Product is { } p && _canBuy!(p)));
		Project(inputs);
	}

	private void Invalidate() => _revision++;

	// A release, delayed confirmation or duplicate callback cannot transfer to a rebuilt page.
	internal Func<bool> Confirmation()
	{
		var owner = _owner;
		var revision = _revision;
		var theme = UIRoot.Instance.Themes.Revision;
		var language = Game.Session.DisplayRevision;
		var balance = Balance;
		var size = Size;
		var prefs = ReadingTypography.Current;
		bool consumed = false;
		return () =>
		{
			if (consumed) return false;
			consumed = true;
			return owner.IsCurrent && Current && _revision == revision && _snapshot?.IsCurrent != false &&
				size == Size && prefs == ReadingTypography.Current && UIRoot.Instance.Themes.Revision == theme &&
				language == Game.Session.DisplayRevision && (_shop == null || balance == Balance);
		};
	}

	private Action Arm(Control control, Action run)
	{
		long gesture = ++_gesture;
		var valid = Confirmation();
		var transform = control.GetGlobalTransformWithCanvas();
		var size = control.Size;
		return () =>
		{
			if (gesture == _gesture && valid() && IsInstanceValid(control) && control.IsVisibleInTree() && size == control.Size &&
				control.GetGlobalTransformWithCanvas() == transform) run();
		};
	}

	private void Run(string key)
	{
		var action = _actions.First(a => a.Key == key).View;
		if (!Current || action.Disabled || !action.IsVisibleInTree() || key == "open" && !CanOpen) return;
		Invalidate();
		_activate(_routes.GetValueOrDefault(key, key));
	}

	private void Project(Dictionary<string, ExpressionValue> inputs)
	{
		Invalidate();
		if (_bound.Count == 0) return;
		_snapshot = Game.Session.Conditions.CapturePublicPage(inputs);
		RenderBindings();
		LinkFocus();
	}

	private static RichTextLabel CaptionView() => new()
	{
		Name = "Caption", FitContent = true, ScrollActive = false, BbcodeEnabled = false,
		AutowrapMode = TextServer.AutowrapMode.WordSmart, MouseFilter = MouseFilterEnum.Ignore,
		SizeFlagsHorizontal = SizeFlags.ExpandFill, VerticalAlignment = VerticalAlignment.Center
	};

	private Control Rich(PagePart part)
	{
		var label = CaptionView();
		_bound.Add((part, label, null));
		return label;
	}

	private void BindButton(PagePart part, Button button)
	{
		var label = CaptionView();
		button.AddChild(label);
		label.HorizontalAlignment = HorizontalAlignment.Center;
		label.SetAnchorsAndOffsetsPreset(LayoutPreset.FullRect);
		label.OffsetLeft = 10;
		label.OffsetRight = -10;
		label.MinimumSizeChanged += () => button.CustomMinimumSize = new(56, Math.Max(56, label.GetContentHeight() + 16));
		_bound.Add((part, label, button));
	}

	private void RenderBindings()
	{
		if (_snapshot is not { IsCurrent: true } frame) return;
		_routes.Clear();
		foreach (var (part, label, button) in _bound)
		{
			var spec = part.Binding!;
			void EnsureInspector()
			{
				if (_inspector != null) return;
				_inspector = ReadingInspectorView.Attach(this, () => Current, () =>
					UIRoot.Instance.GetNode<DetailPanelHost>("%DetailPanelHost").BackTarget == null);
				// Hiding hints for an opened detail cancels input, not the detail's quote.
				_inspector.CancelPressOnInspect(() => _gesture++);
				_scroll.OffsetTop = Math.Max(_scroll.OffsetTop, _inspector.HeaderHeight);
			}
			_inspector?.Remove(label);
			if (button != null) _inspector?.Remove(button);
			label.Clear();
			Control target = button ?? (Control)label;
			bool focused = target.HasFocus();
			try
			{
				target.Visible = spec.Visible.Select(frame.Evaluate);
				if (target.Visible)
				{
					bool enabled = (part.Action != "open" || CanOpen) && spec.Enabled.Select(frame.Evaluate);
					var caption = !enabled && spec.Reason != null ? spec.Reason : spec.Label;
					if (button != null)
					{
						string route = spec.Action?.Select(frame.Evaluate) ?? part.Action!;
						_routes.Add(part.Action!, route);
						button.Text = caption == null ? Caption(route) : "";
						button.Disabled = !enabled;
						button.FocusMode = enabled ? FocusModeEnum.All : FocusModeEnum.None;
					}
					label.Visible = caption != null;
					if (caption != null)
					{
						var text = frame.BindText(caption.Select(frame.Evaluate));
						var layout = button == null ? ReadingLayout.Body : ReadingLayout.Label;
						var prefs = ReadingTypography.Current;
						var px = button == null ? prefs.Body.Size : prefs.Option.Size;
						UIRoot.Instance.Themes.Restyle(label, () => label.AddThemeFontSizeOverride("normal_font_size", px ?? 28));
						var line = ReadingTextView.Show(label, text, layout, enabled);
						label.Modulate = enabled ? Colors.White : new Color(.7f, .7f, .7f);
						if (spec.Inspection && line.Runs.Any(r => r.Inspection != null))
						{
							EnsureInspector();
							_inspector!.BindText(label, line, () => text as IInspectableText);
						}
					}
					if (button != null && spec.Hint?.Select(frame.Evaluate) is { } hint)
					{
						EnsureInspector();
						var help = frame.BindText(hint.Text);
						var term = new ReadingTerm(_spec.Owner, "button", part.Id);
						var options = new ReadingInspection(hint.DelayMs, hint.Panel);
						var tip = new InspectionTarget(term, frame, button.Text.Length > 0 ? button.Text : label.GetParsedText(),
							options, () => frame.IsCurrent && button.IsVisibleInTree() && _snapshot == frame
								? help.Render(ReadingLayout.Hint, Game.TextLanguage, null, ReadingTextView.HintGlyph) : null);
						_inspector!.BindControl(button, tip, !enabled && hint.Trigger == ButtonHintTrigger.Both,
							() => help as IInspectableText);
					}
				}
			}
			catch (Exception e) when (e is ExpressionException or InvalidOperationException)
			{
				target.Hide();
				Game.Logger.Error($"{_spec.Location} {part.Id} 绑定失效。", e);
			}
			if (!target.Visible && button != null)
			{
				button.Disabled = true;
				button.Text = "";
			}
			if (focused && (!target.Visible || button?.Disabled == true)) FocusStart();
		}
		foreach (var (key, frameView, hit) in _shortcuts)
		{
			var button = _actions.First(x => x.Key == key).View;
			frameView.Visible = button.Visible;
			hit.MouseDefaultCursorShape = button.Disabled ? CursorShape.Arrow : CursorShape.PointingHand;
		}
	}
}
