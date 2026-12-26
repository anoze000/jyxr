using System.Globalization;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Presentation.Battle;
using Game.Application;
using Game.Application.Formatters;
using Game.Godot.Resources;
using Game.Godot.Audio;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

public partial class BattleScreen : Control, IPanelBackTargetProvider
{
	[Export]
	public PackedScene BattleSkillBoxScene { get; set; } = null!;

	[Export]
	public PackedScene BattleItemPanelScene { get; set; } = null!;

	[Export]
	public PackedScene BattleLegendOverlayScene { get; set; } = null!;

	[Export]
	public PackedScene BattleSettlementPanelScene { get; set; } = null!;

	[Export]
	public PackedScene BattleStatusPanelScene { get; set; } = null!;

	private BattleDefinition? _battleDefinition;
	private SpecialBattleRequest? _battleRequest;
	private BattleState? _state;
	private BattleFlowContext? _flowContext;
	private BattleFlowStateMachine? _flow;
	private BattleInteractionState? _interaction;
	private bool _isConfigured;
	private MediaOwner? _lifetime;
	internal bool Owns(BattleState state) => ReferenceEquals(state, _state) && _lifetime?.IsCurrent == true;
	internal bool PlayingAction => _skillPresentationController.Busy;
	internal Task PlayRestAsync() => _skillPresentationController.RestAsync();
	private Task _startTask = Task.CompletedTask;
	private readonly TaskCompletionSource<bool> _flowFailure =
		new(TaskCreationOptions.RunContinuationsAsynchronously);
	private BattleSettlementController _settlementController = null!;
	private BattleSettingsController _settingsController = null!;
	private BattleEventPresenter _eventPresenter = null!;
	private BattleSkillPresentationController _skillPresentationController = null!;
	private BattleBoardController _boardController = null!;
	private BattleActionPanelController _actionPanelController = null!;
	private BattleSurrenderCoordinator _surrenderCoordinator = null!;

	private TextureRect _background = null!;
	private Label _titleLabel = null!;
	private Label _subtitleLabel = null!;
	private Label _timelineValueLabel = null!;
	private BaseButton _surrenderButton = null!;
	private BaseButton _speedUpButton = null!;
	private CanvasItem _speedUpActive = null!;
	private BaseButton _autoBattleButton = null!;
	private CanvasItem _autoBattleActive = null!;
	private BattleBoardView _boardGrid = null!;
	private readonly Label _actor = new() { Name = "ActorReadout" };
	private readonly Label _vitals = new() { Name = "ActorVitals" };
	private Control _bottomHud = null!;
	private BattleSelectedSkillBox _selectedSkillBox = null!;
	private BaseButton _moveButton = null!;
	private BaseButton _statusButton = null!;
	private BaseButton _itemButton = null!;
	private BaseButton _restButton = null!;
	private BaseButton _endButton = null!;
	private BattleActionDrawer _actionDrawer = null!;
	private HBoxContainer _listContainer = null!;
	private BattleLogDrawer _logDrawer = null!;
	private Control _overlayRoot = null!;
	private PanelHost _panels = null!;
	public Control? BackTarget => _panels.BackTarget;
	private static int PlayerTeam => GameRoot.Config.BattlePlayerTeam;

