using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    public BattleCommandResult<BattleState> StartBattle(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        using var command = state.BeginCommand();
        if (state.CommandsClosed)
            return BattleCommandResult.Failed<BattleState>(BattleCommandFailureReason.BattleEnded, command.Complete());
        if (state.HasStarted)
            return BattleCommandResult.Succeeded(state, command.Complete());

        state.HasStarted = true;
        state.OpenField();
        state.ObserveSkillLevels();
        foreach (var unit in state.Units.Where(static unit => unit.IsAlive))
        {
            TriggerHooks(state, HookTiming.OnBattleStart, unit);
        }
        return BattleCommandResult.Succeeded(state, command.Commit(ObjectiveCheck.Start));
    }
}
