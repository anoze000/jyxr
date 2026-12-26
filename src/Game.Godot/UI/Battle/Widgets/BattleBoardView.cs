using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Presentation.Battle;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

public partial class BattleBoardView : Control
{
	private static readonly Vector2[] Corners = [new(-1, -1), new(1, -1), new(1, 1), new(-1, 1)];
	private const int CellTextFontSize = 13;
	private static PresentationTiming Timing => Game.ContentRepository.Timing;
	private const float FloatTextHeadOffsetY = 90f;
	private static readonly Color BorderColor = new("F3DCA37D");
	private static readonly Color TextColor = Colors.White;

	[Export]
	public PackedScene BattleUnitViewScene { get; set; } = null!;

	[Export]
	public PackedScene BattleSkillViewScene { get; set; } = null!;

	[Export]
	public PackedScene BattleFloatTextScene { get; set; } = null!;

	private readonly Dictionary<GridPosition, BattleBoardCellVisual> _cells = [];
	private readonly Dictionary<string, BattleUnitView> _unitViews = new(StringComparer.Ordinal);
	private readonly Dictionary<string, GridPosition> _presentedUnitPositions = new(StringComparer.Ordinal);
	private sealed class FloatQueue(BattleUnitView view, long life, double delay)
	{
		internal readonly BattleUnitView View = view;
		internal readonly long Life = life;
		internal readonly Queue<QueuedFloatText> Items = new();
		internal double Remaining = delay;
	}
	private readonly Dictionary<string, FloatQueue> _queuedFloatTexts = new(StringComparer.Ordinal);
	private readonly List<(BattleFloatText Text, BattleUnitView? View, long Life)> _liveFloats = [];
	private readonly List<Rect2> _floatBounds = [];
	// Visual drift never advances battle draws or the Godot stream used by training.
	private readonly Random _drift = new(0);
	internal bool LogOpen { get; set; }
	private Game.StateOwner _owner;
	internal int PendingFloats => _queuedFloatTexts.Values.Sum(q => q.Items.Count);

	private CellLayout _layout;
	private (MouseButton Button, GridPosition? Cell, Func<bool> Current)? _press;
	internal Func<bool>? InputAvailable { get; set; }
	internal void CancelGesture() => _press = null;
	private GridPosition? _hoveredCell;
	private Node2D _combatantLayer = null!;
	private Node2D _effectLayer = null!;
	private bool _showBaseBoard = true;

	private sealed record QueuedFloatText(string Text, BattleFloatTextStyle Style);

	public event Action<GridPosition>? CellActivated;

	public event Action? BackRequested;

	public event Action<GridPosition?>? HoveredCellChanged;

	public event Action? UnitPresentationPositionChanged;

	public IReadOnlyDictionary<string, GridPosition> PresentedUnitPositions => _presentedUnitPositions;

	public bool ShowBaseBoard
	{
		get => _showBaseBoard;
		set
		{
			if (_showBaseBoard == value)
			{
				return;
			}

			_showBaseBoard = value;
			QueueRedraw();
		}
	}

	public override void _Ready()
	{
		_owner = Game.CaptureOwner();
		_combatantLayer = GetNode<Node2D>("%CombatantLayer");
		_effectLayer = GetNode<Node2D>("%EffectLayer");
	}

