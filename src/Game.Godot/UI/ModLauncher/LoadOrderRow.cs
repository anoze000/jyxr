using Game.Application.Mods;
using Godot;
using static Game.Godot.UI.ModLauncher.LibraryStyle;

namespace Game.Godot.UI.ModLauncher;

internal partial class LoadOrderRow : PanelContainer
{
	private int _index;
	private Func<int,int,bool> _allowed = null!;
	private Action<int,int> _move = null!;
	private string _title = "";

	public void Setup(LauncherText copy, ModContext mod, int index, string kind, Func<int,int,bool> allowed,
		Action<int,int> move, Action remove)
	{
		_index = index;
		_allowed = allowed;
		_move = move;
		_title = copy.Listing(mod).Name;
		CustomMinimumSize = new(0, 54);
		AddThemeStyleboxOverride("panel", Box(Colors.Transparent, 2));
		var row = new HBoxContainer { MouseFilter = MouseFilterEnum.Ignore };
		row.AddThemeConstantOverride("separation", 8);
		AddChild(row);
		var number = Caption((index + 2).ToString("00"), 23, Muted);
		Heading(number);
		number.CustomMinimumSize = new Vector2(49, 0);
		row.AddChild(number);
		var title = Caption(_title, 27, Text);
		title.ClipText = true;
		title.SizeFlagsHorizontal = SizeFlags.ExpandFill;
		title.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		row.AddChild(title);
		TooltipText = $"{_title}  ·  {kind}  /  {mod.ModId}\n" +
			copy.Get(index < 0 ? "launcher.first" : "ui.mod_showcase_page.text_0007");
		if (index < 0)
		{
			row.AddChild(Caption(kind, 21, Muted));
			return;
		}
		FocusMode = FocusModeEnum.All;
		FocusEntered += QueueRedraw;
		FocusExited += QueueRedraw;
		Draw += () =>
		{
			if (HasFocus()) DrawRect(new Rect2(Vector2.Zero, Size).Grow(-2), Jade, false, 2);
		};
		MouseDefaultCursorShape = CursorShape.Drag;
		foreach (var step in new[] { -1, 1 })
		{
			int target = index + step;
			var button = ActionButton(copy.Get(step < 0 ? "launcher.up" : "launcher.down"), () => move(index, target), 65);
			Link(button, 21, true);
			button.Disabled = !allowed(index, target);
			button.TooltipText = copy.Get(button.Disabled ? "code.loadorderrow_0006" : "ui.mod_showcase_page.text_0007");
			row.AddChild(button);
		}
		var off = ActionButton(copy.Get("code.moditemcard_0005"), remove, 74);
		Link(off, 21);
		row.AddChild(off);
	}

	public override void _GuiInput(InputEvent input)
	{
		if (_index < 0 || input is not InputEventKey { Pressed: true, Echo: false, AltPressed: true,
			Keycode: Key.Up or Key.Down } key) return;
		AcceptEvent();
		int target = _index + (key.Keycode == Key.Up ? -1 : 1);
		if (_allowed(_index, target)) _move(_index, target);
	}

	public override Variant _GetDragData(Vector2 atPosition)
	{
		if (_index < 0) return default;
		var preview = new PanelContainer();
		preview.AddThemeStyleboxOverride("panel", Box(Ink, 12, Gold));
		preview.AddChild(Caption(_title, 25, Text));
		SetDragPreview(preview);
		return Variant.From(this);
	}

	public override bool _CanDropData(Vector2 atPosition, Variant data) =>
		_index >= 0 && data.VariantType == Variant.Type.Object &&
		data.AsGodotObject() is LoadOrderRow source && IsInstanceValid(source) &&
		IsInsideTree() && source.IsInsideTree() && source.GetParent() == GetParent() && _allowed(source._index, _index);

	public override void _DropData(Vector2 atPosition, Variant data)
	{
		if (_CanDropData(atPosition, data)) _move(((LoadOrderRow)data.AsGodotObject())._index, _index);
	}
}
