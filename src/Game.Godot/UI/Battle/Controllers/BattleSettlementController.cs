using Game.Application;
using Game.Application.Formatters;
using Game.Core.Battle;
using Game.Core.Model;
using Godot;
using GameRoot = Game.Godot.Game;

namespace Game.Godot.UI.Battle;

internal sealed class BattleSettlementController(
    BattleScreen owner,
    PackedScene settlementPanelScene,
    PanelHost panels,
    Action<string> appendLog)
{
    private readonly GameRoot.StateOwner _origin = GameRoot.CaptureOwner();
    private readonly TaskCompletionSource<bool> _completion =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _isEnding;

    public async Task<bool> AwaitAsync(CancellationToken cancellationToken)
    {
        using var registration = cancellationToken.CanBeCanceled
            ? cancellationToken.Register(() => CancelAndClose(cancellationToken))
            : default;
        return await _completion.Task;
    }

    public async Task CompleteAsync(bool isWin, BattleState? state, SpecialBattleRequest? request)
    {
        if (_completion.Task.IsCompleted || !_origin.IsAlive(owner))
        {
            Cancel();
            return;
        }
        if (_isEnding) return;
        _isEnding = true;
        try
        {
            var decision = state?.Decision;
            if (decision != null)
                isWin = decision.Outcome.Kind == BattleOutcomeKind.Winner &&
                    decision.Outcome.WinningTeam == state!.RuleSettings.PlayerTeam;
            var title = decision?.Outcome.Kind switch
            {
                BattleOutcomeKind.Draw => GameRoot.Display.Ui("battle.draw"),
                BattleOutcomeKind.Timeout => GameRoot.Display.Ui("battle.timeout"),
                _ => isWin ? GameRoot.Display.Ui("battle.win") : GameRoot.Display.Ui("battle.lose")
            };
            var reason = state == null ? null : ChallengeFormatter.EndReason(state, _origin.Session.Display);
            appendLog(reason == null ? title + "。" : $"{title}：{reason}。");

            OrdinaryBattleVictorySettlement? settlement = null;
            if (state is not null && request is not null)
            {
                var service = _origin.Session.BattleService;
                service.ApplyPlayerBattleCarryover(state);
                if (!_origin.IsAlive(owner)) { Cancel(); return; }
                service.RecordDefeatedEnemies(state);
                if (!_origin.IsAlive(owner)) { Cancel(); return; }
                if (isWin && state.RuleSettings.Instance?.Entry.Rewards == null)
                {
                    settlement = service.PreviewVictorySettlement(state, request);
                    service.ApplyOrdinaryVictorySettlement(state, settlement);
                }
            }

            if (!_origin.IsAlive(owner)) { Cancel(); return; }
            var statistics = state == null ? null : ChallengeFormatter.CurrentStatistics(state, _origin.Session.Display);
            IReadOnlyList<InfoRow> challenge = state == null ? [] : new ChallengeFormatter(_origin.Session).Settlement(state, isWin);
            await ShowPanelAsync(isWin, settlement, title, reason, statistics, challenge);
            if (!_origin.IsAlive(owner)) { Cancel(); return; }
            _completion.TrySetResult(isWin);
        }
        catch (OperationCanceledException)
        {
            Cancel();
        }
        catch (Exception exception)
        {
            _completion.TrySetException(exception);
        }
        finally
        {
            if (GodotObject.IsInstanceValid(owner)) owner.QueueFree();
        }
    }

    public void Cancel()
    {
        if (!_completion.Task.IsCompleted) _completion.TrySetCanceled();
    }

    private void CancelAndClose(CancellationToken cancellationToken)
    {
        if (_completion.TrySetCanceled(cancellationToken) && GodotObject.IsInstanceValid(owner)) owner.QueueFree();
    }

    private async Task ShowPanelAsync(bool isWin, OrdinaryBattleVictorySettlement? settlement, string title, string? reason,
        BattleStatistics? statistics, IReadOnlyList<InfoRow> challenge)
    {
        if (settlementPanelScene.Instantiate() is not BattleSettlementPanel panel)
            throw new InvalidOperationException("Battle settlement panel scene root must be BattleSettlementPanel.");
        panel.Configure(BattlePresenter.CreateSettlementView(isWin, settlement, title, reason), statistics, challenge);
        panels.Add(panel);
        await panel.AwaitConfirmationAsync();
    }
}
