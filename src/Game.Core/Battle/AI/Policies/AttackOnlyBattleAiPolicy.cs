namespace Game.Core.Battle;

internal sealed class AttackOnlyBattleAiPolicy : IBattleAiPolicy
{
    public IEnumerable<BattleTurnCandidate> GenerateCandidates(
        BattleState state,
        BattleUnit unit,
        BattleTurnCandidateGenerator generator)
    {
        ArgumentNullException.ThrowIfNull(generator);

        var attackCandidates = generator.Generate(
            state,
            unit.Id,
            new BattleTurnCandidateGenerationOptions(
                AllowSkillCandidates: true,
                AllowRestCandidates: false,
                AllowMovement: true));
        var canAttack = false;
        foreach (var attack in attackCandidates)
        {
            canAttack = true;
            yield return attack;
        }

        if (canAttack) yield break;
        foreach (var rest in generator.Generate(
            state,
            unit.Id,
            new BattleTurnCandidateGenerationOptions(
                AllowSkillCandidates: false,
                AllowRestCandidates: true,
                AllowMovement: true)))
            yield return rest;
    }
}
