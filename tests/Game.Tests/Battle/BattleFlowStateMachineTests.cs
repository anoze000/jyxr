using Game.Core.Battle;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;

namespace Game.Tests.Battle;

public sealed class BattleFlowStateMachineTests
{
	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task Timing58_SkipOrCloseDoesNotReplayActionOrForwardInput(bool close)
	{
		var context = new FakeContext();
		var flow = new BattleFlowStateMachine(context);
		var lane = new PresentationLane();
		var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		var next = new CommitState();
		var commands = 0;
		var action = new PresentingActionState(new RecordingState(BattleFlowStateKind.SelectingMove),
			async _ =>
			{
				commands++;
				await lane.Enqueue(new object(), run => run.WaitAsync(gate.Task));
				return true;
			}, _ => Task.FromResult<IBattleFlowState>(next));
		var start = flow.StartAsync(action);
		var earlier = flow.DispatchAsync(new BattleUiIntent.EndAction());
		if (close) flow.Close();
		Assert.True(lane.Skip());
		await Task.WhenAll(start, earlier).WaitAsync(TimeSpan.FromSeconds(5));
		gate.SetResult();
		Assert.Equal(1, commands);
		Assert.Equal(close ? 0 : 1, context.CommitCount);
		Assert.Equal(0, next.HandledIntentCount);
		await flow.DispatchAsync(new BattleUiIntent.EndAction());
		Assert.Equal(close ? 0 : 1, next.HandledIntentCount);
	}

	[Fact]
	public async Task TransitionRejectsStateNotAllowedByCurrentState()
	{
		var machine = new BattleFlowStateMachine(new FakeContext());
		await machine.StartAsync(new RecordingState(BattleFlowStateKind.SelectingMove));

		await Assert.ThrowsAsync<InvalidOperationException>(() =>
			machine.TransitionAsync(new RecordingState(BattleFlowStateKind.UnitActing)));
	}

	[Fact]
	public async Task QueuedIntentIsDroppedAfterOriginatingStateChanges()
	{
		var context = new FakeContext();
		var next = new RecordingState(BattleFlowStateKind.UnitActing);
		var origin = new BlockingTransitionState(next);
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(origin);

		var first = machine.DispatchAsync(new BattleUiIntent.Rest());
		await origin.HandlerEntered.Task;
		var stale = machine.DispatchAsync(new BattleUiIntent.EndAction());
		origin.ReleaseHandler.TrySetResult(true);
		await Task.WhenAll(first, stale);

		Assert.Same(next, machine.Current);
		Assert.Equal(0, next.HandledIntentCount);
	}

	[Fact]
	public async Task QueuedIntentContinuesAfterPreviousHandlerFails()
	{
		var origin = new BlockingState();
		var machine = new BattleFlowStateMachine(new FakeContext());
		await machine.StartAsync(origin);

		var first = machine.DispatchAsync(new BattleUiIntent.Rest());
		await origin.HandlerEntered.Task;
		var queued = machine.DispatchAsync(new BattleUiIntent.EndAction());
		Assert.False(queued.IsCompleted);

		var failure = new InvalidOperationException("Rest failed.");
		origin.ReleaseHandler.SetException(failure);
		Assert.Same(failure, await Assert.ThrowsAsync<InvalidOperationException>(() => first));
		await queued.WaitAsync(TimeSpan.FromSeconds(5));
		Assert.Equal(1, origin.HandledIntentCount);
	}

	[Fact]
	public async Task GlobalIntentBypassesLongRunningSerializedIntent()
	{
		var context = new FakeContext();
		var origin = new BlockingState();
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(origin);

		var blocked = machine.DispatchAsync(new BattleUiIntent.Rest());
		await origin.HandlerEntered.Task;
		await machine.DispatchAsync(new BattleUiIntent.ToggleAutoBattle());

		Assert.Equal(1, context.ToggleAutoCount);
		origin.ReleaseHandler.TrySetResult(true);
		await blocked;
	}

