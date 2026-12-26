using Game.Core;
using Game.Core.Story;

namespace Game.Application;

internal sealed class SamplingCommands(GameSession session, StoryVariableMutationService variables)
{
    [StoryCommand("sample_pool")]
    public void Sample(string result, IReadOnlyList<string> keys, IReadOnlyList<int> weights,
        IReadOnlyList<bool> allowed, string fallback = "", bool distinct = true, int retries = 0, bool drawFixed = false)
    {
        variables.ValidateTextResult(result);
        if (keys.Count != weights.Count || keys.Count != allowed.Count)
            throw new InvalidOperationException("候选、权重与资格须一一对应。");
        var pool = keys.Select((key, i) => new PoolEntry(key, weights[i], allowed[i])).ToArray();
        var choice = session.Sampling.Pick(session.RandomService, pool, fallback, distinct, retries, drawFixed);
        variables.Assign(result, ExpressionValue.FromString(choice));
    }
}
