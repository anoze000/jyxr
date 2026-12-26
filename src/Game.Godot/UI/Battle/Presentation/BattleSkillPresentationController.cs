using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Godot.Resources;
using Game.Godot.Audio;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSkillPresentationController(
    BattleScreen owner,
    BattleBoardView board,
    Control overlayRoot,
    PackedScene legendOverlayScene,
    Func<BattleEventPresenter> eventPresenter)
{
    private const double SkillNameDelay = 0.1d;
    private const double SkillImpactDelay = 0.8d;
    private const double ImpactFloatDelay = 0.1d;
    private const BattleMovementPresentationMode MovementMode = BattleMovementPresentationMode.Step;
    private readonly BattleBoardView _board = board;
    private Presentation? _active;

    public bool IsResolving => _active is not null;

    public bool Schedule(BattleMessage message)
    {
        if (_active is not { } presentation) return false;
        switch (message)
        {
            case BattleFact { Kind: BattleFactKind.Moved, EffectDestination: { } destination } move:
                presentation.EnqueueRelocation(move.UnitId, destination);
                return true;
            case BattleFact { Kind: BattleFactKind.SkillCast } fact when
                fact.UnitId == presentation.ActingUnitId &&
                string.Equals(fact.SkillCast?.ResolvedSkillId ?? fact.Detail,
                    presentation.SkillCast.ResolvedSkillId, StringComparison.Ordinal):
                presentation.EnqueueSkillName(() => eventPresenter().PresentImmediate(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.SpeechRequested } cue:
                presentation.EnqueueImpact(() => eventPresenter().PresentImmediate(cue));
                return true;
            case BattleFact { Kind: BattleFactKind.Damaged or BattleFactKind.BuffApplied or
                BattleFactKind.BuffResisted or BattleFactKind.BuffRemoved or BattleFactKind.BuffReduced or BattleFactKind.Healed or
                BattleFactKind.Lifesteal or BattleFactKind.MpDamaged or BattleFactKind.MpRecovered or BattleFactKind.ActionGaugeChanged or
                BattleFactKind.SkillCooldownsReset or
                BattleFactKind.Rested or BattleFactKind.ItemUsed or
                BattleFactKind.ActionSkipped or BattleFactKind.SkillLeveledUp or BattleFactKind.CharacterLeveledUp } fact:
                presentation.EnqueueImpactFloat(() => eventPresenter().PresentImmediate(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.FloatTextRequested } cue:
                presentation.EnqueueImpactFloat(() => eventPresenter().PresentImmediate(cue));
                return true;
            default:
                return false;
        }
    }

    public async Task PlayMoveAsync(BattleUnit unit, IReadOnlyList<GridPosition> path)
    {
        await _board.PlayUnitMoveAsync(unit.Id, path, MovementMode);
    }

	public async Task PlayMoveRollbackAsync(BattleUnit unit)
	{
		await _board.PlayUnitMoveAsync(unit.Id, [unit.Position], MovementMode);
		_board.ApplyUnitFacing(unit.Id, unit.Facing);
	}

    public async Task PlaySkillAsync(
        BattleUnit unit,
        SkillInstance skill,
        BattleCommandResult<BattleActionResult> result)
    {
        var action = result.Value ?? throw new InvalidOperationException("Successful skill command has no action result.");
        _board.ApplyUnitFacing(unit.Id, unit.Facing);
        _active = new Presentation(
            this,
            unit.Id,
            unit.Character.Name,
            unit.Character.Gender,
            AssetResolver.LoadTexture(unit.Character.Portrait),
            action.SkillCast ?? BattleSkillCastInfo.Create(skill, skill),
            action.ImpactedPositions);
        try
        {
            eventPresenter().AppendMessages(result.Messages);
            await _active.RunAsync();
        }
        finally
        {
            _active = null;
        }
    }

    private async Task WaitAsync(double seconds)
    {
        if (seconds > 0d)
            await owner.ToSignal(owner.GetTree().CreateTimer(seconds), SceneTreeTimer.SignalName.Timeout);
    }

    private async Task ShowLegendOverlayAsync(string unitName, Texture2D? portrait, BattleSkillCastInfo skill)
    {
        if (legendOverlayScene.Instantiate() is not BattleLegendOverlay overlay)
            throw new InvalidOperationException("Battle legend overlay scene root must be BattleLegendOverlay.");
        overlayRoot.AddChild(overlay);
        await overlay.PlayAsync(unitName, portrait, skill, Colors.Magenta);
    }

    private sealed class Presentation(
        BattleSkillPresentationController controller,
        string actingUnitId,
        string actingUnitName,
        CharacterGender gender,
        Texture2D? portrait,
        BattleSkillCastInfo skillCast,
        IReadOnlyList<GridPosition> impacts)
    {
        private readonly List<Action> _skillNameActions = [];
        private readonly List<Action> _impactActions = [];
        private readonly List<Action> _impactFloatActions = [];
        private readonly List<(string Unit, GridPosition Destination)> _relocations = [];
        public string ActingUnitId { get; } = actingUnitId;
        public BattleSkillCastInfo SkillCast { get; } = skillCast;
        public void EnqueueSkillName(Action action) => _skillNameActions.Add(action);
        public void EnqueueImpact(Action action) => _impactActions.Add(action);
        public void EnqueueImpactFloat(Action action) => _impactFloatActions.Add(action);
        public void EnqueueRelocation(string unit, GridPosition destination) => _relocations.Add((unit, destination));

        public async Task RunAsync()
        {
            if (SkillCast.IsLegend)
            {
                PlayLegendIntroSfx(gender);
                if (!string.IsNullOrWhiteSpace(SkillCast.ScreenEffectAnimationId))
                    await controller.ShowLegendOverlayAsync(actingUnitName, portrait, SkillCast);
            }
            controller._board.PlayAttack(ActingUnitId);
            await controller.WaitAsync(SkillNameDelay);
            Flush(_skillNameActions);
            await controller.WaitAsync(SkillImpactDelay - SkillNameDelay);
            if (!string.IsNullOrWhiteSpace(SkillCast.AudioId)) AudioManager.Instance.PlaySfx(SkillCast.AudioId);
            var impactTask = controller._board.PlaySkillImpactAsync(impacts, SkillCast.ImpactAnimationId);
            Flush(_impactActions);
            await controller.WaitAsync(ImpactFloatDelay);
            Flush(_impactFloatActions);
            await impactTask;
            foreach (var (unit, destination) in _relocations)
                await controller._board.PlayUnitMoveAsync(unit, [destination], MovementMode);
        }

        private static void Flush(List<Action> actions)
        {
            foreach (var action in actions) action();
            actions.Clear();
        }

        private static void PlayLegendIntroSfx(CharacterGender value)
        {
            PlayRandomSfx(value == CharacterGender.Female
                ? GameRoot.Config.LegendFemaleVoiceSfxIds : GameRoot.Config.LegendMaleVoiceSfxIds);
            PlayRandomSfx(GameRoot.Config.LegendEffectSfxIds);
        }

        private static void PlayRandomSfx(IReadOnlyList<string> ids)
        {
            if (ids.Count > 0)
                AudioManager.Instance.PlaySfx(ids[Random.Shared.Next(ids.Count)]);
        }
    }
}