	[Fact]
	public async Task PresentingActionCommitsOnlyAfterPresentationCompletes()
	{
		var context = new FakeContext();
		var presentationStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var releasePresentation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var committedState = new CommitState();
		var presenting = new PresentingActionState(
			new RecordingState(BattleFlowStateKind.SelectingMove),
			async _ =>
			{
				presentationStarted.TrySetResult(true);
				await releasePresentation.Task;
				return true;
			},
			_ => Task.FromResult<IBattleFlowState>(committedState));
		var machine = new BattleFlowStateMachine(context);

		var start = machine.StartAsync(presenting);
		await presentationStarted.Task;

		Assert.Equal(1, context.BeginPresentationCount);
		Assert.Equal(0, context.CommitCount);
		releasePresentation.TrySetResult(true);
		await start;

		Assert.Same(committedState, machine.Current);
		Assert.Equal(1, context.CommitCount);
	}

	[Fact]
	public void PresentingActionDisablesBoardAndActionCommandsButKeepsSurrender()
	{
		var state = new PresentingActionState(
			new RecordingState(BattleFlowStateKind.SelectingMove),
			_ => Task.FromResult(true),
			_ => Task.FromResult<IBattleFlowState>(new CommitState()));

		Assert.False(state.Interaction.Capabilities.CanActivateBoard);
		Assert.False(state.Interaction.Capabilities.CanSelectSkill);
		Assert.False(state.Interaction.Capabilities.CanRest);
		Assert.True(state.Interaction.Capabilities.CanSurrender);
	}

	[Fact]
	public async Task ItemCooldownKeepsCurrentSelectionWithoutOpeningPanel()
	{
		var context = CreateInteractiveContext();
		context.ActingUnit!.AddItemCooldown(2);
		var origin = new SelectingMoveState();
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(origin);
		await machine.DispatchAsync(new BattleUiIntent.OpenItems());

		Assert.Same(origin, machine.Current);
		Assert.Equal(1, context.CommitCount);
		Assert.Equal(new BattleCommandFailure(BattleCommandFailureReason.ItemOnCooldown, 2), context.LastFailure);
	}

	[Fact]
	public async Task FailedRollbackFromItemTargetRestoresItsSelection()
	{
		var context = CreateInteractiveContext();
		var item = new StackInventoryEntry(1, new Game.Core.Definitions.NormalItemDefinition
		{
			Id = "item", Name = "item", ConsumeOnUse = true,
		}, 1);
		var selection = new SelectingItemTargetState(item, new SelectingMoveState());
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(selection);
		await machine.TransitionAsync(PresentingActionState.RollbackMove(
			context.ActingUnit!, selection, new SelectingMoveState()));
		Assert.Same(selection, machine.Current);
	}

