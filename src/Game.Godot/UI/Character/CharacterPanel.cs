using System.Globalization;
using Game.Application;
using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI;

public partial class CharacterPanel : JyPanel
{
	private static IReadOnlyList<(string Label, BattleAiType Value)> BattleAiOptions =>
	[
		(Game.Display.Ui("party.ai_basic"), BattleAiType.Basic),
		(Game.Display.Ui("party.ai_training"), BattleAiType.Training),
		(Game.Display.Ui("party.ai_attack"), BattleAiType.AttackOnly),
		(Game.Display.Ui("party.ai_rest"), BattleAiType.RestOnly),
	];

	private string _characterId = string.Empty;
	private CharacterPanelMode _mode = CharacterPanelMode.Editable;
	private CharacterInstance? _character;
	private BattleUnit? _battleUnit;
	private InfoPanel? _info;
	private string? _infoOwner;

	public string CharacterId
	{
		get => _characterId;
		set
		{
			_characterId = value;
			_character = null;
			_battleUnit = null;
			_mode = CharacterPanelMode.Editable;
			if (IsInsideTree())
			{
				Render();
			}
		}
	}

	private TextureRect _avatar = null!;
	private Label _nameLabel = null!;
	private Label _levelValueLabel = null!;
	private Label _hpValueLabel = null!;
	private Label _mpValueLabel = null!;
	private Label _xpValueLabel = null!;
	private Label _attackValueLabel = null!;
	private Label _defenceValueLabel = null!;
	private OptionButton _battleAiOptionButton = null!;
	private TabContainer _tabContainer = null!;
	private CharacterAttributeTab _attributeTab = null!;
	private SkillTab _skillTab = null!;
	private CharacterTalentTab _talentTab = null!;
	private CharacterBiographyTab _biographyTab = null!;
	private CharacterEquipmentTab _equipmentTab = null!;
	private JyButton _attrButton = null!;
	private JyButton _equipButton = null!;
	private JyButton _talentButton = null!;
	private JyButton _skillButton = null!;
	private JyButton _biographyButton = null!;
	private readonly List<IDisposable> _subscriptions = [];

