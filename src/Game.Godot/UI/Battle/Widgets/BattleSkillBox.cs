using Game.Core.Model.Skills;
using Game.Core.Battle;
using Game.Godot.Resources;
using Game.Godot.UI;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleSkillBox : Button
{
	private static readonly Color DisabledModulate = new(0.35f, 0.35f, 0.35f, 0.95f);

	[Export]
	public PackedScene TooltipScene { get; set; } = null!;

	private TextureRect _avatar = null!;
	private TextureRect _sealOverlay = null!;
	private Label _nameLabel = null!;
	private Label _formNameLabel = null!;

	private SkillInstance? _skill;
	private BattleSkillText? _battle;
	private BattleSkillAvailability? _availability;

	public override void _Ready()
	{
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_sealOverlay = GetNode<TextureRect>("%SealOverlay");
		_nameLabel = GetNode<Label>("%NameLabel");
		_formNameLabel = GetNode<Label>("%FormNameLabel");
		foreach (var label in new[] { _nameLabel, _formNameLabel })
		{
			JianghuTheme.Caption(label, 30);
			label.AddThemeConstantOverride("line_spacing", -9);
			label.MaxLinesVisible = 5;
			JianghuBook.Place(label, label == _nameLabel ? -32 : 1, -14, 34, 174);
		}
		Game.OnLanguageChanged(this, () =>
		{
			if (_skill != null) ApplySplitName(Game.Display.Name(_skill));
		});
		Refresh();
	}

	public void Setup(SkillInstance skill, bool selected, BattleSkillAvailability availability, BattleSkillText? battle = null)
	{
		ArgumentNullException.ThrowIfNull(skill);
		ArgumentNullException.ThrowIfNull(availability);
		_skill = skill;
		_battle = battle;
		_availability = availability;
		SetPressedNoSignal(selected);
		Refresh();
	}

	public override GodotObject? _MakeCustomTooltip(string forText)
	{
		if (_skill is null)
		{
			return null;
		}

		if (TooltipScene.Instantiate() is not SkillTooltip tooltip)
		{
			throw new InvalidOperationException("SkillTooltip scene root must be SkillTooltip.");
		}

		tooltip.Setup(_skill, _battle);
		return tooltip;
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _skill is null)
		{
			return;
		}

		var available = _availability?.IsAvailable == true;
		Disabled = !available;
		MouseDefaultCursorShape = available
			? CursorShape.PointingHand
			: CursorShape.Arrow;
		Modulate = available
			? Colors.White
			: DisabledModulate;
		_avatar.Texture = AssetResolver.LoadTexture(_skill.Icon);
		_sealOverlay.Visible = _availability?.IsSealed == true;
		ApplySplitName(Game.Display.Name(_skill));
	}

	internal static string Short(string value, int limit)
	{
		var text = new System.Globalization.StringInfo(value);
		return text.LengthInTextElements <= limit ? value : text.SubstringByTextElements(0, limit - 1) + "…";
	}

	private void ApplySplitName(string skillName)
	{
		TooltipText = _availability == null ? skillName : BattlePresenter.DescribeCost(_availability);
		var face = LocaleFonts.Select("skill", Game.TextLanguage, "battle");
		_nameLabel.AddThemeFontOverride("font", face);
		_formNameLabel.AddThemeFontOverride("font", face);
		var segments = skillName.Split('.', 2, StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
		_nameLabel.Position = new(segments.Length == 2 ? -70 : -34, -14);
		_formNameLabel.Position = new(-34, -14);
		if (segments.Length == 2)
		{
			_nameLabel.Text = Short(segments[0], 5);
			_formNameLabel.Text = Short(segments[1], 5);
			_formNameLabel.Visible = true;
			return;
		}

		_nameLabel.Text = Short(skillName, 5);
		_formNameLabel.Text = string.Empty;
		_formNameLabel.Visible = false;
	}
}
