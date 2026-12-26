using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Presentation.Battle;

public sealed class WaitingTimelineState : BattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.WaitingTimeline,
		new BattleUiCapabilities());

	public override BattleFlowStateKind Kind => BattleFlowStateKind.WaitingTimeline;
	public override BattleInteractionState Interaction => ViewState;
	public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } = Transitions(
		BattleFlowStateKind.SelectingMove,
		BattleFlowStateKind.AutomatedTurn,
		BattleFlowStateKind.BattleEnded);

	public override async Task EnterAsync(BattleFlowStateMachine machine)
	{
		var context = machine.Context;
		context.RenderInteraction(Interaction);
		if (context.TryGetBattleResult(out var isWin))
		{
			await machine.TransitionAsync(new BattleEndedState(isWin));
			return;
		}

		var actingUnit = context.ActingUnit ?? context.AdvanceTimelineToNextAction();
		if (actingUnit == null)
		{
			if (!context.TryGetBattleResult(out isWin))
				throw new InvalidOperationException("时间轴未返回行动者或终局。");
			await machine.TransitionAsync(new BattleEndedState(isWin));
			return;
		}
		if (machine.IsManual(actingUnit))
		{
			context.AppendTurnLog(actingUnit, isAutomated: false);
			await machine.TransitionAsync(new SelectingMoveState());
			return;
		}

		context.AppendTurnLog(actingUnit, isAutomated: true);
		await machine.TransitionAsync(new AutomatedTurnState());
	}
}

public abstract class InteractiveBattleFlowState : BattleFlowState
{
	protected static readonly BattleUiCapabilities InteractiveCapabilities = new(
		CanActivateBoard: true,
		CanSelectMove: true,
		CanSelectSkill: true,
		CanOpenItem: true,
		CanRest: true,
		CanEndAction: true,
		CanOpenStatus: true);

	public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } = Transitions(
		BattleFlowStateKind.WaitingTimeline,
		BattleFlowStateKind.SelectingMove,
		BattleFlowStateKind.UnitActing,
		BattleFlowStateKind.SelectingSkillTarget,
		BattleFlowStateKind.SelectingItem,
		BattleFlowStateKind.SelectingItemTarget,
		BattleFlowStateKind.PresentingAction,
		BattleFlowStateKind.BattleEnded);

	public override Task EnterAsync(BattleFlowStateMachine machine)
	{
		if (machine.Context.ActingUnit is { } actor && !machine.IsManual(actor))
			return machine.TakeOverAsync(actor);
		machine.Context.CommitBattleStateToView(Interaction);
		return Task.CompletedTask;
	}

	public override async Task HandleAsync(BattleFlowStateMachine machine, BattleUiIntent intent)
	{
		var context = machine.Context;
		var actingUnit = context.ActingUnit;
		if (actingUnit is not { IsAlive: true } || context.IsSurrenderRequested) return;
		if (!machine.IsManual(actingUnit))
		{
			await machine.TakeOverAsync(actingUnit);
			return;
		}

		switch (intent)
		{
			case BattleUiIntent.SelectMove:
				await ReturnToMoveSelectionAsync(machine, actingUnit, new SelectingMoveState());
				break;
			case BattleUiIntent.Back:
				await HandleBackAsync(machine, actingUnit);
				break;
			case BattleUiIntent.SelectSkill(var skill):
				await machine.TransitionAsync(new SelectingSkillTargetState(skill));
				break;
			case BattleUiIntent.OpenItems:
				if (BattleItemTargeting.CheckAny(context.State, actingUnit, context.InventoryEntries) is { } failure)
				{
					context.ShowCommandFailure(failure);
					return;
				}
				await machine.TransitionAsync(new SelectingItemState(this));
				break;
			case BattleUiIntent.OpenStatus:
				context.ShowStatusPanel();
				break;
			case BattleUiIntent.Rest:
				await machine.TransitionAsync(new PresentingActionState(
					this,
					flow => flow.ExecuteRestAsync(actingUnit),
					_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
				break;
			case BattleUiIntent.EndAction:
				if (context.ExecuteEndAction(actingUnit))
				{
					await machine.TransitionAsync(new WaitingTimelineState());
				}
				else
				{
					context.CommitBattleStateToView(Interaction);
				}
				break;
			default:
				await HandleInteractiveIntentAsync(machine, actingUnit, intent);
				break;
		}
	}

	protected virtual Task HandleInteractiveIntentAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit,
		BattleUiIntent intent) => Task.CompletedTask;

	protected virtual Task HandleBackAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit) => ReturnToMoveSelectionAsync(machine, actingUnit, this);

	private static Task ReturnToMoveSelectionAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit,
		IBattleFlowState failureState)
	{
		var moveState = new SelectingMoveState();
		if (machine.Context.State.CurrentAction?.HasMoved != true)
		{
			return machine.TransitionAsync(moveState);
		}

		return machine.TransitionAsync(PresentingActionState.RollbackMove(
			actingUnit,
			failureState,
			moveState));
	}
}

