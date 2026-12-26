using Game.Application.Formatters;
using Game.Core.Definitions;
using Game.Core.Battle;
using Game.Presentation.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Godot;

namespace Game.Godot.UI.Battle;

internal sealed class BattleBoardController(
    BattleBoardView board,
    int playerTeam,
    Func<BattleState?> stateProvider,
    Func<IReadOnlyDictionary<GridPosition, int>> reachablePositionsProvider,
    Func<bool>? inspectionAvailable = null)
{
    private readonly Game.StateOwner _owner = Game.CaptureOwner();
    private ReadingInspectorView? _inspector;
    private readonly HashSet<Control> _bound = [];
    private BattleState? _meterState;
    private IBattleEventWindows? _window;
    internal string? RangeHint { get; private set; }

    private const int CellWidth = 144;
    private const int CellHeight = 144;
    private const int CellGap = 6;
    private static readonly Color DefaultCellColor = new("332F2328");
    private static readonly Color MoveColor = new("207E77A3");
    private static readonly Color ActingColor = new("D69D46B8");
    private static readonly Color PlayerColor = new("32847F72");
    private static readonly Color EnemyColor = new("A832297D");
    private static readonly Color TargetColor = new("E7B4619C");
    private static readonly Color PossibleImpactColor = new(0.2f, 0.2f, 0.2f, 0.5f);
    private static readonly Color ActualImpactColor = new("C5462EC7");
    public void Commit(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;

        // Position units from the first commit, before highlights read their presented cells.
        board.SetGridGeometry(state.Grid.Width, state.Grid.Height, CellWidth, CellHeight, CellGap);
        RefreshUnits(state);
        RenderInteraction(interaction);
    }

    public void RenderInteraction(BattleInteractionState interaction)
    {
        var state = stateProvider();
        if (state is null) return;
        var highlights = ResolveHighlights(state, interaction);
        RangeHint = null;
        if (_owner.IsAlive(board) && Game.ContentRepository.Feedback.Find(FeedbackSlot.Range) != null &&
            interaction.Kind is BattleFlowStateKind.SelectingSkillTarget or BattleFlowStateKind.SelectingItemTarget &&
            BattlePresenter.TryGetActingUnit(state) is { } actor)
        {
            var centers = interaction.Kind == BattleFlowStateKind.SelectingSkillTarget ? highlights.Skill : highlights.Items;
            RangeHint = new BattleFeedbackFormatter(Game.ContentRepository, RuleTextView.Formatter(board))
                .Range(state, actor, interaction.HoveredPosition, centers,
                    interaction is { SelectedItem: { } item, HoveredPosition: { } center, Kind: BattleFlowStateKind.SelectingItemTarget }
                        && item.Definition.Access?.Area == null ? new HashSet<GridPosition> { center } : highlights.Actual);
        }
        var cells = BattlePresenter.CreateCells(state, playerTeam, board.PresentedUnitPositions)
            .Select(cell => new BattleBoardCellVisual(
                cell.Position,
                cell.Label,
                ResolveCellColor(cell, highlights),
                CanClick(cell.Position, highlights),
                HasOverlay(cell, highlights)))
            .ToArray();
        board.RenderGrid(state.Grid.Width, state.Grid.Height, CellWidth, CellHeight, CellGap, cells);
    }

    // Refresh labels only. Committing positions here would snap a moving unit to its destination.
    public void Translate(BattleInteractionState interaction)
    {
        if (stateProvider() is not { } state || !_owner.IsAlive(board)) return;
        var feedback = Game.ContentRepository.Feedback.Enabled
            ? new BattleFeedbackFormatter(Game.ContentRepository, RuleTextView.Formatter(board)) : null;
        foreach (var unit in state.Units)
            board.TranslateUnit(unit, feedback?.Meter(unit, _window));
        RenderInteraction(interaction);
    }

    private void RefreshUnits(BattleState state)
    {
        if (!_owner.IsAlive(board)) return;
        var actingUnitId = state.CurrentAction?.ActingUnitId;
        var feedback = Game.ContentRepository.Feedback.Enabled
            ? new BattleFeedbackFormatter(Game.ContentRepository, RuleTextView.Formatter(board)) : null;
        if (feedback != null && !ReferenceEquals(_meterState, state))
        {
            _meterState = state;
            _window = _owner.Session.ModState.BattleWindows as IBattleEventWindows;
        }
        board.RenderUnits(state.Units.Select(unit => new BattleBoardUnitVisual(
            unit.Id,
            Game.Display.Name(unit.Character),
            unit.Position,
            unit.Facing,
            AssetResolver.LoadCombatantAnimation(unit.Character),
            unit.Id == actingUnitId,
            unit.IsAlive,
            unit.Team == playerTeam,
            unit.Hp,
            unit.MaxHp,
            unit.Mp,
            unit.MaxMp,
            unit.Rage,
            (int)Math.Round(unit.ActionGauge, MidpointRounding.AwayFromZero),
            AssetResolver.LoadTexture(unit.Character.Portrait),
            unit.ActiveBuffs.Select(static buff => new BattleBoardBuffVisual(
                Game.Display.Name(buff.Definition), buff.Definition.IsDebuff, buff.Level, buff.RemainingTurns)).ToArray(),
            feedback?.Meter(unit, _window),
            unit.IsAlive ? Game.ContentRepository.Visuals.Resolve(unit) : null,
            unit.LifeGeneration))
            .ToArray());
        RefreshInspection(state, feedback);
    }

    private void RefreshInspection(BattleState state, BattleFeedbackFormatter? feedback)
    {
        if (_inspector == null && (feedback == null || !_owner.Session.Capabilities.Supports("ui.inspection"))) return;
        var previous = new HashSet<Control>(_bound);
        _bound.Clear();
        if (feedback != null)
        {
            foreach (var unit in state.Units)
            {
                if (!unit.IsAlive ||
                    Game.ContentRepository.Feedback.Find(FeedbackSlot.Meter, match: unit.Character.Definition.Id)
                        is not { Inspection: true, Tooltip: true, Source: MeterSource.BuffLevel or MeterSource.BuffTurns, Key: { } key } rule ||
                    unit.TryGetBuff(key) is not { } buff || board.UnitHitArea(unit.Id) is not { } hit) continue;
                _inspector ??= ReadingInspectorView.Attach(board, () => _owner.IsAlive(board),
                    () => inspectionAvailable?.Invoke() != false);
                _bound.Add(hit);
                previous.Remove(hit);
                // Configure restores the ordinary tooltip on each commit. Give this hit area
                // a single reader while the public meter exists, including the usual vitals.
                hit.TooltipText = "";
                var frame = _owner.Session.Conditions.Capture(ReadingContext.Game);
                ReadingLine? Read()
                {
                    if (!ReferenceEquals(state, stateProvider()) ||
                        frame.InspectMeter(feedback, state, unit, buff) is not { } line) return null;
                    string vitals = BattleUnitView.Vitals(unit.Hp, unit.MaxHp, unit.Mp, unit.MaxMp, unit.Rage);
                    return line with { Runs = [.. line.Runs, new("\n" + vitals)] };
                }
                _inspector.BindControl(hit, new(new(rule.ModId, "buff", key), (state, unit, buff),
                    Game.Display.Name(buff.Definition), new(), Read), false);
            }
        }
        foreach (var hit in previous) _inspector?.Remove(hit);
        if (_bound.Count == 0)
        {
            _inspector?.Detach();
            _inspector = null;
        }
    }

    private Highlights ResolveHighlights(BattleState state, BattleInteractionState interaction)
    {
        var actingUnit = BattlePresenter.TryGetActingUnit(state);
        if (actingUnit is null) return Highlights.Empty;
        return interaction.Kind switch
        {
            BattleFlowStateKind.SelectingMove => new Highlights(
                move: reachablePositionsProvider().Keys.ToHashSet()),
            BattleFlowStateKind.SelectingSkillTarget when interaction.SelectedSkill is { } skill =>
                ResolveSkillHighlights(state, actingUnit, skill, interaction.HoveredPosition),
            BattleFlowStateKind.SelectingItemTarget when interaction.SelectedItem is { } item =>
                ResolveItemHighlights(state, actingUnit, item, interaction.HoveredPosition),
            _ => Highlights.Empty,
        };
    }

    private static Highlights ResolveSkillHighlights(
        BattleState state,
        BattleUnit unit,
        SkillInstance skill,
        GridPosition? hoveredPosition)
    {
        var castSize = BattleSkillTargeting.ResolveEffectiveCastSize(unit, skill);
        var impactSize = BattleSkillTargeting.ResolveEffectiveImpactSize(unit, skill);
        var targets = BattleSkillTargeting.Centers(state, unit, skill, unit.Position, castSize).ToHashSet();
        IEnumerable<GridPosition> Impact(GridPosition center) =>
            BattleSkillTargeting.Impact(state, skill, unit.Position, center, impactSize, unit.Facing);
        var possible = targets.SelectMany(Impact).ToHashSet();
        var actual = hoveredPosition is { } hovered && targets.Contains(hovered)
            ? Impact(hovered).ToHashSet() : new HashSet<GridPosition>();
        return new Highlights(skill: targets, possible: possible, actual: actual);
    }

    private static Highlights ResolveItemHighlights(BattleState state, BattleUnit unit, InventoryEntry item,
        GridPosition? hover)
    {
        var centers = BattleItemTargeting.Centers(state, unit, item.Definition).ToHashSet();
        var covered = item.Definition.Access?.Area != null && hover is { } center && centers.Contains(center)
            ? BattleItemTargeting.Plan(state, unit, item.Definition, center).Cells.ToHashSet() : null;
        return new Highlights(items: centers, actual: covered);
    }

    private static bool CanClick(GridPosition position, Highlights value) =>
        value.Move.Contains(position) || value.Skill.Contains(position) || value.Items.Contains(position);

    private static Color ResolveCellColor(BattleCellView cell, Highlights value)
    {
        if (value.Actual.Contains(cell.Position)) return ActualImpactColor;
        if (value.Skill.Contains(cell.Position)) return TargetColor;
        if (cell.IsActing) return ActingColor;
        if (value.Move.Contains(cell.Position)) return MoveColor;
        if (value.Items.Contains(cell.Position)) return TargetColor;
        if (cell.HasUnit) return cell.IsPlayerUnit ? PlayerColor : EnemyColor;
        return value.Possible.Contains(cell.Position) ? PossibleImpactColor : DefaultCellColor;
    }

    private static bool HasOverlay(BattleCellView cell, Highlights value) =>
        cell.HasUnit || cell.IsActing || value.Move.Contains(cell.Position) || value.Items.Contains(cell.Position) ||
        value.Skill.Contains(cell.Position) || value.Possible.Contains(cell.Position) || value.Actual.Contains(cell.Position);

    private sealed record Highlights(
        IReadOnlySet<GridPosition>? move = null,
        IReadOnlySet<GridPosition>? skill = null,
        IReadOnlySet<GridPosition>? possible = null,
        IReadOnlySet<GridPosition>? actual = null,
        IReadOnlySet<GridPosition>? items = null)
    {
        public static Highlights Empty { get; } = new();
        public IReadOnlySet<GridPosition> Move { get; } = move ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Skill { get; } = skill ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Possible { get; } = possible ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Actual { get; } = actual ?? new HashSet<GridPosition>();
        public IReadOnlySet<GridPosition> Items { get; } = items ?? new HashSet<GridPosition>();
    }
}
