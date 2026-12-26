using Game.Application.Formatters;
using Game.Core.Model.Skills;
using Game.Godot.UI.Battle;
using Godot;

namespace Game.Godot.UI;

public partial class SkillTooltip : PanelContainer
{
	private Label _nameLabel = null!;
	private RichTextLabel _contentLabel = null!;

	private SkillInstance? _skill;
	private BattleSkillText? _battle;
	private RuleTextView? _binding;

	public override void _Ready()
	{
		_nameLabel = GetNode<Label>("%NameLabel");
		_contentLabel = GetNode<RichTextLabel>("%ContentLabel");
		if (_battle != null) Game.OnLanguageChanged(this, Refresh);
		Refresh();
	}

	public void Setup(SkillInstance skill, BattleSkillText? battle = null)
	{
		ArgumentNullException.ThrowIfNull(skill);
		_skill = skill;
		_battle = battle;
		Refresh();
	}

	private void Refresh()
	{
		if (!IsInsideTree() || _skill is null)
		{
			return;
		}

		_nameLabel.Text = Game.Display.Name(_skill);
		if (_battle == null)
		{
			Theme = JianghuTheme.Create(Presentation.Reading.VisualArea.Item, ReadingTypography.Current, Game.TextLanguage);
			RemoveThemeStyleboxOverride("panel");
			JianghuBook.LabelStyle(_nameLabel, true);
			_nameLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			_contentLabel.RemoveThemeColorOverride("default_color");
		}
		else
		{
			_nameLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
			if (_battle.IsActive && ReferenceEquals(_skill.Owner, _battle.Unit.Character))
				_nameLabel.Text = BattlePresenter.DescribeCost(_battle.Engine.EvaluateSkillAvailability(
					_battle.State, _battle.Unit.Id, _skill));
			ApplyLabelColor(_nameLabel, ResolveTitleColor(_skill));
			AddThemeStyleboxOverride("panel", JianghuTheme.Flat(new Color("241C18F8"), new Color("C89E65"), 2, 10));
			_contentLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		}
		_binding?.Dispose();
		_binding = null;
		_contentLabel.Visible = true;
		if (RuleTextFormatter.ForSkill(Game.ContentRepository.Texts, _skill) == null)
		{
			ShowText(null);
			return;
		}
		_binding = new RuleTextView(_contentLabel, ReadText, ShowText);
	}

	private string? ReadText(RuleTextFormatter formatter)
	{
		var skill = _skill!;
		if (_battle == null) return formatter.Skill(skill, null, null);
		if (!_battle.IsActive || !ReferenceEquals(skill.Owner, _battle.Unit.Character)) return "";
		var quote = _battle.Engine.EvaluateSkillAvailability(_battle.State, _battle.Unit.Id, skill);
		return formatter.Skill(skill, _battle.Unit, quote) ?? RuleTextFormatter.PriceFallback(quote, Game.Display);
	}

	private void ShowText(string? text)
	{
		var formatted = text ?? SkillDescriptionFormatter.FormatBbCodeCn(_skill!, Game.ContentRepository, Game.SkillMaxLevelPolicy, Game.Display);
		if (_battle == null && text == null) formatted = JianghuBook.Ink(formatted);
		if (_contentLabel.BbcodeEnabled != (text == null)) _contentLabel.BbcodeEnabled = text == null;
		if (_contentLabel.Text != formatted) _contentLabel.Text = formatted;
	}

	private static void ApplyLabelColor(Label label, Color color)
	{
		label.AddThemeColorOverride("font_color", color);

		if (label.LabelSettings is null)
		{
			return;
		}

		var labelSettings = (LabelSettings)label.LabelSettings.Duplicate();
		labelSettings.FontColor = color;
		label.LabelSettings = labelSettings;
	}

	private static Color ResolveTitleColor(SkillInstance skill) =>
		skill switch
		{
			InternalSkillInstance => Colors.Magenta,
			SpecialSkillInstance => Colors.CornflowerBlue,
			FormSkillInstance => Colors.Red,
			_ => Colors.White,
		};
}