public sealed class SelectingMoveState : InteractiveBattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.SelectingMove,
		InteractiveCapabilities);

	public override BattleFlowStateKind Kind => BattleFlowStateKind.SelectingMove;
	public override BattleInteractionState Interaction => ViewState;

	protected override async Task HandleInteractiveIntentAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit,
		BattleUiIntent intent)
	{
		if (intent is not BattleUiIntent.ActivateCell(var position))
		{
			return;
		}

		await machine.TransitionAsync(new PresentingActionState(
			this,
			context => context.ExecuteMoveAsync(actingUnit, position),
			_ => Task.FromResult(machine.ManualSelection(actingUnit, confirmed: true))));
	}
}

public sealed class UnitActingState : InteractiveBattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.UnitActing,
		InteractiveCapabilities with { CanActivateBoard = false });

	public override BattleFlowStateKind Kind => BattleFlowStateKind.UnitActing;
	public override BattleInteractionState Interaction => ViewState;
}

public sealed class SelectingSkillTargetState : InteractiveBattleFlowState
{
	private GridPosition? _hoveredPosition;

	public SelectingSkillTargetState(SkillInstance skill)
	{
		Skill = skill ?? throw new ArgumentNullException(nameof(skill));
	}

	public SkillInstance Skill { get; }
	public override BattleFlowStateKind Kind => BattleFlowStateKind.SelectingSkillTarget;
	public override BattleInteractionState Interaction => new(
		Kind,
		InteractiveCapabilities,
		SelectedSkill: Skill,
		HoveredPosition: _hoveredPosition);

	protected override async Task HandleInteractiveIntentAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit,
		BattleUiIntent intent)
	{
		switch (intent)
		{
			case BattleUiIntent.HoverCell(var position):
				if (_hoveredPosition == position)
				{
					return;
				}
				_hoveredPosition = position;
				machine.Context.RenderInteraction(Interaction);
				break;
			case BattleUiIntent.ActivateCell(var position):
				await machine.TransitionAsync(new PresentingActionState(
					this,
					context => context.ExecuteSkillAsync(actingUnit, Skill, position),
					_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
				break;
		}
	}
}

public sealed class SelectingItemState(IBattleFlowState returnState) : BattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.SelectingItem,
		new BattleUiCapabilities(CanSurrender: true));

	public override BattleFlowStateKind Kind => BattleFlowStateKind.SelectingItem;
	public override BattleInteractionState Interaction => ViewState;
	public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } = Transitions(
		BattleFlowStateKind.SelectingMove,
		BattleFlowStateKind.UnitActing,
		BattleFlowStateKind.SelectingSkillTarget,
		BattleFlowStateKind.SelectingItemTarget,
		BattleFlowStateKind.WaitingTimeline,
		BattleFlowStateKind.BattleEnded);

	public override async Task EnterAsync(BattleFlowStateMachine machine)
	{
		var context = machine.Context;
		var key = context.ActingUnit is { } actor ? machine.Capture(actor) : (BattleFlowStateMachine.DecisionKey?)null;
		context.CommitBattleStateToView(Interaction);
		var item = await context.ShowItemPanelAsync();
		if (!machine.MayContinue(this)) return;
		if (context.TryGetBattleResult(out var isWin))
		{
			await machine.TransitionAsync(new BattleEndedState(isWin));
			return;
		}
		if (key is { } issued && !machine.IsCurrent(issued))
		{
			await machine.TransitionAsync(issued.SameAction(context) ? returnState : new WaitingTimelineState());
			return;
		}

		await machine.TransitionAsync(item is null
			? returnState
			: new SelectingItemTargetState(item, returnState));
	}
}