	public override void _Ready()
	{
		base._Ready();
		void Localize()
		{
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/LevelRow/LevelText").Text = Game.Display.Ui("panel.level");
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/HpRow/HpText").Text = Game.Display.Ui("panel.hp");
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/MpRow/MpText").Text = Game.Display.Ui("panel.mp");
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/XpRow/XpText").Text = Game.Display.Ui("panel.xp");
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/AttackRow/AttackText").Text = Game.Display.Ui("panel.attack");
			GetNode<Label>("ContentRoot/Labels/Stats/StatRows/DefenceRow/DefenceText").Text = Game.Display.Ui("panel.defence");
			GetNode<Label>("ContentRoot/Labels/AiTypeRow/AiTypeTitle").Text = Game.Display.Ui("panel.ai");
		}
		Localize();
		_avatar = GetNode<TextureRect>("%Avatar");
		_avatar.Texture = null;
		_nameLabel = GetNode<Label>("%NameLabel");
		_levelValueLabel = GetNode<Label>("%LevelValueLabel");
		_hpValueLabel = GetNode<Label>("%HpValueLabel");
		_mpValueLabel = GetNode<Label>("%MpValueLabel");
		_xpValueLabel = GetNode<Label>("%XpValueLabel");
		_attackValueLabel = GetNode<Label>("%AttackValueLabel");
		_defenceValueLabel = GetNode<Label>("%DefenceValueLabel");
		_battleAiOptionButton = GetNode<OptionButton>("%BattleAiOptionButton");
		_tabContainer = GetNode<TabContainer>("%TabContainer");
		_attributeTab = GetNode<CharacterAttributeTab>("%AttributeTab");
		_skillTab = GetNode<SkillTab>("%SkillTab");
		_talentTab = GetNode<CharacterTalentTab>("%TalentTab");
		_biographyTab = GetNode<CharacterBiographyTab>("%BiographyTab");
		_equipmentTab = GetNode<CharacterEquipmentTab>("%EquipmentTab");
		_attrButton = GetNode<JyButton>("%AttrButton");
		_equipButton = GetNode<JyButton>("%EquipButton");
		_talentButton = GetNode<JyButton>("%TalentButton");
		_skillButton = GetNode<JyButton>("%SkillButton");
		_biographyButton = GetNode<JyButton>("%BiographyButton");
		_attrButton.Pressed += () => ShowTab(0);
		_equipButton.Pressed += () => ShowTab(1);
		_skillButton.Pressed += () => ShowTab(2);
		_talentButton.Pressed += () => ShowTab(3);
		_biographyButton.Pressed += () => ShowTab(4);
		if (Game.ContentRepository.Panels.Has(InfoPage.Character))
		{
			_info = new InfoPanel();
			_tabContainer.AddChild(_info);
			InfoPanel.Switch(GetNode<Control>("ContentRoot/Buttons"), Game.Display.Ui("hero.details"), 610, 316,
				() => ShowTab(_tabContainer.GetTabCount() - 1));
		}
		_skillTab.SkillToggleRequested += OnSkillToggleRequested;
		_skillTab.SkillDetailRequested += OnSkillDetailRequested;
		_battleAiOptionButton.ItemSelected += OnBattleAiSelected;
		_subscriptions.Add(Game.Session.Events.Subscribe<CharacterChangedEvent>(OnCharacterChanged));

		OptionButtonBinder.PopulateEnum(_battleAiOptionButton, BattleAiOptions);
		Game.OnLanguageChanged(this, () =>
		{
			Localize();
			OptionButtonBinder.PopulateEnum(_battleAiOptionButton, BattleAiOptions);
			if (ResolveCharacter() != null) Render();
		});

		if (!string.IsNullOrWhiteSpace(CharacterId))
		{
			Render();
		}
	}

	public override void HandleBack()
	{
		if (!_attributeTab.TryCloseAssignStatWidget())
		{
			base.HandleBack();
		}
	}

	public void Configure(
		CharacterInstance character,
		CharacterPanelMode mode = CharacterPanelMode.Editable,
		BattleUnit? battleUnit = null)
	{
		ArgumentNullException.ThrowIfNull(character);
		_character = character;
		_characterId = character.Id;
		_mode = mode;
		_battleUnit = battleUnit;
		if (IsInsideTree())
		{
			Render();
		}
	}

	public override void _ExitTree()
	{
		foreach (var subscription in _subscriptions)
		{
			subscription.Dispose();
		}

		_subscriptions.Clear();
	}

