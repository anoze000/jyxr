using Game.Application;
using Game.Application.Formatters;
using Game.Core.Model.Character;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class ItemTargetCharacterBox : Button
{
	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Label _levelLabel = null!;
	private Label _attackLabel = null!;
	private Label _defenceLabel = null!;
	private ColorRect _disabledOverlay = null!;

	private CharacterInstance? _character;
	private ItemUseTargetCandidate? _candidate;

	[Signal]
	public delegate void TargetSelectedEventHandler(string characterId);

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_nameLabel = GetNode<Label>("%NameLabel");
		_levelLabel = GetNode<Label>("%LevelLabel");
		_attackLabel = GetNode<Label>("%AttackLabel");
		_defenceLabel = GetNode<Label>("%DefenceLabel");
		_disabledOverlay = GetNode<ColorRect>("%DisabledOverlay");
		JianghuBook.PortraitStats(_nameLabel, _levelLabel, _attackLabel, _defenceLabel);
		_nameLabel.ClipText = true;
		_nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		Pressed += OnPressed;
		Refresh();
	}

	public void Setup(CharacterInstance character, ItemUseTargetCandidate candidate)
	{
		ArgumentNullException.ThrowIfNull(character);
		ArgumentNullException.ThrowIfNull(candidate);
		_character = character;
		_candidate = candidate;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _character is null || _candidate is null)
		{
			return;
		}

		_nameLabel.Text = Game.Display.Name(_character);
		_levelLabel.Text = Game.Display.Ui("party.level", _character.Level);
		var combatStats = CharacterCombatStatFormatter.Calculate(_character);
		_attackLabel.Text = Game.Display.Ui("party.attack", combatStats.Attack);
		_defenceLabel.Text = Game.Display.Ui("party.defence", combatStats.Defence);

		_avatar.Texture = AssetResolver.LoadTexture(_character.Portrait);

		var enabled = _candidate.CanUse;
		_avatar.Modulate = enabled ? Colors.White : Colors.Black;
		_disabledOverlay.Visible = !enabled;
		TooltipText = enabled ? Game.Display.Name(_character) : _candidate.Reason;
	}

	private void OnPressed()
	{
		if (_character is null || _candidate is null)
		{
			return;
		}

		if (!_candidate.CanUse)
		{
			UIRoot.Instance.ShowSuggestion(_candidate.Reason);
			return;
		}

		EmitSignal(SignalName.TargetSelected, _character.Id);
	}
}
