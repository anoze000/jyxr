using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class SelectHeadPanel : Control
{
	private readonly TaskCompletionSource<string> _completion = new();
	private string _selectedHead = string.Empty;
	internal PortraitSelection Selection { get; set; } = null!;
	private VirtualGrid _headContainer = null!;
	private TextureButton _ackButton = null!;

	[Export]
	public PackedScene SelectHeadSlotScene { get; set; } = null!;

	public override void _Ready()
	{
		GetNode<Label>("%HintLabel").Text = Game.Display.Ui("panel.avatar");
		_headContainer = GetNode<VirtualGrid>("%HeadContainer");
		_ackButton = GetNode<TextureButton>("%AckButton");
		_ackButton.Disabled = true;
		_ackButton.Pressed += Submit;
		Game.OnLanguageChanged(this, () => GetNode<Label>("%HintLabel").Text = Game.Display.Ui("panel.avatar"));
		FillHeads();
	}

	public async Task<string> AwaitHeadAsync(CancellationToken cancellationToken = default)
	{
		using var registration = cancellationToken.CanBeCanceled
			? cancellationToken.Register(() =>
			{
				if (_completion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(this))
				{
					QueueFree();
				}
			})
			: default;

		return await _completion.Task;
	}

	public override void _ExitTree()
	{
		if (!_completion.Task.IsCompleted)
		{
			_completion.TrySetCanceled();
		}
	}

	private void FillHeads()
	{
		bool initial = true;
		_headContainer.SetItems(Selection.Choices, CreateHeadSlot, (slot, head, index) =>
		{
			slot.Setup(head, Selection.Load(head), head == _selectedHead, Selection.Local);
			if (initial && index == 0 && slot.IsVisibleInTree())
			{
				initial = false;
				slot.GrabFocus();
			}
		});
	}

	private SelectHeadSlot CreateHeadSlot()
	{
		if (SelectHeadSlotScene.Instantiate() is not SelectHeadSlot slot)
		{
			throw new InvalidOperationException("Select head slot scene root must be SelectHeadSlot.");
		}

		slot.Pressed += () => SelectHead(slot.PortraitId);
		return slot;
	}

	private void SelectHead(string head)
	{
		if (!Selection.IsCurrent || IsQueuedForDeletion()) return;
		_selectedHead = head;
		_ackButton.Disabled = false;
		_headContainer.RefreshItems();
	}

	private void Submit()
	{
		if (!Selection.IsCurrent || !IsInsideTree() || IsQueuedForDeletion())
		{
			_completion.TrySetCanceled();
			if (IsInsideTree()) QueueFree();
			return;
		}
		if (string.IsNullOrWhiteSpace(_selectedHead))
		{
			return;
		}

		if (_completion.TrySetResult(_selectedHead))
		{
			QueueFree();
		}
	}
}