	private void Render()
	{
		var character = ResolveCharacter();
		if (character is null)
		{
			throw new InvalidOperationException("CharacterPanel.CharacterId is required.");
		}

		_avatar.Texture = AssetResolver.LoadTexture(character.Portrait);

		_nameLabel.TooltipText = _nameLabel.Text = Game.Display.Name(character);
		_levelValueLabel.Text = character.Level.ToString(CultureInfo.InvariantCulture);
		_hpValueLabel.Text = _battleUnit is null
			? ToDisplayStat(character.GetStat(StatType.MaxHp)).ToString(CultureInfo.InvariantCulture)
			: $"{_battleUnit.Hp}/{_battleUnit.MaxHp}";
		_mpValueLabel.Text = _battleUnit is null
			? ToDisplayStat(character.GetStat(StatType.MaxMp)).ToString(CultureInfo.InvariantCulture)
			: $"{_battleUnit.Mp}/{_battleUnit.MaxMp}";
		_xpValueLabel.Text = character.Level >= Math.Min(Game.Config.MaxLevel, character.Growth?.MaxLevel ?? int.MaxValue)
			? "-/-"
			: FormatExperienceProgress(character);
		var combatStats = CharacterCombatStatFormatter.Calculate(character);
		_attackValueLabel.Text = combatStats.Attack.ToString(CultureInfo.InvariantCulture);
		_defenceValueLabel.Text = combatStats.Defence.ToString(CultureInfo.InvariantCulture);

		var isReadOnly = _mode == CharacterPanelMode.ReadOnly;
		_battleAiOptionButton.Disabled = isReadOnly;
		OptionButtonBinder.SelectEnumNoSignal(_battleAiOptionButton, character.AiType);
		_attributeTab.IsReadOnly = isReadOnly;
		_equipmentTab.IsReadOnly = isReadOnly;
		_skillTab.IsReadOnly = isReadOnly;
		_attributeTab.Setup(character);
		_equipmentTab.Setup(character);
		_skillTab.Setup(character);
		_talentTab.Setup(character, _battleUnit);
		_biographyTab.Setup(character);
		if (_info != null)
		{
			var unit = _battleUnit;
			string key = unit?.Id ?? character.Id;
			_info.Bind(reader => reader.Character(character, unit), _infoOwner != key);
			_infoOwner = key;
		}
		ShowTab(_tabContainer.CurrentTab);
		if (CustomPage != null) LayoutStats(character, combatStats);
	}

	// Battle reuses the illustrated sheet, never the editable roster layout or roster actions.
	internal void ArrangeSheet(string key)
	{
		var root = GetNode<Control>("ContentRoot");
		var avatar = root.GetNode<Control>("AvatarBox");
		avatar.Scale = new(.51f, .51f);
		avatar.Position = new(173, 152);
		var summary = root.GetNode<Control>("Labels");
		summary.Position = new(228, 526);
		summary.GetNode<Panel>("SummaryBackground").Hide();
		foreach (var label in summary.FindChildren("*", "Label").OfType<Label>())
			JianghuBook.LabelStyle(label, label == _nameLabel);
		_nameLabel.ClipText = true;
		_nameLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
		_battleAiOptionButton.AddThemeFontSizeOverride("font_size", 25);
		_tabContainer.Position = new(563, 365);
		var buttons = root.GetNode<Control>("Buttons");
		int i = 0;
		foreach (var button in new[] { _attrButton, _equipButton, _skillButton, _talentButton, _biographyButton })
		{
			button.Position = new(573 + i++ * 185, 154);
			button.Scale = new(.85f, .85f);
		}
		if (_info != null)
		{
			var more = buttons.GetNode<Button>("InfoSwitch");
			more.Position = new(1538, 251);
			Game.OnLanguageChanged(more, () => more.Text = Game.Display.Ui("hero.details"));
		}
		JianghuBook.Open(this, key, Presentation.Reading.VisualArea.Character, 554);
		var themes = UIRoot.Instance.Themes;
		themes.Mount(_attributeTab, "biography");
		themes.Mount(_biographyTab, "biography");
		themes.Mount(_equipmentTab, "equipment");
		themes.Mount(_talentTab, "talent");
		themes.Mount(_skillTab, "skills");
	}

	internal void EnableRosterLayout(CharacterRosterPanel roster, Control strip)
	{
		ArrangeSheet("roster");
		UIRoot.Instance.Themes.Mount(strip, "roster");
		EnableLayout("roster", () =>
		{
			if (ResolveCharacter() is { } character)
				LayoutStats(character, CharacterCombatStatFormatter.Calculate(character));
		}, key =>
		{
			if (key is "previous" or "next") roster.StepMember(key == "next" ? 1 : -1);
			else ShowTab(key == "equipment" ? 1 : 2);
		}, strip);
	}

