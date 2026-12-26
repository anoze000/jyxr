using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterRosterAvatarButton : Button
{
	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Control _selectedFrame = null!;
	private CharacterInstance? _character;
	private bool _isSelected;

	[Signal]
	public delegate void CharacterSelectedEventHandler(string characterId);

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_nameLabel = GetNode<Label>("%NameLabel");
		_selectedFrame = GetNode<Control>("%SelectedFrame");
		FocusMode = FocusModeEnum.All;
		var focus = new StyleBoxFlat { DrawCenter = false, BorderColor = new Color("FCD482") };
		focus.SetBorderWidthAll(4);
		AddThemeStyleboxOverride("focus", focus);
		Pressed += OnPressed;
		RefreshView();
	}

	public void Setup(CharacterInstance character, bool isSelected)
	{
		ArgumentNullException.ThrowIfNull(character);
		_character = character;
		_isSelected = isSelected;
		RefreshView();
	}

	private void RefreshView()
	{
		if (_character is null || !IsInsideTree())
		{
			return;
		}

		TooltipText = Game.Display.Name(_character);
		_nameLabel.Text = Game.Display.Name(_character);
		_selectedFrame.Visible = _isSelected;

		_avatar.Texture = AssetResolver.LoadTexture(_character.Portrait);
	}

	private void OnPressed()
	{
		if (_character is null)
		{
			return;
		}

		EmitSignal(SignalName.CharacterSelected, _character.Id);
	}
}
