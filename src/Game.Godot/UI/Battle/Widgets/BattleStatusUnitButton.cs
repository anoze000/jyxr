using Game.Core.Battle;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleStatusUnitButton : Button
{
	private static readonly Color PlayerColor = new(1f, 1f, 0f, 1f);
	private static readonly Color EnemyColor = Colors.Red;

	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Label _hpLabel = null!;
	private Control _selectedFrame = null!;
	private BattleUnit? _unit;
	private bool _isPlayerTeam;
	private bool _isSelected;

	[Signal]
	public delegate void UnitSelectedEventHandler(string unitId);

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_nameLabel = GetNode<Label>("%NameLabel");
		_hpLabel = GetNode<Label>("%HpLabel");
		_selectedFrame = GetNode<Control>("%SelectedFrame");
		FocusMode = FocusModeEnum.All;
		_hpLabel.ClipText = true;
		Pressed += OnPressed;
		RefreshView();
	}

	public void Setup(BattleUnit unit, bool isPlayerTeam, bool isSelected)
	{
		ArgumentNullException.ThrowIfNull(unit);
		_unit = unit;
		_isPlayerTeam = isPlayerTeam;
		_isSelected = isSelected;
		RefreshView();
	}

	private void RefreshView()
	{
		if (_unit is null || !IsInsideTree())
		{
			return;
		}

		TooltipText = Game.Display.Name(_unit.Character) + "\n" +
			BattleUnitView.Vitals(_unit.Hp, _unit.MaxHp, _unit.Mp, _unit.MaxMp, _unit.Rage);
		_nameLabel.Text = Game.Display.Name(_unit.Character);
		_nameLabel.AddThemeColorOverride("font_color", ResolveTeamColor());
		_hpLabel.Text = $"{_unit.Hp}/{_unit.MaxHp}";
		_selectedFrame.Visible = _isSelected;
		Modulate = _unit.IsAlive ? Colors.White : new Color(0.55f, 0.55f, 0.55f, 0.85f);

		_avatar.Texture = AssetResolver.LoadTexture(_unit.Character.Portrait);
	}

	private Color ResolveTeamColor() => _isPlayerTeam ? PlayerColor : EnemyColor;

	private void OnPressed()
	{
		if (_unit is null)
		{
			return;
		}

		EmitSignal(SignalName.UnitSelected, _unit.Id);
	}
}
