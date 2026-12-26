using Game.Content.Themes;
using Godot;

namespace Game.Godot.UI;

// Mouse-only shortcut. Every action also has a normal, focusable button in the layout flow.
internal sealed partial class PageHotspot : Control
{
	private Vector2[] _polygon = [];
	private TextureRect? _art;
	private Texture2D? _source;
	private Image? _mask;
	private int _threshold;
	private bool _held;
	private Action? _accept;
	internal Action? Arm { get; set; }
	private Transform2D _pressedAt;

	internal void Configure(PagePart part, TextureRect? art, Action? accept)
	{
		MouseFilter = MouseFilterEnum.Stop;
		_art = art;
		_threshold = part.Alpha;
		_polygon = part.Polygon.Select(p => new Vector2(p.X, p.Y)).ToArray();
		_accept = accept;
		if (accept != null) MouseDefaultCursorShape = CursorShape.PointingHand;
	}

	public override bool _HasPoint(Vector2 point)
	{
		if (!new Rect2(Vector2.Zero, Size).HasPoint(point) ||
			(_polygon.Length != 0 && !Geometry2D.IsPointInPolygon(point, _polygon))) return false;
		if (_art == null) return true;
		if (!_art.Visible || _art.Texture == null) return false;
		if (_source != _art.Texture)
		{
			_mask?.Dispose();
			_source = _art.Texture;
			_mask = _source.GetImage();
			if (_mask?.IsCompressed() == true && _mask.Decompress() != Error.Ok)
			{
				_mask.Dispose();
				_mask = null;
			}
		}
		if (_mask == null || _mask.IsEmpty()) return false;
		int w = _mask.GetWidth(), h = _mask.GetHeight();
		return _mask.GetPixel(Math.Min(w - 1, (int)(point.X / Size.X * w)),
			Math.Min(h - 1, (int)(point.Y / Size.Y * h))).A8 >= _threshold;
	}

	public override void _GuiInput(InputEvent input)
	{
		if (input is not InputEventMouseButton { ButtonIndex: MouseButton.Left } mouse) return;
		AcceptEvent();
		if (mouse.Pressed)
		{
			_pressedAt = GetGlobalTransformWithCanvas();
			_held = _HasPoint(mouse.Position);
			if (_held) Arm?.Invoke();
			return;
		}
		bool armed = _held;
		_held = false;
		if (!armed || _pressedAt != GetGlobalTransformWithCanvas() || !_HasPoint(mouse.Position)) return;
		for (Control? ancestor = GetParentControl(); ancestor != null; ancestor = ancestor.GetParentControl())
			if (ancestor.ClipContents &&
				!new Rect2(Vector2.Zero, ancestor.Size).HasPoint(ancestor.MakeCanvasPositionLocal(
					GetGlobalTransformWithCanvas() * mouse.Position))) return;
		_accept?.Invoke();
	}

	public override void _ExitTree()
	{
		_held = false;
		_mask?.Dispose();
		_mask = null;
		_source = null;
	}
}
