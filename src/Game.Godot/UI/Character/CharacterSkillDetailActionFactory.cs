using Game.Core.Model.Skills;

namespace Game.Godot.UI;

public static class CharacterSkillDetailActionFactory
{
	public static DetailPanelAction CreateForgetAction(SkillInstance skill)
	{
		ArgumentNullException.ThrowIfNull(skill);
		var owner = Game.CaptureOwner();
		return new DetailPanelAction(
			"遗忘",
			Game.CharacterService.CanForgetSkill(skill),
			() =>
			{
				if (owner.IsCurrent && Game.CharacterService.TryForgetSkill(skill))
				{
					Game.Audio.PlaySfx("音效.恢复2");
				}
				return Task.CompletedTask;
			});
	}
}
