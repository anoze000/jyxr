using Game.Application.Formatters;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class CombatantSelectCard : Button
{
	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Label _levelLabel = null!;
	private Label _attackLabel = null!;
	private Label _defenceLabel = null!;
	private TextureRect _maleLogo = null!;
	private TextureRect _femaleLogo = null!;
	private TextureRect _selectedMark = null!;

	private CharacterInstance? _character;
	private bool _isRequired;
	private bool _isSelected;
	private bool _isForbidden;

	public event Action<string>? SelectionRequested;

	public string CharacterId => _character?.Id ?? string.Empty;

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_nameLabel = GetNode<Label>("%NameLabel");
		_levelLabel = GetNode<Label>("%LevelLabel");
		_attackLabel = GetNode<Label>("%AttackLabel");
		_defenceLabel = GetNode<Label>("%DefenceLabel");
		_maleLogo = GetNode<TextureRect>("%MaleLogo");
		_femaleLogo = GetNode<TextureRect>("%FemaleLogo");
		_selectedMark = GetNode<TextureRect>("%SelectedMark");

		JianghuBook.PortraitStats(_nameLabel, _levelLabel, _attackLabel, _defenceLabel);
		_nameLabel.MaxLinesVisible = 5;
		_selectedMark.SetAnchorsAndOffsetsPreset(LayoutPreset.TopLeft);
		JianghuBook.Place(_selectedMark, 22, 191, 78, 78);
		_nameLabel.Position = new(196, 47);
		_nameLabel.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("251915BF"), Colors.Transparent, 0, 2));
		_levelLabel.GetParent<Control>().Position = new(17, 29);
		foreach (var stats in new[] { _levelLabel, _attackLabel, _defenceLabel })
		{
			stats.AddThemeColorOverride("font_color", new Color("FFEDBF"));
			stats.AddThemeStyleboxOverride("normal", JianghuTheme.Flat(new Color("201913D9"), Colors.Transparent, 0, 2));
		}
		FocusMode = FocusModeEnum.All;
		Pressed += OnPressed;
		Refresh();
	}

	public void Setup(CharacterInstance character, bool isSelected, bool isRequired, bool isForbidden = false)
	{
		ArgumentNullException.ThrowIfNull(character);
		_character = character;
		_isSelected = isSelected;
		_isRequired = isRequired;
		_isForbidden = isForbidden;
		Refresh();
	}

	private void OnPressed()
	{
		if (_character is null || _isRequired || _isForbidden)
		{
			return;
		}

		SelectionRequested?.Invoke(_character.Id);
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _character is null)
		{
			return;
		}

		_nameLabel.Text = Game.Display.Name(_character);
		_levelLabel.Text = Game.Display.Ui("battle.level", _character.Level);
		var combatStats = CharacterCombatStatFormatter.Calculate(_character);
		_attackLabel.Text = Game.Display.Ui("battle.attack", combatStats.Attack);
		_defenceLabel.Text = Game.Display.Ui("battle.defence", combatStats.Defence);
		_selectedMark.Visible = _isSelected;
		Disabled = _isForbidden;
		Modulate = _isForbidden ? new Color(0.55f, 0.55f, 0.55f, 0.8f) : Colors.White;
		TooltipText = _isForbidden
			? Game.Display.Ui("battle.cannot_repeat")
			: _isRequired
				? Game.Display.Ui("battle.required")
				: Game.Display.Name(_character);

		_avatar.Texture = AssetResolver.LoadTexture(_character.Portrait);

		_maleLogo.Visible = _character.Gender == CharacterGender.Male;
		_femaleLogo.Visible = _character.Gender == CharacterGender.Female;
	}
}
