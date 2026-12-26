using Game.Core.Model.Skills;

namespace Game.Godot.UI;

public static class CharacterSkillDetailActionFactory
{
	public static DetailPanelAction CreateForgetAction(SkillInstance skill, Func<bool>? current = null)
	{
		ArgumentNullException.ThrowIfNull(skill);
		var owner = Game.CaptureOwner();
		return new DetailPanelAction(
			Game.Display.Ui("hero.forget"),
			Game.CharacterService.CanForgetSkill(skill),
			() =>
			{
				if (owner.IsCurrent && current?.Invoke() != false && Game.CharacterService.TryForgetSkill(skill))
				{
					Game.Audio.PlaySfx("音效.恢复2");
				}
				return Task.CompletedTask;
			});
	}
}