	public override void _Ready()
	{
		GetNode<Label>("%TimelineCaptionLabel").Text = GameRoot.Display.Ui("panel.timeline");
		GetNode<TextureButton>("%SurrenderButton").TooltipText = GameRoot.Display.Ui("panel.surrender");
		GetNode<TextureButton>("%AutoBattleButton").TooltipText = GameRoot.Display.Ui("panel.auto");
		GetNode<TextureButton>("%SpeedUpButton").TooltipText = GameRoot.Display.Ui("panel.speed");
		_background = GetNode<TextureRect>("%Background");
		_background.Texture = null;
		_titleLabel = GetNode<Label>("%TitleLabel");
		_subtitleLabel = GetNode<Label>("%SubtitleLabel");
		_timelineValueLabel = GetNode<Label>("%TimelineValueLabel");
		_surrenderButton = GetNode<BaseButton>("%SurrenderButton");
		_speedUpButton = GetNode<BaseButton>("%SpeedUpButton");
		_speedUpActive = GetNode<CanvasItem>("%SpeedUpActive");
		_autoBattleButton = GetNode<BaseButton>("%AutoBattleButton");
		_autoBattleActive = GetNode<CanvasItem>("%AutoBattleActive");
		_boardGrid = GetNode<BattleBoardView>("%BoardGrid");
		_bottomHud = GetNode<Control>("%BottomHud");
		_selectedSkillBox = GetNode<BattleSelectedSkillBox>("%BattleSelectedSkillBox");
		_actionDrawer = GetNode<BattleActionDrawer>("%BattleActionDrawer");
		_moveButton = _actionDrawer.MoveButton;
		_statusButton = _actionDrawer.StatusButton;
		_itemButton = _actionDrawer.ItemButton;
		_restButton = _actionDrawer.RestButton;
		_endButton = _actionDrawer.EndButton;
		_listContainer = GetNode<HBoxContainer>("%ListContainer");
		_logDrawer = GetNode<BattleLogDrawer>("%BattleLogDrawer");
		_overlayRoot = GetNode<Control>("%OverlayRoot");
		_lifetime = new MediaOwner(this);
		_panels = new PanelHost(_overlayRoot);
		_skillPresentationController = new BattleSkillPresentationController(
			this,
			_boardGrid,
			_overlayRoot,
			BattleLegendOverlayScene,
			() => _eventPresenter);
		_eventPresenter = new BattleEventPresenter(
			_boardGrid,
			_logDrawer,
			() => _state,
			_skillPresentationController.Schedule);
		_boardController = new BattleBoardController(
			_boardGrid,
			PlayerTeam,
			() => _state,
			() => _flowContext?.GetReachablePositions() ?? new Dictionary<GridPosition, int>(),
			() => _lifetime?.IsCurrent == true && !_surrenderCoordinator.IsConfirming &&
				!_panels.HasPanels && _flow?.IsBattleEnded != true && !GetTree().Paused);
		_surrenderCoordinator = new BattleSurrenderCoordinator(
			() => _flow,
			() => _flowContext,
			exception => _flowFailure.TrySetException(exception));
		_actionPanelController = new BattleActionPanelController(
			PlayerTeam,
			() => _state,
			() => _flowContext?.Engine,
			DispatchIntent,
			_surrenderCoordinator.Request,
			new BattleActionPanelView(
				_selectedSkillBox,
				_moveButton,
				_statusButton,
				_itemButton,
				_restButton,
				_endButton,
				_surrenderButton,
				_actionDrawer,
				_listContainer,
				_panels),
			new BattleActionPanelScenes(
				BattleSkillBoxScene,
				BattleItemPanelScene,
				BattleStatusPanelScene));
		_settingsController = new BattleSettingsController(
			_boardGrid,
			_speedUpActive,
			_autoBattleActive,
			() => _flowContext?.IsAutoBattleEnabled == true,
			enabled => _flowContext?.SetAutoBattleEnabled(enabled),
			IsInsideTree,
			AppendLog);
		_settlementController = new BattleSettlementController(
			this,
			BattleSettlementPanelScene,
			_panels,
			AppendLog);
		_boardGrid.CellActivated += position => DispatchIntent(new BattleUiIntent.ActivateCell(position));
		_boardGrid.HoveredCellChanged += position => DispatchIntent(new BattleUiIntent.HoverCell(position));
		_boardGrid.BackRequested += () => DispatchIntent(new BattleUiIntent.Back());
		_boardGrid.UnitPresentationPositionChanged += RefreshBoardForPresentedUnitPosition;
		_speedUpButton.Pressed += _settingsController.ToggleSpeedUp;
		_autoBattleButton.Pressed += () => DispatchIntent(new BattleUiIntent.ToggleAutoBattle());
		_actionPanelController.BindButtons();
		_settingsController.RefreshButtons();
		ArrangeField();

		if (_isConfigured)
		{
			_startTask = StartBattleAsync();
		}
	}