	internal void SetGridGeometry(int gridWidth, int gridHeight, int cellWidth, int cellHeight, int cellGap)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(gridWidth, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(gridHeight, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(cellWidth, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(cellHeight, 1);

		var next = new CellLayout(gridWidth, gridHeight, cellWidth, cellHeight, Math.Max(0, cellGap));
		if (_layout != next) CancelGesture();
		_layout = next;
	}

	public void RenderGrid(
		int gridWidth,
		int gridHeight,
		int cellWidth,
		int cellHeight,
		int cellGap,
		IReadOnlyList<BattleBoardCellVisual> cells)
	{
		ArgumentNullException.ThrowIfNull(cells);
		SetGridGeometry(gridWidth, gridHeight, cellWidth, cellHeight, cellGap);

		_cells.Clear();
		foreach (var cell in cells)
		{
			_cells[cell.Position] = cell;
		}

		CustomMinimumSize = new Vector2(_layout.Width, _layout.Height);
		Size = CustomMinimumSize;
		QueueRedraw();
	}

	internal Control? UnitHitArea(string id) =>
		_unitViews.TryGetValue(id, out var view) ? view.GetNode<Control>("%TooltipHitArea") : null;

	internal void TranslateUnit(BattleUnit unit, BattleMeter? meter)
	{
		if (!_unitViews.TryGetValue(unit.Id, out var view) || view.Generation != unit.LifeGeneration) return;
		view.ShowReadout(Game.Display.Name(unit.Character), unit.Hp, unit.MaxHp, unit.Mp, unit.MaxMp, unit.Rage,
			unit.ActiveBuffs.Select(static buff => new BattleBoardBuffVisual(Game.Display.Name(buff.Definition),
				buff.Definition.IsDebuff, buff.Level, buff.RemainingTurns)).ToArray(), meter);
	}

	public void RenderUnits(IReadOnlyList<BattleBoardUnitVisual> units)
	{
		ArgumentNullException.ThrowIfNull(units);

		var activeUnitIds = new HashSet<string>(StringComparer.Ordinal);
		foreach (var unit in units)
		{
			activeUnitIds.Add(unit.UnitId);
			_presentedUnitPositions[unit.UnitId] = unit.Position;
			var isExistingView = _unitViews.TryGetValue(unit.UnitId, out var unitView);
			unitView ??= GetOrCreateUnitView(unit.UnitId);
			unitView.Configure(unit);

			var targetPosition = ResolveUnitAnchor(unit.Position);
			if (!isExistingView)
			{
				unitView.Position = targetPosition;
				unitView.PlayIdle();
				continue;
			}

			if (unitView.Position.DistanceSquaredTo(targetPosition) > 1f)
			{
				unitView.Position = targetPosition;
				unitView.PlayIdle();
			}
			else
			{
				unitView.Position = targetPosition;
			}
		}

		foreach (var staleUnitId in _unitViews.Keys.Except(activeUnitIds, StringComparer.Ordinal).ToArray())
		{
			if (_unitViews.Remove(staleUnitId, out var staleView))
			{
				staleView.QueueFree();
			}

			_queuedFloatTexts.Remove(staleUnitId);
			staleView?.CancelMovement();
			_presentedUnitPositions.Remove(staleUnitId);
		}
	}

	public async Task PlayUnitMoveAsync(
		string unitId,
		IReadOnlyList<GridPosition> path,
		BattleMovementPresentationMode mode, PresentationRun? run = null)
	{
		if (!_unitViews.TryGetValue(unitId, out var unitView) || path.Count == 0)
		{
			return;
		}

		if (run?.Aborted == true || !_owner.IsAlive(this)) return;
		if (Timing.MoveStepMs == 0 || run?.Skipped == true) mode = BattleMovementPresentationMode.Instant;
		var movement = unitView.BeginMovement();
		unitView.PlayMoveLoop();
		foreach (var position in mode == BattleMovementPresentationMode.Instant ? [path[^1]] : path)
		{
			var targetPosition = ResolveUnitAnchor(position);
			if (targetPosition.X < unitView.Position.X)
			{
				unitView.ApplyFacing(BattleFacing.Left);
			}
			else if (targetPosition.X > unitView.Position.X)
			{
				unitView.ApplyFacing(BattleFacing.Right);
			}

			if (mode == BattleMovementPresentationMode.Instant)
			{
				unitView.Position = targetPosition;
				SetPresentedUnitPosition(unitId, position);
				break;
			}

			var midpoint = unitView.Position.Lerp(targetPosition, 0.5f);
			await TweenUnitPositionAsync(unitView, movement, midpoint, run);
			if (!unitView.Moving(movement) || run?.Aborted == true) return;
			if (run?.Skipped != true) SetPresentedUnitPosition(unitId, position);
			await TweenUnitPositionAsync(unitView, movement, targetPosition, run);
			if (!unitView.Moving(movement) || run?.Aborted == true) return;
			if (run?.Skipped == true)
			{
				var final = ResolveUnitAnchor(path[^1]);
				for (int i = path.Count - 1; i >= 0; --i)
				{
					var from = i == 0 ? unitView.Position : ResolveUnitAnchor(path[i - 1]);
					var to = ResolveUnitAnchor(path[i]);
					if (Mathf.IsEqualApprox(to.X, from.X)) continue;
					unitView.ApplyFacing(to.X < from.X ? BattleFacing.Left : BattleFacing.Right);
					break;
				}
				unitView.Position = final;
				SetPresentedUnitPosition(unitId, path[^1]);
				break;
			}
		}
		unitView.PlayIdle();
	}

	private async Task TweenUnitPositionAsync(BattleUnitView unitView, long movement, Vector2 targetPosition, PresentationRun? run)
	{
		if (run is { Playing: false }) return;
		var tween = CreateTween();
		tween.TweenMethod(Callable.From<Vector2>(value =>
		{
			if (unitView.Moving(movement)) unitView.Position = value;
		}), unitView.Position, targetPosition, Timing.MoveStepMs / 2000d)
			.SetTrans(Tween.TransitionType.Linear)
			.SetEase(Tween.EaseType.InOut);
		var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
		void Finish() => done.TrySetResult();
		tween.Finished += Finish;
		TreeExiting += Finish;
		try
		{
			if (run == null) await done.Task;
			else await run.WaitAsync(done.Task);
		}
		finally
		{
			if (IsInstanceValid(this)) TreeExiting -= Finish;
			if (IsInstanceValid(tween) && tween.IsValid()) tween.Kill();
		}
	}

	private void SetPresentedUnitPosition(string unitId, GridPosition position)
	{
		if (_presentedUnitPositions.TryGetValue(unitId, out var current) && current == position)
		{
			return;
		}

		_presentedUnitPositions[unitId] = position;
		UnitPresentationPositionChanged?.Invoke();
	}

	public void PlayAttack(string actingUnitId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(actingUnitId);

		if (_unitViews.TryGetValue(actingUnitId, out var actingView))
		{
			actingView.PlayAttack();
		}
	}

	public void PlayHit(string unitId)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.PlayHit();
		}
	}

