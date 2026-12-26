using Game.Application;
using Godot;

namespace Game.Godot.UI;

public partial class GameFinScreen : Control
{
	private Game.StateOwner _owner;
	private TextureButton _mainMenuButton = null!;

	public override void _Ready()
	{
		_owner = Game.CaptureOwner();
		_mainMenuButton = GetNode<TextureButton>("%MainMenuButton");
		var title = GetNode<Label>("ContentRoot/Label");
		var text = _mainMenuButton.GetNode<Label>("Label");
		JianghuBook.Place(title, 210, 351, 1500, 228);
		title.HorizontalAlignment = HorizontalAlignment.Center;
		JianghuTheme.Caption(title, 116, true);
		JianghuBook.Place(_mainMenuButton, 708, 807, 504, 116);
		JianghuTheme.Field(this, "ending");
		JianghuTheme.InkAction(_mainMenuButton, 48);
		void Localize()
		{
			title.Text = Game.Display.Ui("panel.fin");
			text.Text = Game.Display.Ui("panel.menu");
		}
		Localize();
		Game.OnLanguageChanged(this, Localize);
		_mainMenuButton.GrabFocus();
		_mainMenuButton.Pressed += OnMainMenuPressed;
		UIRoot.Instance.SetHudSuppressed(true);
	}

	private void OnMainMenuPressed()
	{
		if (!_owner.IsAlive(this) || _mainMenuButton.Disabled || !UIRoot.Instance.CanRestoreFocus(this)) return;
		_mainMenuButton.Disabled = true;
		GameFlow.ReturnToMainMenu();
	}
}