	private void ArrangeField()
	{
		var chrome = GetNode<Control>("BattleUiRoot");
		var clock = chrome.GetNode<TextureRect>("TopClock");
		JianghuTheme.Band(chrome, BattlefieldLayout.Header);
		clock.SetAnchorsPreset(LayoutPreset.TopWide);
		clock.OffsetLeft = clock.OffsetTop = clock.OffsetRight = 0;
		clock.OffsetBottom = BattlefieldLayout.Header;
		clock.SelfModulate = new Color(1, 1, 1, .38f);
		clock.AddChild(_actor);
		clock.AddChild(_vitals);
		var caption = GetNode<Label>("%TimelineCaptionLabel");
		JianghuTheme.Caption(_titleLabel, 40, true);
		JianghuTheme.Caption(_subtitleLabel, 25);
		JianghuTheme.Caption(caption, 25);
		JianghuTheme.Caption(_timelineValueLabel, 30, true);
		JianghuTheme.Caption(_actor, 31, true);
		JianghuTheme.Caption(_vitals, 24);
		JianghuBook.Place(_titleLabel, 70, 6, 555, 54);
		JianghuBook.Place(caption, 650, 12, 120, 42);
		JianghuBook.Place(_timelineValueLabel, 776, 10, 196, 46);
		JianghuBook.Place(_subtitleLabel, 72, 57, 880, 70);
		_subtitleLabel.AutowrapMode = TextServer.AutowrapMode.WordSmart;
		_subtitleLabel.MaxLinesVisible = 2;
		_subtitleLabel.MouseFilter = _titleLabel.MouseFilter = MouseFilterEnum.Pass;
		_subtitleLabel.AddThemeConstantOverride("line_spacing", 0);
		JianghuBook.Place(_actor, 976, 12, 474, 45);
		JianghuBook.Place(_vitals, 976, 56, 537, 58);
		JianghuTheme.Field(clock, "battle");
		int i = 0;
		foreach (var op in new[] { _speedUpButton, _autoBattleButton, _surrenderButton })
		{
			op.Scale = new(.68f, .68f);
			op.OffsetLeft = -136 - i++ * 132;
			op.OffsetRight = op.OffsetLeft + (op == _autoBattleButton ? 185 : 158);
			op.Position = new(op.Position.X, 10);
		}
		_bottomHud.OffsetTop = -BattlefieldLayout.Actions;
		JianghuTheme.Band(_bottomHud, BattlefieldLayout.Actions, true);
		var backdrop = _bottomHud.GetNode<TextureRect>("ActionBarBg");
		backdrop.OffsetTop = 0;
		backdrop.Modulate = new Color(1, 1, 1, .45f);
		var stroke = _bottomHud.GetNode<TextureRect>("BottomStrip");
		stroke.OffsetTop = 0;
		stroke.OffsetBottom = BattlefieldLayout.Actions;
		_selectedSkillBox.SetAnchorsPreset(LayoutPreset.TopLeft);
		_selectedSkillBox.Scale = new(.68f, .68f);
		_selectedSkillBox.Position = new(53, 7);
		var list = _bottomHud.GetNode<ScrollContainer>("ListScroll");
		list.SetAnchorsPreset(LayoutPreset.FullRect);
		list.OffsetLeft = 248;
		list.OffsetRight = -708;
		list.OffsetTop = 4;
		list.OffsetBottom = -4;
		var margin = _listContainer.GetParent<MarginContainer>();
		margin.AddThemeConstantOverride("margin_left", 74);
		_listContainer.AddThemeConstantOverride("separation", 78);
		margin.AddThemeConstantOverride("margin_top", 25);
		margin.AddThemeConstantOverride("margin_bottom", 12);
		JianghuTheme.Field(_bottomHud, "action");
		_boardGrid.InputAvailable = () => _lifetime?.IsCurrent == true && !_panels.HasPanels &&
			!_surrenderCoordinator.IsConfirming && !GetTree().Paused && _flow?.IsBattleEnded != true;
		_logDrawer.OccupiedSpaceChanged += FitBoard;
		Resized += FitBoard;
		// A wide viewport also translates the centered design root during layout.
		_boardGrid.GetParent<Control>().ItemRectChanged += FitBoard;
		Game.OnLanguageChanged(this, () =>
		{
			_boardGrid.CancelGesture();
			caption.Text = Game.Display.Ui("panel.timeline");
			_surrenderButton.TooltipText = Game.Display.Ui("panel.surrender");
			_autoBattleButton.TooltipText = Game.Display.Ui("panel.auto");
			_speedUpButton.TooltipText = Game.Display.Ui("panel.speed");
			if (_state == null || _interaction == null) return;
			_boardController.Translate(_interaction);
			RenderHeader(_state, _interaction.Kind);
		});
	}