	[Fact]
	public async Task CancellingItemPanelRestoresTheOriginatingState()
	{
		var context = new FakeContext { ItemSelection = Task.FromResult<InventoryEntry?>(null) };
		var origin = new RecordingState(BattleFlowStateKind.SelectingMove);
		var machine = new BattleFlowStateMachine(context);

		await machine.StartAsync(new SelectingItemState(origin));

		Assert.Same(origin, machine.Current);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ReturningToMoveSelectionWithoutMovingDoesNotAttemptRollback(bool useMoveButton)
	{
		var context = CreateInteractiveContext();
		var actingUnit = context.ActingUnit!;
		var action = context.State.CurrentAction!;
		var movePower = action.RemainingMovePower;
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(new SelectingMoveState());
		await machine.DispatchAsync(new BattleUiIntent.SelectSkill(actingUnit.Character.GetExternalSkills().Single()));
		Assert.Equal(BattleFlowStateKind.SelectingSkillTarget, machine.Current.Kind);

		await machine.DispatchAsync(useMoveButton ? new BattleUiIntent.SelectMove() : new BattleUiIntent.Back());

		Assert.Equal(BattleFlowStateKind.SelectingMove, machine.Current.Kind);
		Assert.Same(action, context.State.CurrentAction);
		Assert.False(action.HasMoved);
		Assert.Equal(action.StartPosition, actingUnit.Position);
		Assert.Equal(movePower, action.RemainingMovePower);
		Assert.Equal(0, context.RollbackMoveCount);
		Assert.Equal(0, context.BeginPresentationCount);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ReturningToMoveSelectionAfterConfirmingCurrentCellDoesNotAttemptRollback(bool useMoveButton)
	{
		var context = CreateInteractiveContext();
		var actingUnit = context.ActingUnit!;
		var action = context.State.CurrentAction!;
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(new SelectingMoveState());
		await machine.DispatchAsync(new BattleUiIntent.ActivateCell(actingUnit.Position));
		Assert.Equal(BattleFlowStateKind.SelectingSkillTarget, machine.Current.Kind);

		await machine.DispatchAsync(useMoveButton ? new BattleUiIntent.SelectMove() : new BattleUiIntent.Back());

		Assert.Equal(BattleFlowStateKind.SelectingMove, machine.Current.Kind);
		Assert.Same(action, context.State.CurrentAction);
		Assert.False(action.HasMoved);
		Assert.Equal(action.StartPosition, actingUnit.Position);
		Assert.Equal(0, context.RollbackMoveCount);
		Assert.Equal(1, context.BeginPresentationCount);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ReturningToMoveSelectionAfterMovingRollsBackMovement(bool useMoveButton)
	{
		var context = CreateInteractiveContext();
		var actingUnit = context.ActingUnit!;
		var action = context.State.CurrentAction!;
		var movePower = action.RemainingMovePower;
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(new SelectingMoveState());
		await machine.DispatchAsync(new BattleUiIntent.ActivateCell(new GridPosition(1, 0)));
		Assert.Equal(BattleFlowStateKind.SelectingSkillTarget, machine.Current.Kind);
		Assert.True(action.HasMoved);

		await machine.DispatchAsync(useMoveButton ? new BattleUiIntent.SelectMove() : new BattleUiIntent.Back());

		Assert.Equal(BattleFlowStateKind.SelectingMove, machine.Current.Kind);
		Assert.Same(action, context.State.CurrentAction);
		Assert.False(action.HasMoved);
		Assert.Equal(action.StartPosition, actingUnit.Position);
		Assert.Equal(action.StartFacing, actingUnit.Facing);
		Assert.Equal(movePower, action.RemainingMovePower);
		Assert.Equal(1, context.RollbackMoveCount);
		Assert.Equal(2, context.BeginPresentationCount);
	}

	[Fact]
	public async Task SurrenderDuringPresentationWaitsForPresentationBeforeEndingBattle()
	{
		var context = new FakeContext();
		var presentationStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var releasePresentation = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
		var presenting = new PresentingActionState(
			new RecordingState(BattleFlowStateKind.SelectingMove),
			async _ =>
			{
				presentationStarted.TrySetResult(true);
				await releasePresentation.Task;
				return true;
			},
			_ => Task.FromResult<IBattleFlowState>(new CommitState()));
		var machine = new BattleFlowStateMachine(context);

		var start = machine.StartAsync(presenting);
		await presentationStarted.Task;
		await machine.DispatchAsync(new BattleUiIntent.Surrender());

		Assert.Equal(0, context.CompleteBattleCount);
		releasePresentation.TrySetResult(true);
		await start;

		Assert.Equal(BattleFlowStateKind.BattleEnded, machine.Current.Kind);
		Assert.Equal(1, context.CompleteBattleCount);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task EmptyCenterReturnsToBagOnlyForSingleUse(bool area)
	{
		var context = CreateInteractiveContext(doctor: true);
		var item = new Game.Core.Definitions.NormalItemDefinition
		{
			Id = "tea", Name = "tea", ConsumeOnUse = true,
		};
		if (area) item.BindAccess(new("tea", null, true,
			new(2, Game.Core.Definitions.Skills.SkillImpactType.Plus, 1, new())));
		var selection = new SelectingItemTargetState(new StackInventoryEntry(1, item, 1), new SelectingMoveState());
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync(selection);
		var center = new GridPosition(2, 0);
		await machine.DispatchAsync(new BattleUiIntent.HoverCell(center));
		Assert.Equal(center, selection.Interaction.HoveredPosition);
		await machine.DispatchAsync(new BattleUiIntent.ActivateCell(center));
		Assert.Equal(area ? 0 : 1, context.Panels);
		Assert.Equal(area ? center : (GridPosition?)null, context.Attempt?.Center);
		Assert.Equal(area ? BattleFlowStateKind.SelectingItemTarget : BattleFlowStateKind.SelectingMove, machine.Current.Kind);
	}

	private static FakeContext CreateInteractiveContext(bool doctor = false)
	{
		var definition = TestContentFactory.CreateCharacterDefinition(
			"hero",
			stats: new Dictionary<StatType, int> { [StatType.MaxHp] = 100 },
			talents: doctor ? [new Game.Core.Definitions.TalentDefinition
			{
				Id = "medic", Name = "medic",
				Affixes = [new Game.Core.Affix.TraitAffix(Game.Core.Affix.TraitId.CanUseItemOnAlly)]
			}] : [],
			externalSkills: [new InitialExternalSkillEntryDefinition(TestContentFactory.CreateExternalSkill("strike"), 1)]);
		var character = TestContentFactory.CreateCharacterInstance("hero", definition);
		var actingUnit = new BattleUnit("hero", character, team: 0, new GridPosition(0, 0)) { ActionGauge = 100 };
		var context = new FakeContext
		{
			State = new BattleState(new BattleGrid(4, 4), [actingUnit]),
			ActingUnit = actingUnit,
		};
		Assert.True(context.Engine.BeginAction(context.State, actingUnit.Id).Success);
		return context;
	}

	private class RecordingState(BattleFlowStateKind kind) : BattleFlowState
	{
		public int HandledIntentCount { get; private set; }
		public override BattleFlowStateKind Kind => kind;
		public override BattleInteractionState Interaction { get; } = new(kind, new BattleUiCapabilities());

		public override Task HandleAsync(BattleFlowStateMachine machine, BattleUiIntent intent)
		{
			HandledIntentCount++;
			return Task.CompletedTask;
		}
	}

	private sealed class CommitState : RecordingState
	{
		public CommitState() : base(BattleFlowStateKind.UnitActing)
		{
		}

		public override Task EnterAsync(BattleFlowStateMachine machine)
		{
			machine.Context.CommitBattleStateToView(Interaction);
			return Task.CompletedTask;
		}
	}

	private sealed class BlockingTransitionState(IBattleFlowState next) : RecordingState(BattleFlowStateKind.SelectingMove)
	{
		public TaskCompletionSource<bool> HandlerEntered { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource<bool> ReleaseHandler { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
		public override IReadOnlySet<BattleFlowStateKind> AllowedTransitions { get; } =
			new HashSet<BattleFlowStateKind> { BattleFlowStateKind.UnitActing };

		public override async Task HandleAsync(BattleFlowStateMachine machine, BattleUiIntent intent)
		{
			HandlerEntered.TrySetResult(true);
			await ReleaseHandler.Task;
			await machine.TransitionAsync(next);
		}
	}

	private sealed class BlockingState : RecordingState
	{
		public BlockingState() : base(BattleFlowStateKind.SelectingMove)
		{
		}

		public TaskCompletionSource<bool> HandlerEntered { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);
		public TaskCompletionSource<bool> ReleaseHandler { get; } =
			new(TaskCreationOptions.RunContinuationsAsynchronously);

		public override async Task HandleAsync(BattleFlowStateMachine machine, BattleUiIntent intent)
		{
			if (intent is not BattleUiIntent.Rest)
			{
				await base.HandleAsync(machine, intent);
				return;
			}
			HandlerEntered.TrySetResult(true);
			await ReleaseHandler.Task;
		}
	}

	[Fact]
	public async Task Objective_EndDuringTimelineSettlesOnceWithoutDispatchingATurn()
	{
		var context = new FakeContext { EndOnTimeline = true };
		var machine = new BattleFlowStateMachine(context);
		await machine.StartAsync();
		await machine.DispatchAsync(new BattleUiIntent.Surrender());
		await machine.DispatchAsync(new BattleUiIntent.EndAction());
		Assert.True(machine.IsBattleEnded);
		Assert.Equal(1, context.CompleteBattleCount);
		Assert.Equal(1, context.CommitCount);
		Assert.False(context.IsSurrenderRequested);
	}

	private sealed class FakeContext : IBattleFlowContext
	{
		public int ToggleAutoCount { get; private set; }
		public int BeginPresentationCount { get; private set; }
		public int CommitCount { get; private set; }
		public int CompleteBattleCount { get; private set; }
		public int RollbackMoveCount { get; private set; }
		public Task<InventoryEntry?> ItemSelection { get; init; } =
			Task.FromResult<InventoryEntry?>(null);
		public BattleState State { get; init; } = null!;
		public BattleEngine Engine { get; } = new();
		public bool IsAutoBattleEnabled { get; private set; }
		public bool IsSurrenderRequested { get; private set; }
		public int PlayerTeam => 0;
		public BattleUnit? ActingUnit { get; init; }
		public void RenderInteraction(BattleInteractionState interaction) { }
		public void CommitBattleStateToView(BattleInteractionState interaction) => CommitCount++;
		public void BeginActionPresentation(BattleInteractionState interaction) => BeginPresentationCount++;
		public void ToggleAutoBattle() { ToggleAutoCount++; IsAutoBattleEnabled = !IsAutoBattleEnabled; }
		public void RequestSurrender() => IsSurrenderRequested = true;
		public bool EndOnTimeline { get; init; }
		private bool _deadline;
		public BattleUnit? AdvanceTimelineToNextAction()
		{
			if (!EndOnTimeline) throw new NotSupportedException();
			_deadline = true;
			return null;
		}
		public BattleTurnPlan DecideAutomatedTurn(BattleUnit actingUnit) => throw new NotSupportedException();
		public void AppendTurnLog(BattleUnit unit, bool isAutomated) => throw new NotSupportedException();
		public Task<bool> ExecuteMoveAsync(BattleUnit actingUnit, GridPosition destination) =>
			Task.FromResult(Engine.MoveTo(State, actingUnit.Id, destination).Success);
		public Task<bool> ExecuteSkillAsync(BattleUnit actingUnit, SkillInstance skill, GridPosition target) => throw new NotSupportedException();
		public IReadOnlyList<InventoryEntry> InventoryEntries => [];
		public BattleItemPlan? Attempt { get; private set; }
		public bool ExecuteItem(BattleUnit actingUnit, InventoryEntry item, BattleItemPlan plan)
		{
			Attempt = plan;
			return false;
		}
		public BattleCommandFailure? LastFailure { get; private set; }
		public void ShowCommandFailure(BattleCommandFailure failure) => LastFailure = failure;
		public Task<bool> ExecuteRestAsync(BattleUnit actingUnit) => throw new NotSupportedException();
		public bool ExecuteEndAction(BattleUnit actingUnit) => throw new NotSupportedException();
		public Task<bool> RollbackMoveAsync(BattleUnit actingUnit)
		{
			RollbackMoveCount++;
			return Task.FromResult(State.CurrentAction?.HasMoved == true && BattleEngine.RollbackMove(State, actingUnit.Id).Success);
		}
		public SkillInstance? ResolveDefaultSkill(BattleUnit actingUnit) => actingUnit.Character.GetExternalSkills().SingleOrDefault();
		public SkillInstance? ResolveSkill(BattleUnit actingUnit, string? skillId) => throw new NotSupportedException();
		public int Panels { get; private set; }
		public Task<InventoryEntry?> ShowItemPanelAsync() { Panels++; return ItemSelection; }
		public void ShowStatusPanel() => throw new NotSupportedException();
		public bool TryGetBattleResult(out bool isWin) { isWin = _deadline; return _deadline || IsSurrenderRequested; }
		public Task CompleteBattleAsync(bool isWin) { CompleteBattleCount++; return Task.CompletedTask; }
	}
}
