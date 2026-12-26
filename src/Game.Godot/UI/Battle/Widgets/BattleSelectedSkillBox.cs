using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Game.Godot.UI;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleSelectedSkillBox : JyButton
{
	[Export]
	public PackedScene TooltipScene { get; set; } = null!;

	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Label _formNameLabel = null!;

	private SkillInstance? _skill;
	private BattleSkillText? _battle;

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%SelectedSkillIcon");
		_nameLabel = GetNode<Label>("%SelectedSkillNameLabel");
		_formNameLabel = GetNode<Label>("%SelectedSkillFormNameLabel");
		foreach (var label in new[] { _nameLabel, _formNameLabel })
		{
			JianghuTheme.Caption(label, 36);
			label.AddThemeConstantOverride("line_spacing", -10);
			label.MaxLinesVisible = 6;
		}
		Pressed += ShowSkillTooltip;
		Game.OnLanguageChanged(this, Refresh);
		Refresh();
	}

	public void Setup(SkillInstance? skill, BattleSkillText? battle = null)
	{
		_skill = skill;
		_battle = battle;
		Refresh();
	}

	private void ShowSkillTooltip()
	{
		if (_skill is null)
		{
			return;
		}

		if (CreateTooltip() is not { } tooltip)
		{
			return;
		}

		var popup = new PopupPanel { Theme = LocaleFonts.Live };
		popup.PopupHide += popup.QueueFree;
		popup.AddChild(tooltip);
		AddChild(popup);
		PopupTooltip(popup, tooltip);
	}

	private SkillTooltip? CreateTooltip()
	{
		if (_skill is null)
		{
			return null;
		}

		if (TooltipScene is null)
		{
			throw new InvalidOperationException("TooltipScene is not assigned.");
		}

		if (TooltipScene.Instantiate() is not SkillTooltip tooltip)
		{
			throw new InvalidOperationException("SkillTooltip scene root must be SkillTooltip.");
		}

		tooltip.Setup(_skill, _battle);
		return tooltip;
	}

	private void PopupTooltip(PopupPanel popup, Control tooltip)
	{
		var bounds = GetViewportRect();
		var source = GetGlobalRect();
		var size = tooltip.GetCombinedMinimumSize().Min(bounds.Size);
		var x = source.End.X + 12;
		if (x + size.X > bounds.End.X) x = source.Position.X - 12 - size.X;
		var origin = new Vector2(x, source.Position.Y).Clamp(bounds.Position, bounds.End - size);
		popup.Popup(new Rect2I((Vector2I)origin, (Vector2I)size));
	}

	private void Refresh()
	{
		if (!IsInsideTree())
		{
			return;
		}

		var face = LocaleFonts.Select("skill", Game.TextLanguage, "battle");
		_nameLabel.AddThemeFontOverride("font", face);
		_formNameLabel.AddThemeFontOverride("font", face);
		Disabled = _skill is null;
		MouseDefaultCursorShape = _skill is null
			? CursorShape.Arrow
			: CursorShape.PointingHand;

		if (_skill is null)
		{
			_avatar.Texture = null;
			_nameLabel.Text = Game.Display.Ui("battle.unselected");
			_formNameLabel.Text = string.Empty;
			return;
		}

		_avatar.Texture = AssetResolver.LoadTexture(_skill.Icon);
		ApplySplitName(Game.Display.Name(_skill));
	}

	private void ApplySplitName(string skillName)
	{
		var segments = skillName.Split('.', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		_nameLabel.Position = new(segments.Length == 2 ? -46 : -3, 0);
		_formNameLabel.Position = new(-3, 0);
		if (segments.Length == 2)
		{
			_nameLabel.Text = BattleSkillBox.Short(segments[0], 6);
			_formNameLabel.Text = BattleSkillBox.Short(segments[1], 6);
			return;
		}

		_nameLabel.Text = BattleSkillBox.Short(skillName, 6);
		_formNameLabel.Text = string.Empty;
	}
}
