namespace Game.Core.Battle;

public interface IBattleAiPolicy
{
    IEnumerable<BattleTurnCandidate> GenerateCandidates(
        BattleState state,
        BattleUnit unit,
        BattleTurnCandidateGenerator generator);
}