	private void FitBoard()
	{
		var grid = _boardGrid.CustomMinimumSize;
		if (grid.X <= 0 || grid.Y <= 0 || Size.X <= 552 || Size.Y <= BattlefieldLayout.Header + BattlefieldLayout.Actions) return;
		_boardGrid.LogOpen = _logDrawer.ReservesSpace;
		var layout = BattlefieldLayout.Fit(Size.X, Size.Y, grid.X, grid.Y, _logDrawer.ReservesSpace);
		var offset = new Vector2(layout.Left, layout.Top) - _boardGrid.GetParent<Control>().Position;
		var scale = Vector2.One * layout.Zoom;
		if (_boardGrid.Position != offset || _boardGrid.Scale != scale) _boardGrid.CancelGesture();
		_boardGrid.Position = offset;
		_boardGrid.Scale = scale;
	}

	public override void _Process(double delta)
	{
		if (_lifetime is not { IsCurrent: false } || IsQueuedForDeletion()) return;
		_flow?.Close();
		_skillPresentationController.Close();
		_settlementController.Cancel();
		QueueFree();
	}

	public override void _Input(InputEvent @event)
	{
		if (@event is InputEventKey { Keycode: Key.Space, Pressed: true, Echo: false } &&
			_lifetime?.IsCurrent == true && IsVisibleInTree() && !_surrenderCoordinator.IsConfirming && !_panels.HasPanels &&
			_flow?.IsBattleEnded != true && !GetTree().Paused && _skillPresentationController.Skip())
		{
			GetViewport().SetInputAsHandled();
			return;
		}
		if (@event is not InputEventMouseButton { Pressed: true } button ||
			button.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown))
		{
			return;
		}

		var hovered = GetViewport().GuiGetHoveredControl();
		if (hovered is null ||
			(hovered != this && hovered != _boardGrid &&
			 !_boardGrid.IsAncestorOf(hovered) && !_logDrawer.IsAncestorOf(hovered)))
		{
			return;
		}

