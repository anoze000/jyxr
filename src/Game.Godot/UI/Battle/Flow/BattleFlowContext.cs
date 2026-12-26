using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleFlowContext : IBattleFlowContext
{

	private readonly BattleScreen _screen;
	private readonly GameRoot.StateOwner _owner = GameRoot.CaptureOwner();
	private readonly BasicEnemyBattleAgent _battleAgent;
	private bool _autoBattleEnabled;
	private bool _surrenderRequested;

	public BattleFlowContext(BattleScreen screen, BattleState state)
	{
		_screen = screen ?? throw new ArgumentNullException(nameof(screen));
		State = state ?? throw new ArgumentNullException(nameof(state));
		Engine = new BattleEngine(
			ruleWindows: GameRoot.Session.ModState.BattleWindows,
			buffResolver: buffId => GameRoot.ContentRepository.GetBuff(buffId),
			legendSkillResolver: GameRoot.Session.Capabilities.LegendRolls.Count == 0 ? null :
				new LegendSkillResolver(GameRoot.Session.Capabilities.LegendRolls, GameRoot.Session.Sampling),
			legendSkillsProvider: startSkillId => GameRoot.ContentRepository.GetLegendSkillsFor(startSkillId),
			skillMaxLevelResolver: GameRoot.SkillMaxLevelPolicy.GetMaxLevel,
			characterGrowTemplateResolver: character =>
				GameRoot.ContentRepository.GetGrowTemplate(
					character.GrowTemplateId ?? CharacterExperienceProgression.DefaultGrowTemplateId),
			characterMaxLevelResolver: _ => GameRoot.Config.MaxLevel,
			battleExperienceEligibilityResolver: unit => unit.Team == PlayerTeam);
		_battleAgent = new BasicEnemyBattleAgent(
			new BattleTurnCandidateGenerator(Engine, inventory: () => InventoryEntries),
			new BattleAiPolicyResolver(GameRoot.SkillMaxLevelPolicy.GetMaxLevel));
		_screen.BindState(State);
	}

	public BattleState State { get; }
	public BattleEngine Engine { get; }
	public bool IsActive => _owner.IsAlive(_screen) && _screen.Owns(State);
	public bool IsAutoBattleEnabled => _autoBattleEnabled;

	public async Task WaitForDecisionAsync()
	{
		EnsureActive();
		await _screen.ToSignal(_screen.GetTree(), SceneTree.SignalName.ProcessFrame);
	}
	public bool IsSurrenderRequested => _surrenderRequested;
	public int PlayerTeam => _owner.Session.Config.BattlePlayerTeam;
	private void EnsureActive()
	{
		if (!IsActive)
			throw new OperationCanceledException("The battle no longer belongs to the active game.");
	}

	public BattleUnit? ActingUnit => BattlePresenter.TryGetActingUnit(State);

	public void StartBattle()
	{
		var result = Engine.StartBattle(State);
		_screen.AppendMessages(result.Messages);
	}

	public void RenderInteraction(BattleInteractionState interaction) =>
		_screen.RenderInteraction(interaction);

	public void CommitBattleStateToView(BattleInteractionState interaction) =>
		_screen.CommitBattleStateToView(interaction);

	public void BeginActionPresentation(BattleInteractionState interaction) =>
		_screen.BeginActionPresentation(interaction);

	public void SetAutoBattleEnabled(bool enabled)
	{
		_autoBattleEnabled = enabled;
	}

	public void ToggleAutoBattle()
	{
		_autoBattleEnabled = !_autoBattleEnabled;
		_screen.PresentAutoBattleSetting(_autoBattleEnabled);
	}

	public void RequestSurrender()
	{
		if (_surrenderRequested || (State.Objectives != null || State.RuleSettings.Instance?.SeriesPosition != null)
			&& !State.TrySurrender())
		{
			return;
		}

		_surrenderRequested = true;
		_autoBattleEnabled = false;
		_screen.AppendLog(GameRoot.Display.Ui("battle.surrender"));
		_screen.RefreshGlobalControls();
	}

	public IReadOnlyDictionary<GridPosition, int> GetReachablePositions()
	{
		var actingUnit = ActingUnit;
		return actingUnit is null
			? new Dictionary<GridPosition, int>()
			: BattleEngine.GetReachablePositions(State, actingUnit.Id);
	}

	public BattleUnit? AdvanceTimelineToNextAction()
	{
		EnsureActive();
		var result = Engine.AdvanceUntilNextAction(State);
		_screen.AppendMessages(result.Messages);
		if (State.Decision != null) return null;
		return result.Value ?? throw new InvalidOperationException("Timeline command returned no acting unit.");
	}

	public BattleTurnPlan DecideAutomatedTurn(BattleUnit actingUnit) =>
		_battleAgent.Decide(State, actingUnit.Id);

	public void AppendTurnLog(BattleUnit unit, bool isAutomated)
	{
		var text = isAutomated && unit.Team == PlayerTeam
			? GameRoot.Display.Ui("battle.auto_turn", Game.Display.Name(unit.Character))
			: GameRoot.Display.Ui("battle.turn", Game.Display.Name(unit.Character));
		_screen.AppendLog(text);
	}

	public void AppendLog(string text) => _screen.AppendLog(text);

	public async Task<bool> ExecuteMoveAsync(BattleUnit actingUnit, GridPosition destination)
	{
		EnsureActive();
		var action = State.CurrentAction;
		var result = Engine.MoveTo(State, actingUnit.Id, destination);
		var movementPath = result.Success && action is not null
			? action.MovementTrace.ToArray()
			: Array.Empty<GridPosition>();
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		await _screen.PlayMoveAsync(actingUnit, movementPath);
		EnsureActive();
		return true;
	}

	public async Task<bool> ExecuteSkillAsync(BattleUnit actingUnit, SkillInstance skill, GridPosition target)
	{
		EnsureActive();
		var result = Engine.CastSkill(State, actingUnit.Id, skill, target);
		if (!result.Success)
		{
			_screen.PresentCommandResult(result);
			return false;
		}

		_owner.Session.BattleService.PublishGrowth(State, result.Messages);
		EnsureActive();
		await _screen.PlaySkillAsync(actingUnit, skill, result);
		EnsureActive();
		return true;
	}

	public void ShowCommandFailure(BattleCommandFailure failure) =>
		_screen.PresentCommandResult(BattleCommandResult.Failed<BattleActionResult>(
			failure.Reason, remainingTurns: failure.RemainingTurns));

	public IReadOnlyList<InventoryEntry> InventoryEntries => _owner.State.Inventory.Entries;

	public bool ExecuteItem(BattleUnit actingUnit, InventoryEntry item, BattleItemPlan plan)
	{
		EnsureActive();
		var result = _owner.Session.ItemUseService.UseInBattle(Engine, State, item, plan);
		if (result.Success)
		{
			EnsureActive();
			_screen.ApplyActingUnitFacing(actingUnit);
		}
		_screen.PresentCommandResult(result);
		return result.Success;
	}

	public async Task<bool> ExecuteRestAsync(BattleUnit actingUnit)
	{
		EnsureActive();
		var result = Engine.Rest(State, actingUnit.Id);
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		await _screen.PlayRestAsync();
		EnsureActive();
		return true;
	}

	public bool ExecuteEndAction(BattleUnit actingUnit)
	{
		EnsureActive();
		var result = Engine.EndAction(State, actingUnit.Id);
		_screen.PresentCommandResult(result);
		return result.Success;
	}

	public async Task<bool> RollbackMoveAsync(BattleUnit actingUnit)
	{
		EnsureActive();
		if (State.CurrentAction is not
			{ ActingUnitId: var actingUnitId, HasMoved: true, HasCommittedMainAction: false } ||
			!string.Equals(actingUnitId, actingUnit.Id, StringComparison.Ordinal))
		{
			return false;
		}

		var result = BattleEngine.RollbackMove(State, actingUnit.Id);
		_screen.PresentCommandResult(result);
		if (!result.Success)
		{
			return false;
		}

		await _screen.PlayMoveRollbackAsync(actingUnit);
		EnsureActive();
		return true;
	}

	public SkillInstance? ResolveDefaultSkill(BattleUnit actingUnit)
	{
		var options = CreateSkillOptions(actingUnit);
		if (!string.IsNullOrWhiteSpace(actingUnit.LastUsedSkillId))
		{
			var lastUsed = options.FirstOrDefault(view =>
				view.IsAvailable && view.Skill.SelectionKey == actingUnit.LastUsedSkillId);
			if (lastUsed is not null)
			{
				return lastUsed.Skill;
			}
		}

		return options.FirstOrDefault(static view => view.IsAvailable)?.Skill;
	}

	public IReadOnlyList<BattleSkillOptionView> CreateSkillOptions(BattleUnit actingUnit) =>
		BattlePresenter.CreateSkillList(State, Engine, actingUnit);

	public SkillInstance? ResolveSkill(BattleUnit actingUnit, string? skillId)
	{
		if (string.IsNullOrWhiteSpace(skillId))
		{
			return null;
		}

		return BattleSkillCatalog.CollectSelectableSkills(actingUnit)
			.FirstOrDefault(skill => string.Equals(skill.SelectionKey, skillId, StringComparison.Ordinal));
	}

	public async Task<InventoryEntry?> ShowItemPanelAsync()
	{
		EnsureActive();
		var selected = await _screen.ShowItemPanelAsync();
		EnsureActive();
		return selected;
	}

	public void ShowStatusPanel() => _screen.ShowStatusPanel();

	public bool TryGetBattleResult(out bool isWin)
	{
		if (_surrenderRequested)
		{
			isWin = false;
			return true;
		}

		var outcome = BattleOutcomeEvaluator.Evaluate(State);
		if (outcome.Kind == BattleOutcomeKind.Ongoing)
		{
			isWin = false;
			return false;
		}

		isWin = outcome.Kind == BattleOutcomeKind.Winner && outcome.WinningTeam == PlayerTeam;
		return true;
	}

	public Task CompleteBattleAsync(bool isWin)
	{
		EnsureActive();
		return _screen.ShowBattleEndedAsync(isWin);
	}
}
