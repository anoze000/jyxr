using Game.Core.Definitions;
using Game.Core.Battle;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterTalentBox : VBoxContainer
{
	private RichTextLabel _nameLabel = null!;
	private Label _descriptionLabel = null!;
	private TalentDefinition? _talent;
	private bool _isUnlocked;
	private CharacterInstance? _character;
	private BattleUnit? _unit;
	private RuleTextView? _binding;

	public override void _Ready()
	{
		_nameLabel = GetNode<RichTextLabel>("%NameLabel");
		_descriptionLabel = GetNode<Label>("%DescriptionLabel");
		JianghuBook.TextStyle(_nameLabel);
		JianghuBook.LabelStyle(_descriptionLabel);
		_descriptionLabel.RemoveThemeFontSizeOverride("font_size");
		_descriptionLabel.RemoveThemeConstantOverride("line_spacing");
		Refresh();
	}

	public void Setup(TalentDefinition talent, bool isUnlocked, CharacterInstance? owner = null, BattleUnit? unit = null)
	{
		ArgumentNullException.ThrowIfNull(talent);
		_talent = talent;
		_isUnlocked = isUnlocked;
		_character = owner;
		_unit = unit;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _talent is null)
		{
			return;
		}

		var color = _isUnlocked ? "red" : "yellow";
		var source = _isUnlocked
			? Game.Display.Ui("hero.talent_cost", _talent.Point)
			: Game.Display.Ui("hero.talent_source");
		_nameLabel.Text = JianghuBook.Ink($"[color={color}]{Game.Display.Name(_talent)}[/color] [color=blue]【{source}】[/color]");
		_binding?.Dispose();
		_binding = null;
		_descriptionLabel.Visible = true;
		_descriptionLabel.Text = Game.Display.Description(_talent);
		if (_character == null || Game.ContentRepository.Texts.Find(TextSlot.Talent, _talent.Id) == null) return;
		_binding = new RuleTextView(_descriptionLabel,
			reader => reader.Talent(_talent, _isUnlocked, _character, _unit),
			text =>
			{
				var line = text ?? Game.Display.Description(_talent);
				if (_descriptionLabel.Text != line) _descriptionLabel.Text = line;
			});
	}
}
