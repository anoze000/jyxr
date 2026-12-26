using Game.Core.Battle;
using Game.Presentation.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed record BattleActionPanelView(
	BattleSelectedSkillBox SelectedSkillBox,
	BaseButton MoveButton,
	BaseButton StatusButton,
	BaseButton ItemButton,
	BaseButton RestButton,
	BaseButton EndButton,
	BaseButton SurrenderButton,
	BattleActionDrawer ActionDrawer,
	HBoxContainer ListContainer,
	PanelHost Panels);

internal sealed record BattleActionPanelScenes(
	PackedScene SkillBox,
	PackedScene ItemPanel,
	PackedScene StatusPanel);

internal sealed class BattleActionPanelController(
	int playerTeam,
	Func<BattleState?> getState,
	Func<BattleEngine?> getEngine,
	Action<BattleUiIntent> dispatch,
	Action requestSurrender,
	BattleActionPanelView view,
	BattleActionPanelScenes scenes) : IDisposable
{
	private ButtonGroup? _skillButtonGroup;

	public void Dispose()
	{
		_skillButtonGroup?.Dispose();
		_skillButtonGroup = null;
	}

	public void BindButtons()
	{
		view.MoveButton.Pressed += () => dispatch(new BattleUiIntent.SelectMove());
		view.StatusButton.Pressed += () => dispatch(new BattleUiIntent.OpenStatus());
		view.ItemButton.Pressed += () => dispatch(new BattleUiIntent.OpenItems());
		view.RestButton.Pressed += () => dispatch(new BattleUiIntent.Rest());
		view.EndButton.Pressed += () => dispatch(new BattleUiIntent.EndAction());
		view.SurrenderButton.Pressed += requestSurrender;
	}

	public void Render(BattleInteractionState interaction, bool refreshList = true)
	{
		RefreshSelectedSkill(interaction);
		RefreshActions(interaction.Capabilities);
		if (refreshList)
		{
			RefreshList(interaction);
		}
		RefreshAvatar();
	}

	public void RefreshActions(BattleUiCapabilities capabilities)
	{
		view.MoveButton.Disabled = !capabilities.CanSelectMove;
		view.StatusButton.Disabled = !capabilities.CanOpenStatus;
		view.ItemButton.Disabled = !capabilities.CanOpenItem;
		view.RestButton.Disabled = !capabilities.CanRest;
		view.EndButton.Disabled = !capabilities.CanEndAction;
		view.SurrenderButton.Disabled = !capabilities.CanSurrender;
		view.SurrenderButton.Visible = capabilities.CanSurrender;
		if (!capabilities.CanSelectSkill)
		{
			foreach (var child in view.ListContainer.GetChildren().OfType<BaseButton>())
			{
				child.Disabled = true;
			}
		}
	}

	public async Task<InventoryEntry?> ShowItemPanelAsync()
	{
		var itemEntries = BattlePresenter.CreateItemList(GameRoot.State.Inventory)
			.Select(static item => item.Entry)
			.ToArray();
		if (itemEntries.Length == 0)
		{
			UIRoot.Instance.ShowSuggestion(GameRoot.Display.Ui("battle.no_item"));
			return null;
		}

		var instance = scenes.ItemPanel.Instantiate();
		if (instance is not BattleItemPanel panel)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle item panel scene root must be BattleItemPanel.");
		}

		var field = getState();
		var actor = field == null ? null : BattlePresenter.TryGetActingUnit(field);
		panel.Configure(itemEntries, entry => field != null && actor != null && getState() == field &&
			BattlePresenter.TryGetActingUnit(field) == actor &&
			field.Units.Any(target => BattleItemTargeting.Check(field, actor, target, entry.Definition) == null));
		view.Panels.Add(panel);
		return await panel.AwaitSelectionAsync();
	}

	public void ShowStatusPanel()
	{
		var state = getState();
		if (state is null)
		{
			return;
		}

		var instance = scenes.StatusPanel.Instantiate();
		if (instance is not BattleStatusPanel panel)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle status panel scene root must be BattleStatusPanel.");
		}

		panel.Configure(state, playerTeam);
		view.Panels.Add(panel);
	}

	private void RefreshSelectedSkill(BattleInteractionState interaction)
	{
		var state = getState();
		var actingUnit = state is null ? null : BattlePresenter.TryGetActingUnit(state);
		view.SelectedSkillBox.Setup(ResolvePreviewSkill(actingUnit, interaction.SelectedSkill),
			SkillContext(state, actingUnit));
	}

	private BattleSkillText? SkillContext(BattleState? state, BattleUnit? unit)
	{
		return state != null && unit != null && getEngine() is { } engine
			? new BattleSkillText(state, engine, unit) : null;
	}

	private void RefreshList(BattleInteractionState interaction)
	{
		ClearChildren(view.ListContainer);
		_skillButtonGroup?.Dispose();
		_skillButtonGroup = null;
		var state = getState();
		var actingUnit = state is null ? null : BattlePresenter.TryGetActingUnit(state);
		if (actingUnit is null || actingUnit.Team != playerTeam)
		{
			AddListLabel(GameRoot.Display.Ui("battle.no_choices"));
			return;
		}

		if (interaction.Kind == BattleFlowStateKind.SelectingItem)
		{
			AddListLabel(GameRoot.Display.Ui("battle.select_item"));
			return;
		}

		if (interaction.Kind == BattleFlowStateKind.SelectingItemTarget)
		{
			AddListLabel(interaction.SelectedItem is null
				? GameRoot.Display.Ui("battle.click_target")
				: interaction.SelectedItem.Definition.Access?.Area is { } area
					? GameRoot.Display.Ui("battle.center", Game.Display.Name(interaction.SelectedItem.Definition), area.Range)
					: GameRoot.Display.Ui("battle.use_item", Game.Display.Name(interaction.SelectedItem.Definition)));
			return;
		}

		foreach (var skillView in GetSkillOptions(actingUnit))
		{
			AddSkillButton(skillView, interaction, SkillContext(state, actingUnit));
		}
	}

	private void RefreshAvatar()
	{
		var state = getState();
		var actingUnit = state is null ? null : BattlePresenter.TryGetActingUnit(state);
		view.ActionDrawer.SetAvatar(
			actingUnit is null ? null : AssetResolver.LoadTexture(actingUnit.Character.Portrait));
	}

	private SkillInstance? ResolvePreviewSkill(BattleUnit? actingUnit, SkillInstance? selectedSkill)
	{
		if (actingUnit is null)
		{
			return null;
		}

		var skillOptions = GetSkillOptions(actingUnit);
		if (selectedSkill is { } selected && skillOptions.Any(view =>
				view.IsAvailable && ReferenceEquals(view.Skill, selected)))
		{
			return selected;
		}

		if (!string.IsNullOrWhiteSpace(actingUnit.LastUsedSkillId))
		{
			var lastUsed = skillOptions.FirstOrDefault(view =>
				view.IsAvailable && view.Skill.SelectionKey == actingUnit.LastUsedSkillId);
			if (lastUsed is not null)
			{
				return lastUsed.Skill;
			}
		}

		return skillOptions.FirstOrDefault(static view => view.IsAvailable)?.Skill;
	}

	private IReadOnlyList<BattleSkillOptionView> GetSkillOptions(BattleUnit actingUnit)
	{
		var state = getState();
		var engine = getEngine();
		return state is null || engine is null
			? []
			: BattlePresenter.CreateSkillList(state, engine, actingUnit);
	}

	private void AddListLabel(string text)
	{
		var label = new Label { Text = text, AutowrapMode = TextServer.AutowrapMode.WordSmart };
		label.AddThemeFontSizeOverride("font_size", 18);
		label.AddThemeColorOverride("font_color", Colors.White);
		view.ListContainer.AddChild(label);
	}

	private void AddSkillButton(BattleSkillOptionView skillView, BattleInteractionState interaction, BattleSkillText? battle)
	{
		if (scenes.SkillBox.Instantiate() is not BattleSkillBox button)
		{
			throw new InvalidOperationException("BattleSkillBox scene root must be BattleSkillBox.");
		}

		button.Setup(
			skillView.Skill,
			ReferenceEquals(interaction.SelectedSkill, skillView.Skill),
			skillView.Availability, battle);
		button.ButtonGroup = _skillButtonGroup ??= new ButtonGroup();
		view.ListContainer.AddChild(button);
		if (skillView.IsAvailable && interaction.Capabilities.CanSelectSkill)
		{
			button.Pressed += () => dispatch(new BattleUiIntent.SelectSkill(skillView.Skill));
		}
		else
		{
			button.Disabled = true;
		}
	}

	private static void ClearChildren(Node node)
	{
		foreach (var child in node.GetChildren())
		{
			child.QueueFree();
		}
	}
}