public sealed class SelectingItemTargetState(
	InventoryEntry item,
	IBattleFlowState returnState) : InteractiveBattleFlowState
{
	private BattleItemPlan? _hover;
	public InventoryEntry Item { get; } = item ?? throw new ArgumentNullException(nameof(item));
	public override BattleFlowStateKind Kind => BattleFlowStateKind.SelectingItemTarget;
	public override BattleInteractionState Interaction => new(
		Kind,
		InteractiveCapabilities,
		SelectedItem: Item,
		HoveredPosition: _hover?.Center);

	protected override async Task HandleInteractiveIntentAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit,
		BattleUiIntent intent)
	{
		var state = machine.Context.State;
		if (intent is BattleUiIntent.HoverCell(var hovered))
		{
			if (_hover?.Center == hovered) return;
			_hover = hovered is { } cell ? BattleItemTargeting.Plan(state, actingUnit, Item.Definition, cell) : null;
			machine.Context.RenderInteraction(Interaction);
			return;
		}
		if (intent is not BattleUiIntent.ActivateCell(var position)) return;
		if (Item.Definition.Access?.Area == null && state.GetUnitAt(position) == null)
		{
			if (BattleItemTargeting.Centers(state, actingUnit, Item.Definition).Contains(position))
				await machine.TransitionAsync(new SelectingItemState(returnState));
			return;
		}
		var plan = _hover?.Center == position ? _hover : BattleItemTargeting.Plan(state, actingUnit, Item.Definition, position);
		_hover = null;
		if (machine.Context.ExecuteItem(actingUnit, Item, plan))
		{
			await machine.TransitionAsync(new WaitingTimelineState());
		}
		else
		{
			machine.Context.CommitBattleStateToView(Interaction);
		}
	}

	protected override Task HandleBackAsync(
		BattleFlowStateMachine machine,
		BattleUnit actingUnit) => machine.TransitionAsync(returnState);
}

public sealed class PresentingActionState(
	IBattleFlowState failureState,
	Func<IBattleFlowContext, Task<bool>> execute,
	Func<IBattleFlowContext, Task<IBattleFlowState>> resolveSuccessState) : BattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.PresentingAction,
		new BattleUiCapabilities());

	public override BattleFlowStateKind Kind => BattleFlowStateKind.PresentingAction;
	public override BattleInteractionState Interaction => ViewState;
	public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } = Transitions(
		BattleFlowStateKind.WaitingTimeline,
		BattleFlowStateKind.SelectingMove,
		BattleFlowStateKind.UnitActing,
		BattleFlowStateKind.SelectingSkillTarget,
		BattleFlowStateKind.SelectingItemTarget,
		BattleFlowStateKind.AutomatedTurn,
		BattleFlowStateKind.BattleEnded);

	public static PresentingActionState RollbackMove(
		BattleUnit actingUnit,
		IBattleFlowState failureState,
		IBattleFlowState successState) => new(
			failureState,
			context => context.RollbackMoveAsync(actingUnit),
			_ => Task.FromResult(successState));

	public override async Task EnterAsync(BattleFlowStateMachine machine)
	{
		var context = machine.Context;
		var pending = context.State?.CurrentAction;
		var serial = context.State?.ActionSerial;
		context.BeginActionPresentation(Interaction);
		var success = await execute(context);
		if (!machine.MayContinue(this)) return;
		if (context.TryGetBattleResult(out var isWin))
		{
			await machine.TransitionAsync(new BattleEndedState(isWin));
			return;
		}
		if (context.State?.ActionSerial != serial ||
			pending != null && context.State?.CurrentAction is { } current && !ReferenceEquals(pending, current))
		{
			await machine.TransitionAsync(new WaitingTimelineState());
			return;
		}
		await machine.TransitionAsync(success ? await resolveSuccessState(context) : failureState);
	}
}