		if (_logDrawer.TryScroll(button))
		{
			GetViewport().SetInputAsHandled();
		}
	}

	public async Task<bool> AwaitBattleAsync(CancellationToken cancellationToken = default)
	{
		var completionTask = _settlementController.AwaitAsync(cancellationToken);
		try
		{
			await _startTask.WaitAsync(cancellationToken);
			var completed = await Task.WhenAny(completionTask, _flowFailure.Task).WaitAsync(cancellationToken);
			await completed;
			return await completionTask;
		}
		catch
		{
			_settlementController.Cancel();
			if (GodotObject.IsInstanceValid(this)) QueueFree();
			throw;
		}
	}

	public override void _ExitTree()
	{
		_flow?.Close();
		_lifetime?.Dispose();
		_skillPresentationController?.Close();
		_surrenderCoordinator?.Dispose();
		_actionPanelController?.Dispose();
		_settingsController.RestoreTimeScale();
		base._ExitTree();
		_settlementController.Cancel();
	}

	private async Task StartBattleAsync()
	{
		if (_battleDefinition is null || _battleRequest is null)
		{
			throw new InvalidOperationException("Battle screen has not been configured.");
		}

		ApplyBattlePresentation(_battleDefinition);
		_state = GameRoot.BattleService.BuildBattleState(_battleRequest);
		_flowContext = new BattleFlowContext(this, _state);
		_flow = new BattleFlowStateMachine(_flowContext);
		_flow.BackgroundTaskFailed += exception => _flowFailure.TrySetException(exception);
		_settingsController.Load();
		_eventPresenter.Clear();
		AppendLog(GameRoot.Display.Ui("battle.begin", Game.Display.Name(_battleDefinition)));
		if (_state.RuleSettings.Instance is { SeriesPosition: not null } opening)
			AppendLog(ChallengeFormatter.Opening(opening, Game.Display));
		_flowContext.StartBattle();
		await _flow.StartAsync();
	}

	private void ApplyBattlePresentation(BattleDefinition battle)
	{
		_background.Texture = AssetResolver.LoadTexture(battle.Background);
		if (GameRoot.Audio.TrySceneMusic(SoundEvent.Battle, battle.Id)) return;
		if (!string.IsNullOrWhiteSpace(battle.Music))
		{
			GameRoot.Audio.PlayBgm(battle.Music);
			return;
		}

		GameRoot.Audio.PlayBgm(GameRoot.Config.RandomBattleMusics);
	}

	internal void RenderInteraction(BattleInteractionState interaction)
	{
		if (_state is null || !IsInsideTree())
		{
			return;
		}

		if (_interaction?.Kind != interaction.Kind || _interaction.SelectedItem != interaction.SelectedItem ||
			_interaction.SelectedSkill != interaction.SelectedSkill) _boardGrid.CancelGesture();
		_interaction = interaction;
		_boardController.RenderInteraction(interaction);
		RenderHeader(_state, interaction.Kind);
		_actionPanelController.RefreshActions(ResolveCapabilities(interaction));
		RefreshControlAvailability(interaction);
		_settingsController.RefreshButtons();
	}

	internal void BeginActionPresentation(BattleInteractionState interaction) =>
		RenderInteraction(interaction);

	internal void CommitBattleStateToView(BattleInteractionState interaction)
	{
		if (_state is null || !IsInsideTree())
		{
			return;
		}

		_interaction = interaction;
		_boardGrid.CancelGesture();
		_boardController.Commit(interaction);
		FitBoard();
		RenderHeader(_state, interaction.Kind);
		_actionPanelController.Render(interaction with { Capabilities = ResolveCapabilities(interaction) });
		RefreshControlAvailability(interaction);
		_settingsController.RefreshButtons();
	}

	private void RenderHeader(BattleState state, BattleFlowStateKind mode)
	{
		var header = BattlePresenter.CreateHeader(state, mode);
		var name = _battleDefinition == null ? header.Title : Game.Display.Name(_battleDefinition);
		if (state.RuleSettings.Instance is { SeriesPosition: { } round } opening)
		{
			_titleLabel.Text = GameRoot.Display.Ui("battle.position", round.Slot, round.Count, name);
			_titleLabel.ClipText = true;
			_titleLabel.TextOverrunBehavior = TextServer.OverrunBehavior.TrimEllipsis;
			_titleLabel.TooltipText = name + "\n" + ChallengeFormatter.Opening(opening, Game.Display);
		}
		else _titleLabel.Text = name;
		var unit = BattlePresenter.TryGetActingUnit(state);
		_actor.Text = unit == null ? "" : header.Title;
		_vitals.Text = unit == null ? "" :
			BattleUnitView.Vitals(unit.Hp, unit.MaxHp, unit.Mp, unit.MaxMp, unit.Rage).Replace("\n", "   ");
		_subtitleLabel.Text = header.Subtitle;
		if (_interaction is { Kind: BattleFlowStateKind.SelectingSkillTarget,
			SelectedSkill: { } skill, HoveredPosition: { } center } &&
			_flowContext?.Engine is { } engine &&
			GameRoot.ContentRepository.Texts.Find(TextSlot.Forecast, skill.Id) != null &&
			RuleTextView.Formatter(_subtitleLabel).Forecast(engine, state, skill, center) is { } forecast)
			_subtitleLabel.Text = forecast;
		if (_boardController.RangeHint is { } range)
			_subtitleLabel.Text = _subtitleLabel.Text == header.Subtitle ? range : $"{_subtitleLabel.Text}\n{range}";
		_subtitleLabel.TooltipText = _subtitleLabel.Text;
		_timelineValueLabel.Text = header.TimelineTick.ToString(CultureInfo.InvariantCulture);
	}

	public void Configure(SpecialBattleRequest request)
	{
		ArgumentNullException.ThrowIfNull(request);
		ArgumentException.ThrowIfNullOrWhiteSpace(request.BattleId);
		ArgumentNullException.ThrowIfNull(request.SelectedCharacterIds);

		_battleDefinition = GameRoot.ContentRepository.GetBattle(request.BattleId);
		_battleRequest = request;
		_isConfigured = true;

		if (IsInsideTree())
		{
			_startTask = StartBattleAsync();
		}
	}

	internal void PresentCommandResult(BattleCommandResult<BattleActionResult> result)
	{
		_eventPresenter.AppendMessages(result.Messages);
		if (result.Failure is null)
		{
			return;
		}

		UIRoot.Instance.ShowToast(BattleCommandFailurePresenter.Format(result.Failure, Game.Display), ToastTone.Error);
		GameRoot.Logger.Warning(
			$"Battle command rejected: reason={result.Failure.Reason}, " +
			$"remainingTurns={result.Failure.RemainingTurns?.ToString(CultureInfo.InvariantCulture) ?? "none"}.");
	}

	internal void AppendMessages(IReadOnlyList<BattleMessage> messages) =>
		_eventPresenter.AppendMessages(messages);

	internal void AppendLog(string text) => _eventPresenter.AppendLog(text);

	internal void BindState(BattleState state) => _state = state;

	internal Task ShowBattleEndedAsync(bool isWin)
	{
		_surrenderCoordinator.Cancel();
		_settingsController.Save();
		return _settlementController.CompleteAsync(isWin, _state, _battleRequest);
	}

	internal Task<InventoryEntry?> ShowItemPanelAsync() =>
		_actionPanelController.ShowItemPanelAsync();

	internal void ShowStatusPanel() => _actionPanelController.ShowStatusPanel();

	internal void PresentAutoBattleSetting(bool enabled)
	{
		_settingsController.PresentAutoBattle(enabled);
		RefreshGlobalControls();
	}

	internal void RefreshGlobalControls()
	{
		if (_interaction is not null)
		{
			_actionPanelController.RefreshActions(ResolveCapabilities(_interaction));
			RefreshControlAvailability(_interaction);
			_settingsController.RefreshButtons();
		}
	}

	internal void ApplyActingUnitFacing(BattleUnit actingUnit) => _boardGrid.ApplyUnitFacing(actingUnit.Id, actingUnit.Facing);

	internal Task PlayMoveAsync(BattleUnit actingUnit, IReadOnlyList<GridPosition> movementPath) =>
		_skillPresentationController.PlayMoveAsync(actingUnit, movementPath);

	internal Task PlayMoveRollbackAsync(BattleUnit actingUnit) =>
		_skillPresentationController.PlayMoveRollbackAsync(actingUnit);

	internal Task PlaySkillAsync(
		BattleUnit actingUnit,
		SkillInstance skill,
		BattleCommandResult<BattleActionResult> result) =>
		_skillPresentationController.PlaySkillAsync(actingUnit, skill, result);

	private BattleUiCapabilities ResolveCapabilities(BattleInteractionState interaction) =>
		_flowContext?.IsSurrenderRequested == true
			? interaction.Capabilities with
			{
				CanActivateBoard = false,
				CanSelectMove = false,
				CanSelectSkill = false,
				CanOpenItem = false,
				CanRest = false,
				CanEndAction = false,
				CanOpenStatus = false,
				CanSurrender = false,
			}
			: _flowContext?.State.CanSurrender == false
				? interaction.Capabilities with { CanSurrender = false }
				: interaction.Capabilities;

	private void RefreshControlAvailability(BattleInteractionState interaction)
	{
		_bottomHud.Visible = !GameRoot.UserSettings.Current.HideBattleHudDuringAutomatedTurns ||
			(_flowContext?.ActingUnit is { } actor && _flow?.IsManual(actor) == true);
		_speedUpButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded;
		_autoBattleButton.Disabled = interaction.Kind == BattleFlowStateKind.BattleEnded ||
			_state is { AcceptsCommands: false } ||
			_flowContext?.IsSurrenderRequested == true;
	}

	private void DispatchIntent(BattleUiIntent intent)
	{
		if (_panels.HasPanels || _surrenderCoordinator.IsConfirming) return;
		if (intent is not BattleUiIntent.HoverCell) _boardGrid.CancelGesture();
		if (PlayingAction && intent is not (BattleUiIntent.ToggleAutoBattle or BattleUiIntent.Surrender)) return;
		if (_flow is not null)
		{
			_ = ObserveIntentAsync(_flow.DispatchAsync(intent));
		}
	}

	private void RefreshBoardForPresentedUnitPosition()
	{
		if (_interaction is not null && _state is not null && IsInsideTree())
		{
			_boardController.RenderInteraction(_interaction);
		}
	}

	private async Task ObserveIntentAsync(Task task)
	{
		try
		{
			await task;
		}
		catch (Exception exception)
		{
			_flowFailure.TrySetException(exception);
		}
	}

}
