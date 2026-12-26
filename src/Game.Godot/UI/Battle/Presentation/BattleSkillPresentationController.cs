using Game.Core.Battle;
using Game.Presentation.Battle;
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
    private readonly PresentationLane _lane = new();
    private readonly GameRoot.StateOwner _origin = GameRoot.CaptureOwner();
    private static PresentationTiming Timing => GameRoot.ContentRepository.Timing;
    internal bool Busy => _lane.Busy;

    internal bool Skip()
    {
        if (!_origin.IsAlive(_board) || !Timing.AllowBattleSkip || !_lane.Skip()) return false;
        ClearEffects();
        return true;
    }

    private void ClearEffects()
    {
        if (!GodotObject.IsInstanceValid(_board)) return;
        _board.ClearTransient();
        if (_origin.IsCurrent) GameRoot.Audio.StopBoundSounds(_board);
    }

    internal void Close()
    {
        _lane.Close();
        ClearEffects();
    }
    private const BattleMovementPresentationMode MovementMode = BattleMovementPresentationMode.Step;
    private readonly BattleBoardView _board = board;
    private readonly Func<BattleEventPresenter> _events = eventPresenter;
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
                presentation.EnqueueSkillName(_events().Deferred(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.SpeechRequested } cue:
                presentation.EnqueueImpact(_events().Deferred(cue));
                return true;
            case BattleFact { Kind: BattleFactKind.Damaged or BattleFactKind.BuffApplied or
                BattleFactKind.UnitRevived or BattleFactKind.BuffUnchanged or BattleFactKind.BuffResisted or BattleFactKind.BuffRemoved or BattleFactKind.BuffReduced or BattleFactKind.Healed or
                BattleFactKind.Lifesteal or BattleFactKind.MpDamaged or BattleFactKind.MpRecovered or BattleFactKind.ActionGaugeChanged or
                BattleFactKind.DamageRouted or BattleFactKind.DamageAbsorbed or BattleFactKind.ResourceSettled or
                BattleFactKind.SkillCooldownsReset or BattleFactKind.HpIntervened or BattleFactKind.FormNotified or
                BattleFactKind.Rested or BattleFactKind.ItemUsed or
                BattleFactKind.ActionSkipped or BattleFactKind.SkillLeveledUp or BattleFactKind.CharacterLeveledUp } fact:
                presentation.EnqueueImpactFloat(_events().Deferred(fact));
                return true;
            case BattleCue { Kind: BattleCueKind.FloatTextRequested } cue:
                presentation.EnqueueImpactFloat(_events().Deferred(cue));
                return true;
            default:
                return false;
        }
    }

    public Task PlayMoveAsync(BattleUnit unit, IReadOnlyList<GridPosition> path) =>
        _lane.Enqueue(new object(), run => _board.PlayUnitMoveAsync(unit.Id, path, MovementMode, run));

    public Task PlayMoveRollbackAsync(BattleUnit unit) =>
        _lane.Enqueue(new object(), async run =>
        {
            await _board.PlayUnitMoveAsync(unit.Id, [unit.Position], MovementMode, run);
            if (!run.Aborted && _origin.IsAlive(_board)) _board.ApplyUnitFacing(unit.Id, unit.Facing);
        });

    public Task RestAsync() => _lane.Enqueue(new object(), run => WaitAsync(Timing.RestMs, run));

    public Task PlaySkillAsync(BattleUnit unit, SkillInstance skill, BattleCommandResult<BattleActionResult> result) =>
        _lane.Enqueue(result, run => PlayOnceAsync(unit, skill, result, run));

    private async Task PlayOnceAsync(BattleUnit unit, SkillInstance skill,
        BattleCommandResult<BattleActionResult> result, PresentationRun run)
    {
        if (!_origin.IsAlive(_board)) throw new OperationCanceledException();
        var action = result.Value ?? throw new InvalidOperationException("Successful skill command has no action result.");
        _board.ApplyUnitFacing(unit.Id, unit.Facing);
        _active = new Presentation(
            this,
            unit.Id,
            Game.Display.Name(unit.Character),
            unit.Character.Gender,
            AssetResolver.LoadTexture(unit.Character.Portrait),
            action.SkillCast ?? BattleSkillCastInfo.Create(skill, skill),
            action.ImpactedPositions, unit.LifeGeneration, unit.Facing,
            result.Messages.OfType<BattleFact>().FirstOrDefault(f => f.Kind == BattleFactKind.SkillCast &&
                f.UnitId == unit.Id && (f.SkillCast?.ResolvedSkillId ?? f.Detail) ==
                    (action.SkillCast?.ResolvedSkillId ?? skill.Id)));
        try
        {
            _events().AppendMessages(result.Messages);
            await _active.RunAsync(run);
        }
        finally
        {
            if (run.Skipped && _origin.IsAlive(_board)) ClearEffects();
            _active.Close();
            _active = null;
        }
    }

    private async Task WaitAsync(int ms, PresentationRun run)
    {
        if (ms <= 0 || !run.Playing || !_origin.IsAlive(owner)) return;
        var timer = owner.GetTree().CreateTimer(ms / 1000d, processAlways: false);
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        void Finish() => done.TrySetResult();
        timer.Timeout += Finish;
        try { await run.WaitAsync(done.Task); }
        finally { if (GodotObject.IsInstanceValid(timer)) timer.Timeout -= Finish; }
    }

    private async Task ShowLegendOverlayAsync(string unitName, Texture2D? portrait, BattleSkillCastInfo skill, PresentationRun run)
    {
        if (legendOverlayScene.Instantiate() is not BattleLegendOverlay overlay)
            throw new InvalidOperationException("Battle legend overlay scene root must be BattleLegendOverlay.");
        overlayRoot.AddChild(overlay);
        try { await run.WaitAsync(overlay.PlayAsync(unitName, portrait, skill, Colors.Magenta)); }
        finally
        {
            if (GodotObject.IsInstanceValid(overlay) && !overlay.IsQueuedForDeletion()) overlay.QueueFree();
        }
    }

    private sealed class Presentation(
        BattleSkillPresentationController controller,
        string actingUnitId,
        string actingUnitName,
        CharacterGender gender,
        Texture2D? portrait,
        BattleSkillCastInfo skillCast,
        IReadOnlyList<GridPosition> impacts, long generation, BattleFacing facing, BattleFact? castMessage)
    {
        private readonly MediaOwner _owner = new(controller._board);
        private readonly IReadOnlyList<CastVisual> _effects = GameRoot.ContentRepository.Visuals.Resolve(skillCast);
        private readonly List<Action> _skillNameActions = [];
        public void Close() => _owner.Dispose();
        private void Show(VisualMoment moment) =>
            controller._board.PlayFrames(ActingUnitId, generation, facing, impacts, _effects, moment);
        private readonly List<Action> _impactActions = [];
        private readonly List<Action> _impactFloatActions = [];
        private readonly List<(string Unit, GridPosition Destination)> _relocations = [];
        public string ActingUnitId { get; } = actingUnitId;
        public BattleSkillCastInfo SkillCast { get; } = skillCast;
        public void EnqueueSkillName(Action action) => _skillNameActions.Add(action);
        public void EnqueueImpact(Action action) => _impactActions.Add(action);
        public void EnqueueImpactFloat(Action action) => _impactFloatActions.Add(action);
        public void EnqueueRelocation(string unit, GridPosition destination) => _relocations.Add((unit, destination));

        private SoundResult Sound(SoundEvent moment) => castMessage == null ? default :
            controller._events().PlaySound(castMessage, new(moment, Detail: SkillCast.ResolvedSkillId,
                Kind: SkillCast.ResolvedSkillKind));

        public async Task RunAsync(PresentationRun run)
        {
            bool Current() => !run.Aborted && _owner.IsCurrent;
            void Deliver(List<Action> actions)
            {
                if (run.Skipped) controller._events().WithoutEffects(() => Flush(actions));
                else Flush(actions);
            }
            if (SkillCast.IsLegend)
            {
                PlayLegendIntroSfx(gender, Sound(SoundEvent.Cast));
                if (!string.IsNullOrWhiteSpace(SkillCast.ScreenEffectAnimationId))
                    await controller.ShowLegendOverlayAsync(actingUnitName, portrait, SkillCast, run);
            }
            if (!Current()) return;
            if (!run.Skipped)
            {
                controller._board.PlayAttack(ActingUnitId);
                Show(VisualMoment.Cast);
            }
            await controller.WaitAsync(Timing.SkillNameMs, run);
            if (!Current()) return;
            Deliver(_skillNameActions);
            await controller.WaitAsync(Timing.ImpactMs - Timing.SkillNameMs, run);
            if (!Current()) return;
            var impactTask = Task.CompletedTask;
            if (!run.Skipped)
            {
                Show(VisualMoment.Impact);
                if (!Sound(SoundEvent.Impact).Sfx && !string.IsNullOrWhiteSpace(SkillCast.AudioId))
                    AudioManager.Instance.PlaySfx(SkillCast.AudioId);
                impactTask = controller._board.PlaySkillImpactAsync(impacts, SkillCast.ImpactAnimationId);
            }
            Deliver(_impactActions);
            await controller.WaitAsync(Timing.FeedbackMs, run);
            if (!Current()) return;
            Deliver(_impactFloatActions);
            await run.WaitAsync(impactTask);
            foreach (var (unit, destination) in _relocations)
            {
                if (!Current()) return;
                await controller._board.PlayUnitMoveAsync(unit, [destination], MovementMode, run);
            }
            if (Current() && !run.Skipped)
            {
                Show(VisualMoment.Finish);
                Sound(SoundEvent.Finish);
            }
        }

        private static void Flush(List<Action> actions)
        {
            foreach (var action in actions) action();
            actions.Clear();
        }

        private static void PlayLegendIntroSfx(CharacterGender value, SoundResult custom)
        {
            if (!custom.Voice) PlayRandomSfx(value == CharacterGender.Female
                ? GameRoot.Config.LegendFemaleVoiceSfxIds : GameRoot.Config.LegendMaleVoiceSfxIds);
            if (!custom.Sfx) PlayRandomSfx(GameRoot.Config.LegendEffectSfxIds);
        }

        private static void PlayRandomSfx(List<string> ids)
        {
            if (ids.Count > 0)
                AudioManager.Instance.PlaySfx(ids[Random.Shared.Next(ids.Count)]);
        }
    }
}