	private void LayoutStats(CharacterInstance character, CharacterCombatStatDisplay stats) =>
		CustomPage?.Character(_avatar.Texture, field => field switch
	{
		"name" => _nameLabel.Text,
		"level" => Stat("level", _levelValueLabel),
		"hp" => Stat("hp", _hpValueLabel),
		"mp" => Stat("mp", _mpValueLabel),
		"xp" => Stat("xp", _xpValueLabel),
		"attack" => Stat("attack", _attackValueLabel),
		"defence" => Stat("defence", _defenceValueLabel),
		_ => throw new ArgumentException(field)
	}, new()
	{
		["name"] = ExpressionValue.FromString(_nameLabel.Text),
		["level"] = ExpressionValue.FromNumber(character.Level),
		["hp"] = ExpressionValue.FromNumber(ToDisplayStat(character.GetStat(StatType.MaxHp))),
		["mp"] = ExpressionValue.FromNumber(ToDisplayStat(character.GetStat(StatType.MaxMp))),
		["attack"] = ExpressionValue.FromNumber(stats.Attack),
		["defence"] = ExpressionValue.FromNumber(stats.Defence)
	});

	private static string Stat(string key, Label value) => $"{Game.Display.Ui("panel." + key)}  {value.Text}";

	private void ShowTab(int index)
	{
		_tabContainer.CurrentTab = index;
	}

	private void OnSkillToggleRequested(SkillInstance skill)
	{
		if (_mode == CharacterPanelMode.ReadOnly)
		{
			return;
		}

		switch (skill)
		{
			case ExternalSkillInstance externalSkill:
				Game.CharacterService.SetExternalSkillActive(CharacterId, externalSkill.Id, !externalSkill.IsActive);
				break;
			case SpecialSkillInstance specialSkill:
				Game.CharacterService.SetSpecialSkillActive(CharacterId, specialSkill.Id, !specialSkill.IsActive);
				break;
			case FormSkillInstance formSkill:
				Game.CharacterService.SetFormSkillActive(CharacterId, formSkill.SourceSkillId, formSkill.Id, !formSkill.IsEnabled);
				break;
			case InternalSkillInstance internalSkill when !internalSkill.IsEquipped:
				Game.CharacterService.EquipInternalSkill(CharacterId, internalSkill.Id);
				break;
		}
	}

	private void OnSkillDetailRequested(SkillInstance skill)
	{
		var selected = ResolveCharacter();
		var action = _mode == CharacterPanelMode.ReadOnly
			? null
			: CharacterSkillDetailActionFactory.CreateForgetAction(skill,
				() => IsInsideTree() && !IsQueuedForDeletion() && _skillTab.IsVisibleInTree() &&
					_mode == CharacterPanelMode.Editable && ReferenceEquals(selected, ResolveCharacter()));
		UIRoot.Instance.ShowSkillDetailPanel(skill, action);
	}

	private void OnBattleAiSelected(long index)
	{
		if (_mode == CharacterPanelMode.ReadOnly)
		{
			return;
		}

		var character = ResolveCharacter();
		if (character is null)
		{
			return;
		}

		var aiType = OptionButtonBinder.ReadSelectedEnum(_battleAiOptionButton, character.AiType);
		Game.CharacterService.SetBattleAiType(CharacterId, aiType);
	}

	private void OnCharacterChanged(CharacterChangedEvent sessionEvent)
	{
		if (!string.Equals(sessionEvent.CharacterId, CharacterId, StringComparison.Ordinal))
		{
			return;
		}

		Render();
	}

	private CharacterInstance? ResolveCharacter()
	{
		if (_character is not null)
		{
			return _character;
		}

		return string.IsNullOrWhiteSpace(CharacterId)
			? null
			: Game.State.Party.GetMember(CharacterId);
	}

	private static string FormatExperienceProgress(CharacterInstance character)
	{
		var experienceProgress = character.ExperienceProgress(Game.Config.MaxLevel);
		return $"{experienceProgress.CurrentExperience}/{experienceProgress.NextLevelExperience}";
	}

	private static int ToDisplayStat(double value) => Mathf.RoundToInt(value);
}
