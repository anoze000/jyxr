using Game.Application;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterTalentTab : Control
{
	[Export]
	public PackedScene TalentBoxScene { get; set; } = null!;

	private Label _pointLabel = null!;
	private VBoxContainer _container = null!;

	public override void _Ready()
	{
		_pointLabel = GetNode<Label>("%PointLabel");
		_container = GetNode<VBoxContainer>("%TalentContainer");
		JianghuBook.LabelStyle(_pointLabel, true);
		_pointLabel.AddThemeFontSizeOverride("font_size", 37);
		JianghuBook.Place(_pointLabel, 19, -6, 962, 56);
		JianghuBook.Place(_container.GetParent<ScrollContainer>(), 25, 68, 1102, 418);
	}

	public void Setup(CharacterInstance character, BattleUnit? unit = null)
	{
		ArgumentNullException.ThrowIfNull(character);

		var spentPoints = CharacterService.GetSpentTalentPoints(character);
		var wuxuePoints = Game.CharacterService.GetTalentPointCapacity(character);
		var unlockedIds = new HashSet<string>(
			character.UnlockedTalents.Select(static talent => talent.Id),
			StringComparer.Ordinal);
		var talents = character.UnlockedTalents
			.Concat(character.CandidateTalents)
			.GroupBy(static talent => talent.Id, StringComparer.Ordinal)
			.Select(static group => group.First())
			.OrderByDescending(talent => unlockedIds.Contains(talent.Id))
			.ThenBy(talent => talent.Name, StringComparer.Ordinal)
			.ToArray();

		_pointLabel.Text = Game.Display.Ui("hero.knowledge", spentPoints, wuxuePoints);
		foreach (var child in _container.GetChildren())
		{
			child.QueueFree();
		}

		foreach (var talent in talents)
		{
			_container.AddChild(CreateTalentBox(talent, unlockedIds.Contains(talent.Id), character, unit));
		}
	}

	private CharacterTalentBox CreateTalentBox(TalentDefinition talent, bool isUnlocked, CharacterInstance owner, BattleUnit? unit)
	{
		if (TalentBoxScene is null)
		{
			throw new InvalidOperationException("TalentBoxScene is not assigned.");
		}

		var instance = TalentBoxScene.Instantiate();
		if (instance is not CharacterTalentBox talentBox)
		{
			instance.QueueFree();
			throw new InvalidOperationException("TalentBox scene root must be CharacterTalentBox.");
		}

		talentBox.Setup(talent, isUnlocked, owner, unit);
		return talentBox;
	}
}