public sealed class AutomatedTurnState(
	BattleTurnPlan? plan = null,
	bool movementCompleted = false,
	bool mainActionAttempted = false)
	: BattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.AutomatedTurn,
		new BattleUiCapabilities());

	public override BattleFlowStateKind Kind => BattleFlowStateKind.AutomatedTurn;
	public override BattleInteractionState Interaction => ViewState;
	public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } = Transitions(
		BattleFlowStateKind.PresentingAction,
		BattleFlowStateKind.SelectingMove,
		BattleFlowStateKind.UnitActing,
		BattleFlowStateKind.SelectingSkillTarget,
		BattleFlowStateKind.WaitingTimeline,
		BattleFlowStateKind.BattleEnded);

	public override async Task EnterAsync(BattleFlowStateMachine machine)
	{
		var context = machine.Context;
		context.CommitBattleStateToView(Interaction);
		if (context.TryGetBattleResult(out var isWin))
		{
			await machine.TransitionAsync(new BattleEndedState(isWin));
			return;
		}
		var actor = context.ActingUnit ?? throw new InvalidOperationException("Automated turn has no acting unit.");
		var key = machine.Capture(actor);
		if (plan == null && context.State.Control?.WaitFrame == true)
		{
			await context.WaitForDecisionAsync();
			if (!machine.MayContinue(this)) return;
			if (context.TryGetBattleResult(out isWin))
			{
				await machine.TransitionAsync(new BattleEndedState(isWin));
				return;
			}
			if (!key.SameAction(context))
			{
				await machine.TransitionAsync(new WaitingTimelineState());
				return;
			}
			key = machine.Capture(actor);
		}

		if (machine.IsManual(actor))
		{
			await machine.TransitionAsync(machine.ManualSelection(actor));
			return;
		}
		if (!machine.IsCurrent(key)) return;
		var turn = plan ?? context.DecideAutomatedTurn(actor);
		if (!machine.IsCurrent(key) || turn.UnitId != actor.Id)
		{
			await machine.TransitionAsync(new WaitingTimelineState());
			return;
		}

		if (context.State.Candidates != null)
		{
			if (!mainActionAttempted && !BattleCandidatePlanner.IsCurrent(context.Engine, context.State, turn,
				context.InventoryEntries))
			{
				// At most one fresh choice. Arrival has already consumed this turn's move.
				turn = context.DecideAutomatedTurn(actor);
				if (!machine.IsCurrent(key))
				{
					if (machine.MayContinue(this)) await machine.TransitionAsync(new WaitingTimelineState());
					return;
				}
				if (turn.UnitId != actor.Id ||
					!BattleCandidatePlanner.IsCurrent(context.Engine, context.State, turn, context.InventoryEntries))
					mainActionAttempted = true;
			}
			if (mainActionAttempted || movementCompleted && turn.MoveDestination != actor.Position)
				turn = BattleCandidatePlanner.Fallback(context.State, actor);
		}

		if (!movementCompleted && turn.MoveDestination != actor.Position)
		{
			var originalTarget = TargetAt(context.State, turn);
			await machine.TransitionAsync(new PresentingActionState(
				new AutomatedTurnState(turn, movementCompleted: true, mainActionAttempted: true),
				flow => flow.ExecuteMoveAsync(actor, turn.MoveDestination),
				_ => Task.FromResult(AfterMove(machine, key, turn, originalTarget))));
			return;
		}

		if (context.State.Candidates != null && turn.MainAction.Kind == BattleMainActionKind.End)
		{
			await machine.TransitionAsync(new PresentingActionState(
				new WaitingTimelineState(), flow => Task.FromResult(flow.ExecuteEndAction(actor)),
				_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
			return;
		}

		if (!mainActionAttempted && turn.MoveDestination == actor.Position &&
			turn.MainAction.Kind == BattleMainActionKind.UseItem && context.State.Candidates != null &&
			turn.MainAction.TargetPosition is { } center && turn.Snapshot?.Item is { } item)
		{
			var use = BattleItemTargeting.Plan(context.State, actor, item.Definition, center);
			await machine.TransitionAsync(new PresentingActionState(
				new AutomatedTurnState(turn, movementCompleted: true, mainActionAttempted: true),
				flow => Task.FromResult(flow.ExecuteItem(actor, item, use)),
				_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
			return;
		}

		if (!mainActionAttempted && turn.MoveDestination == actor.Position &&
			turn.MainAction.Kind == BattleMainActionKind.CastSkill &&
			turn.MainAction.TargetPosition is { } target &&
			(turn.Snapshot?.Skill ?? context.ResolveSkill(actor, turn.MainAction.SkillId)) is { } skill)
		{
			await machine.TransitionAsync(new PresentingActionState(
				new AutomatedTurnState(turn, movementCompleted: true, mainActionAttempted: true),
				flow => flow.ExecuteSkillAsync(actor, skill, target),
				_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
			return;
		}

		await machine.TransitionAsync(new PresentingActionState(
			new WaitingTimelineState(),
			flow => flow.ExecuteRestAsync(actor),
			_ => Task.FromResult<IBattleFlowState>(new WaitingTimelineState())));
	}

	private static (BattleUnit? Unit, long Life, int Team) TargetAt(BattleState state, BattleTurnPlan turn)
	{
		if (turn.MainAction.TargetPosition is not { } cell || state.GetUnitAt(cell) is not { } unit)
			return default;
		return (unit, unit.LifeGeneration, unit.Team);
	}

	private static IBattleFlowState AfterMove(BattleFlowStateMachine machine,
		BattleFlowStateMachine.DecisionKey issued, BattleTurnPlan turn,
		(BattleUnit? Unit, long Life, int Team) originalTarget)
	{
		if (!issued.SameAction(machine.Context)) return new WaitingTimelineState();
		if (machine.IsManual(issued.Unit)) return machine.ManualSelection(issued.Unit);
		// A second toggle, new phase or change of side invalidates the old plan, not the move.
		// A guard or a new enemy can change the best choice even if the original target is still legal.
		if (turn.Assessment != null || issued.State.StrategyFor(issued.Unit) != null)
			return new AutomatedTurnState(movementCompleted: true);
		return machine.IsCurrent(issued) && issued.Unit.Position == turn.MoveDestination &&
			(issued.State.Candidates != null
				? turn.MainAction.Kind is BattleMainActionKind.CastSkill or BattleMainActionKind.UseItem
				: TargetAt(issued.State, turn) == originalTarget)
			? new AutomatedTurnState(turn, movementCompleted: true)
			: new AutomatedTurnState(movementCompleted: true);
	}
}

public sealed class BattleEndedState(bool isWin) : BattleFlowState
{
	private static readonly BattleInteractionState ViewState = new(
		BattleFlowStateKind.BattleEnded,
		new BattleUiCapabilities(CanSurrender: false));

	public override BattleFlowStateKind Kind => BattleFlowStateKind.BattleEnded;
	public override BattleInteractionState Interaction => ViewState;

	public override async Task EnterAsync(BattleFlowStateMachine machine)
	{
		machine.Context.CommitBattleStateToView(Interaction);
		await machine.Context.CompleteBattleAsync(isWin);
	}
}
