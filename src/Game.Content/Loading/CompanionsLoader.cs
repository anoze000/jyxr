using Game.Core.Definitions;
using Game.Expressions;
using static Game.Content.Loading.ProgressionLoader;

namespace Game.Content.Loading;

internal static class CompanionsLoader
{
    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repo)
    {
        repo.CompanionsReaders = inputs.Where(i => i.EnableCompanions).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        var owners = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        foreach (var row in Read<CompanionPlan>(input,"companions.json",input.EnableCompanions,"party.companions"))
        {
            ContentLoadException Error(string reason) => new($"{input.ModId}/companions.json/{row.Id}：{reason}。");
            if (!Key(row.Id) || !Key(row.Actor) || !repo.Characters.TryGetValue(row.Actor,out var actor) ||
                row.MinLevel < 1 || row.CastBase < 0 || row.InsightDivisor < 0 || row.SharePercent is < 0 or > 100 ||
                row.OnFailure is not ("retain" or "clear" or "assign") ||
                row.Requirements?.Any(x => !Enum.IsDefined(x.Key) || x.Value < 0) == true ||
                row.Masters != null && (row.Masters.Length == 0 || row.Masters.Distinct().Count() != row.Masters.Length ||
                    row.Masters.Any(x => !Key(x) || !repo.Characters.ContainsKey(x))) ||
                row.Skills == null || row.Skills.Distinct().Count() != row.Skills.Length ||
                row.Skills.Any(x => !Key(x) || !repo.ExternalSkills.ContainsKey(x)))
                throw Error("角色、门槛、授权技能或收益配置无效");
            if (owners.TryGetValue(row.Id,out var owner) ||
                actor.Companion != null && owners.TryGetValue(actor.Companion.Id,out owner))
                throw Error($"与 {owner} 的方案或角色冲突");
            owners.Add(row.Id,input.ModId);
            actor.BindCompanion(row);
        }
    }

    internal static void Check(CallExpressionSyntax call,string script,InMemoryContentRepository repo)
    {
        if (repo.CompanionsReaders?.Contains(script.Split('/')[0]) != true)
            throw new ContentLoadException($"{script}/{call.Name} 需要必选 party.companions。");
        var count = call.Name switch
        {
            "companion_bind" => 3, "companion_allow" => 3,
            "companion_has" or "companion_enabled" => 1, _ => 2
        };
        if (call.Arguments.Count != count) throw new ContentLoadException($"{script}/{call.Name} 参数数量无效。");
        for (int i = 0; i < count; i++)
        {
            if (call.Arguments[i] is not LiteralExpressionSyntax literal) continue;
            if (i == count - 1 && (call.Name is "companion_allow" or "companion_enable")) continue;
            if (literal.Value.Kind != ExpressionValueKind.Text ||
                !Key(literal.Value.Text) && !(call.Name == "companion_bind" && i == 1 && literal.Value.Text == "") ||
                i == 1 && (call.Name is "companion_allow" or "companion_allowed") &&
                    !repo.ExternalSkills.ContainsKey(literal.Value.Text!))
                throw new ContentLoadException($"{script}/{call.Name} 第 {i+1} 项无效。");
        }
    }
}
