using Godot;

namespace Game.Godot.UI;

public partial class InputNamePanel : Control
{
	private readonly TaskCompletionSource<(string, bool)> _completion = new();
	private bool _edited;
	private Label _hintLabel = null!;
	private LineEdit _nameEdit = null!;
	private TextureButton _ackButton = null!;

	public override void _Ready()
	{
		GetNode<Label>("ContentRoot/AckButton/Label").Text = Game.Display.Ui("panel.confirm");
		_hintLabel = GetNode<Label>("%HintLabel");
		_nameEdit = GetNode<LineEdit>("%NameEdit");
		_ackButton = GetNode<TextureButton>("%AckButton");
		_ackButton.Pressed += Submit;
		_nameEdit.TextSubmitted += _ => Submit();
	}

	public async Task<(string, bool)> AwaitNameAsync(
		string characterId,
		string defaultName = "",
		CancellationToken cancellationToken = default)
	{
		_hintLabel.Text = Game.Display.Ui("hud.rename", characterId);
		_nameEdit.Text = defaultName;
		_nameEdit.GrabFocus();
		_nameEdit.SelectAll();
		Game.OnLanguageChanged(this, () =>
		{
			_hintLabel.Text = Game.Display.Ui("hud.rename", characterId);
			_ackButton.GetNode<Label>("Label").Text = Game.Display.Ui("panel.confirm");
		});
		_nameEdit.TextChanged += _ => _edited = true;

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

	private void Submit()
	{
		if (_completion.TrySetResult((_nameEdit.Text, _edited)))
		{
			QueueFree();
		}
	}
}
