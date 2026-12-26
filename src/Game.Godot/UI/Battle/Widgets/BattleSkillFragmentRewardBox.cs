using Game.Application;
using Game.Core.Definitions;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleSkillFragmentRewardBox : Panel
{
	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private BattleSettlementSkillFragmentRewardView? _reward;

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_nameLabel = GetNode<Label>("%NameLabel");
		JianghuBook.ItemName(_nameLabel);
		Refresh();
	}

	public void Setup(BattleSettlementSkillFragmentRewardView reward)
	{
		ArgumentNullException.ThrowIfNull(reward);
		_reward = reward;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _reward is null)
		{
			return;
		}

		var description = BuildDescription(_reward);
		TooltipText = description;
		_avatar.Texture = ResolveIcon(_reward);
		_nameLabel.Text = _reward.DisplayName;
		_nameLabel.TooltipText = description;
	}

	internal static string BuildDescription(BattleSettlementSkillFragmentRewardView reward)
	{
		var skillKind = reward.Kind switch
		{
			SkillFragmentKind.External => Game.Display.Ui("battle.external"),
			SkillFragmentKind.Internal => Game.Display.Ui("battle.internal"),
			_ => Game.Display.Ui("battle.skill"),
		};
		var levelText = Game.Display.Ui("battle.fragment_level", reward.Quantity);
		return Game.Display.Ui("battle.fragment_tooltip", reward.DisplayName, skillKind, levelText);
	}

	private static Texture2D? ResolveIcon(BattleSettlementSkillFragmentRewardView reward) =>
		reward.Kind switch
		{
			SkillFragmentKind.External when Game.ContentRepository.TryGetExternalSkill(reward.SkillId, out var skill) =>
				AssetResolver.LoadTexture(skill.Icon),
			SkillFragmentKind.Internal when Game.ContentRepository.TryGetInternalSkill(reward.SkillId, out var skill) =>
				AssetResolver.LoadTexture(skill.Icon),
			_ => null,
		};
}