	public void ApplyUnitFacing(string unitId, BattleFacing facing)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.ApplyFacing(facing);
		}
	}

	internal void PlayFrames(string caster, long generation, BattleFacing facing,
		IReadOnlyList<GridPosition> impacts, IReadOnlyList<CastVisual> effects, VisualMoment moment)
	{
		if (effects.Count == 0 || !_unitViews.TryGetValue(caster, out var view) || view.Generation != generation) return;
		var owner = Game.CaptureOwner();
		bool Current() => owner.IsAlive(this) && owner.IsAlive(view) && view.Generation == generation &&
			_unitViews.GetValueOrDefault(caster) == view;
		foreach (var binding in effects)
		{
			if (binding.Moment != moment) continue;
			if (binding.Anchor == VisualAnchor.Cells)
			{
				foreach (var cell in impacts.Distinct()) Spawn(ResolveUnitAnchor(cell), binding.Clip);
			}
			else Spawn(binding.Anchor == VisualAnchor.Board ? CustomMinimumSize * 0.5f : view.Position, binding.Clip);
		}

		void Spawn(Vector2 position, VisualClip clip)
		{
			var anchor = new Node2D { Name = "VisualAnchor", Position = position };
			var player = new BattleFramePlayer { Name = "EffectFrames", TextureFilter = TextureFilterEnum.Nearest };
			anchor.AddChild(player);
			_effectLayer.AddChild(anchor);
			if (!player.Play(clip, facing, false, Current, anchor.QueueFree)) anchor.QueueFree();
		}
	}

	public async Task PlaySkillImpactAsync(
		IReadOnlyList<GridPosition> impactPositions,
		string? skillAnimationId)
	{
		ArgumentNullException.ThrowIfNull(impactPositions);

		await Task.WhenAll(impactPositions.Select(pos =>
			PlaySkillAnimationAtAsync(ResolveUnitAnchor(pos), skillAnimationId)));
	}

	public Task PlaySkillAnimationAtAsync(Vector2 position, string? skillAnimationId)
	{
		var skillAnimation = AssetResolver.LoadSkillAnimation(skillAnimationId);
		if (skillAnimation is null)
		{
			return Task.CompletedTask;
		}

		if (BattleSkillViewScene is null)
		{
			throw new InvalidOperationException("BattleSkillViewScene is not assigned.");
		}

		var instance = BattleSkillViewScene.Instantiate();
		if (instance is not BattleSkillView effectView)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle skill view scene root must be BattleSkillView.");
		}

		effectView.Position = position;
		_effectLayer.AddChild(effectView);
		return effectView.PlayAsync(skillAnimation);
	}

	public void PlayFloatText(string unitId, string text, BattleFloatTextStyle style)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		if (!_unitViews.TryGetValue(unitId, out var view)) return;
		if (!_queuedFloatTexts.TryGetValue(unitId, out var queue) || queue.View != view || queue.Life != view.Generation)
			_queuedFloatTexts[unitId] = queue = new(view, view.Generation, Timing.FloatStartMs);
		queue.Items.Enqueue(new QueuedFloatText(text, style));
	}

	public void PlayPopupText(string text, BattleFloatTextStyle style)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		PlayFloatTextAt(CustomMinimumSize * 0.5f, text, style, popup: true);
	}

	public void PlaySpeech(string unitId, string text)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
		ArgumentException.ThrowIfNullOrWhiteSpace(text);

		if (_unitViews.TryGetValue(unitId, out var unitView))
		{
			unitView.ShowSpeech(text);
		}
	}

	public override void _Draw()
	{
		base._Draw();
		var font = GetThemeDefaultFont();
		if (font is null)
		{
			return;
		}

		for (var y = 0; y < _layout.Rows; y++)
		{
			for (var x = 0; x < _layout.Columns; x++)
			{
				var position = new GridPosition(x, y);
				if (!_cells.TryGetValue(position, out var cell))
				{
					continue;
				}

				var rect = ResolveCellRect(position);
				if (_showBaseBoard || cell.HasOverlay)
				{
					DrawRect(rect, cell.Color);
				}

				if (_showBaseBoard)
				{
					DrawRect(rect, BorderColor, false, 1.5f);
					if (cell.IsInteractive)
					{
						var accent = new Color(_hoveredCell == position ? "FFFAE0" : "FDD994");
						foreach (var direction in Corners)
						{
							var corner = rect.GetCenter() + direction * (rect.Size / 2 - Vector2.One * 3);
							DrawLine(corner, corner - new Vector2(direction.X * 19, 0), accent, 4);
							DrawLine(corner, corner - new Vector2(0, direction.Y * 19), accent, 4);
						}
					}
					DrawCellText(font, rect, cell.Label);
				}
			}
		}
	}

	public override void _GuiInput(InputEvent @event)
	{
		base._GuiInput(@event);

		if (InputAvailable?.Invoke() == false) { CancelGesture(); return; }
		if (@event is InputEventMouseMotion motion) UpdateHoveredCell(motion.Position);
		if (@event is not InputEventMouseButton { ButtonIndex: MouseButton.Left or MouseButton.Right } button)
			return;

		UpdateHoveredCell(button.Position);
		if (button.Pressed)
		{
			_press = (button.ButtonIndex, _hoveredCell, JianghuBook.Capture(this));
			return;
		}
		var press = _press;
		CancelGesture();
		if (press is not { } start || start.Button != button.ButtonIndex || !start.Current()) return;
		if (start.Button == MouseButton.Right) BackRequested?.Invoke();
		else if (_hoveredCell is { } target && start.Cell == target) CellActivated?.Invoke(target);
	}

	public override void _Notification(int what)
	{
		base._Notification(what);
		if (what == NotificationMouseExit && _hoveredCell is not null)
		{
			_hoveredCell = null;
			QueueRedraw();
			HoveredCellChanged?.Invoke(null);
		}
	}

	private void UpdateHoveredCell(Vector2 mousePosition)
	{
		GridPosition? hovered = TryGetCellAt(mousePosition, out var position) &&
			_cells.TryGetValue(position, out var cell) &&
			cell.IsInteractive
			? position
			: null;
		if (_hoveredCell == hovered)
		{
			return;
		}

		_hoveredCell = hovered;
		QueueRedraw();
		HoveredCellChanged?.Invoke(hovered);
	}

	private bool TryGetCellAt(Vector2 point, out GridPosition position) =>
		_layout.TryHit(point.X, point.Y, out position);

	private Rect2 ResolveCellRect(GridPosition position) =>
		new(_layout.Left(position.X), _layout.Top(position.Y), _layout.CellWidth, _layout.CellHeight);

	private Vector2 ResolveUnitAnchor(GridPosition position)
	{
		var rect = ResolveCellRect(position);
		return new Vector2(
			rect.Position.X + rect.Size.X * 0.5f,
			rect.Position.Y + rect.Size.Y * 0.5f);
	}

	private BattleUnitView GetOrCreateUnitView(string unitId)
	{
		if (_unitViews.TryGetValue(unitId, out var existingView))
		{
			return existingView;
		}

		if (BattleUnitViewScene is null)
		{
			throw new InvalidOperationException("BattleUnitViewScene is not assigned.");
		}

		var instance = BattleUnitViewScene.Instantiate();
		if (instance is not BattleUnitView unitView)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle unit view scene root must be BattleUnitView.");
		}

		unitView.Name = $"Unit_{unitId}";
		_combatantLayer.AddChild(unitView);
		_unitViews[unitId] = unitView;
		return unitView;
	}

	private void PlayFloatTextAt(Vector2 position, string text, BattleFloatTextStyle style, bool popup = false, BattleUnitView? view = null)
	{
		if (BattleFloatTextScene is null)
		{
			throw new InvalidOperationException("BattleFloatTextScene is not assigned.");
		}

		var instance = BattleFloatTextScene.Instantiate();
		if (instance is not BattleFloatText floatText)
		{
			instance.QueueFree();
			throw new InvalidOperationException("Battle float text scene root must be BattleFloatText.");
		}

		floatText.Position = position;
		_effectLayer.AddChild(floatText);
		_liveFloats.Add((floatText, view, view?.Generation ?? 0));
		if (popup)
		{
			floatText.PlayPopup(text, BattleFloatTextTheme.ResolveColor(style));
			return;
		}

		floatText.Play(text, BattleFloatTextTheme.ResolveColor(style), _drift);
	}

	public override void _Process(double delta)
	{
		if (_liveFloats.Count == 0 && _queuedFloatTexts.Count == 0) return;
		if (!_owner.IsAlive(this))
		{
			ClearTransient();
			return;
		}
		for (int i = _liveFloats.Count - 1; i >= 0; --i)
		{
			var (text, view, life) = _liveFloats[i];
			if (_owner.IsAlive(text) && (view == null || _owner.IsAlive(view) && view.Generation == life)) continue;
			if (IsInstanceValid(text)) text.QueueFree();
			_liveFloats.RemoveAt(i);
		}
		foreach (var (id, queue) in _queuedFloatTexts.ToArray())
		{
			var view = queue.View;
			if (!_owner.IsAlive(view) || view.Generation != queue.Life || _unitViews.GetValueOrDefault(id) != view)
			{
				_queuedFloatTexts.Remove(id);
				continue;
			}
			queue.Remaining -= delta * 1000;
			if (queue.Remaining > 0) continue;
			if (queue.Items.TryDequeue(out var item))
			{
				PlayFloatTextAt(view.Position + new Vector2(0f, -FloatTextHeadOffsetY), item.Text, item.Style, view: view);
				queue.Remaining += Timing.FloatSpacingMs;
			}
			else _queuedFloatTexts.Remove(id);
		}
		var lane = GetViewportRect()
			.GrowIndividual(-(LogOpen ? BattlefieldLayout.LogWidth : BattlefieldLayout.LogTab),
				-BattlefieldLayout.Header, -BattlefieldLayout.LogTab, -BattlefieldLayout.Actions);
		if (!lane.HasArea()) return;
		_floatBounds.Clear();
		foreach (var (text, _, _) in _liveFloats)
			text.Arrange(lane, _floatBounds);
	}

	internal void ClearTransient()
	{
		_queuedFloatTexts.Clear();
		_liveFloats.Clear();
		if (IsInstanceValid(_effectLayer))
			foreach (Node node in _effectLayer.GetChildren())
			{
				if (node is CanvasItem visual) visual.Hide();
				node.QueueFree();
			}
		foreach (var view in _unitViews.Values)
			if (_owner.IsAlive(view)) view.ResetPresentation();
	}


	private void DrawCellText(Font font, Rect2 rect, string text)
	{
		if (string.IsNullOrWhiteSpace(text))
		{
			return;
		}

		var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
		if (lines.Length == 0)
		{
			return;
		}

		var lineHeight = CellTextFontSize + 6f;
		var totalHeight = lines.Length * lineHeight;
		var startY = rect.Position.Y + (rect.Size.Y - totalHeight) * 0.5f + CellTextFontSize;
		for (var index = 0; index < lines.Length; index++)
		{
			var line = lines[index];
			var size = font.GetStringSize(line, HorizontalAlignment.Left, -1, CellTextFontSize);
			var x = rect.Position.X + (rect.Size.X - size.X) * 0.5f;
			var y = startY + index * lineHeight;
			DrawString(font, new Vector2(x, y), line, HorizontalAlignment.Left, -1, CellTextFontSize, TextColor);
		}
	}
}

public sealed record BattleBoardCellVisual(
	GridPosition Position,
	string Label,
	Color Color,
	bool IsInteractive,
	bool HasOverlay);

public sealed record BattleBoardUnitVisual(
	string UnitId,
	string Name,
	GridPosition Position,
	BattleFacing Facing,
	AnimationLibrary? AnimationLibrary,
	bool IsActing,
	bool IsAlive,
	bool IsPlayerUnit,
	int Hp,
	int MaxHp,
	int Mp,
	int MaxMp,
	int Rage,
	int ActionGauge,
	Texture2D? PortraitTexture,
	IReadOnlyList<BattleBoardBuffVisual> Buffs,
	BattleMeter? Meter = null,
	ActorVisual? Appearance = null,
	long Generation = 0);

public sealed record BattleBoardBuffVisual(
	string Name,
	bool IsDebuff,
	int Level,
	int RemainingTurns);

public enum BattleMovementPresentationMode
{
	Instant,
	Step,
}
