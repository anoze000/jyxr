using Game.Core.Definitions;
using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static void ValidateMapExtensions(InMemoryContentRepository repository, IReadOnlyList<ContentOrigin> origins)
    {
        static string Escape(string key) => key.Replace("~", "~0").Replace("/", "~1");
        var writes = origins.Where(o => o.Kind is "map" or "worldTrigger" &&
            !o.Operation.StartsWith("move", StringComparison.Ordinal)).ToLookup(o => (o.Kind, o.Id));
        CallSite Site(string kind, string id, string path)
        {
            var owner = writes[(kind, id)].Last(o => path == o.Path || path.StartsWith(o.Path + "/", StringComparison.Ordinal));
            return new CallSite($"{owner.ModId}/{kind}/{id}{path}", owner.Description);
        }
        foreach (var trigger in repository.WorldTriggers)
        {
            if (trigger.When != null)
                ValidateExtensionCalls(trigger.When.Root, Site("worldTrigger", trigger.Id, "/when"), repository);
            ValidateExtensionCalls(trigger.Action.Root, Site("worldTrigger", trigger.Id, "/action"), repository);
        }
        foreach (var map in repository.Maps.Values)
        foreach (var location in map.Locations)
        foreach (var item in location.Events)
        {
            var path = $"/locations/@{Escape(location.Id)}/events/@{Escape(item.Id)}";
            if (item.When != null)
                ValidateExtensionCalls(item.When.Root, Site("map", map.Id, path + "/when"), repository);
            ValidateExtensionCalls(item.Action.Root, Site("map", map.Id, path + "/action"), repository);
            if (item.SharedCompletion is not { } key) continue;
            var owner = Site("map", map.Id, path + "/sharedCompletion");
            if (repository.ContextReaders?.Contains(owner.ScriptId.Split('/')[0]) != true ||
                item.RepeatMode != RepeatMode.Once || string.IsNullOrWhiteSpace(key) || key.Trim() != key)
                throw new ContentLoadException($"{owner}：共享键必须非空、使用 once 且所属包须必选 rules.context。");
        }
    }

    private static void ValidateContextCall(CallExpressionSyntax call, CallSite owner, InMemoryContentRepository repository)
    {
        if (call.Name is "skill_records" or "skill_record_bonus")
        {
            var items = call.Arguments;
            bool valid = call.Name == "skill_records"
                ? items.Count is 1 or 2 && items[0] is LiteralExpressionSyntax { Value.Text: "count" or "sum" or "ceil_mean" } &&
                  (items.Count == 1 || items[1] is LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Number } b &&
                      b.Value.Number is >= 0 and <= int.MaxValue && double.IsInteger(b.Value.Number))
                : items.Count == 1 && (items[0] is not LiteralExpressionSyntax id || !string.IsNullOrWhiteSpace(id.Value.Text));
            if (!valid || repository.SkillRecordReaders?.Contains(owner.ScriptId.Split('/')[0]) != true)
                throw new ContentLoadException($"{owner.ScriptId}「{owner.Id}」{call.Name} 需要必选 rules.skill_records 和有效查询参数。");
            return;
        }
        if (call.Name is "pulse_start" or "pulse_ready" or "pulse_take" or "pulse_clear" or "pulse_clear_all")
        {
            var package = owner.ScriptId.Split('/')[0];
            var count = call.Name switch
            {
                "pulse_clear_all" => (1,1), "pulse_clear" => (2,2), "pulse_ready" => (3,3),
                "pulse_take" => (4,4), _ => (3,4)
            };
            var fields = call.Arguments;
            var number = fields.Count > 1 ? fields[1] : null;
            int sign = 1;
            while (number is UnaryExpressionSyntax { Operator: UnaryOperator.Negate or UnaryOperator.Plus } unary)
            {
                if (unary.Operator == UnaryOperator.Negate) sign = -sign;
                number = unary.Operand;
            }
            if (repository.PulseOwners?.Contains(package) != true ||
                fields.Count < count.Item1 || fields.Count > count.Item2 ||
                fields[0] is not LiteralExpressionSyntax key || key.Value.Text != package ||
                number is LiteralExpressionSyntax id &&
                    (id.Value.Kind != ExpressionValueKind.Number || sign*id.Value.Number is < 0 or > 49 || !double.IsInteger(id.Value.Number)))
                throw new ContentLoadException($"{owner.ScriptId}「{owner.Id}」{call.Name} 需要必选 rules.pulse、固定本包键及合法编号 0～49。");
            return;
        }
        var (min, max) = call.Name switch
        {
            "roster_has" => (2, 3), "roster_count" => (1, 3),
            "related" => (3, 3), "party_relation" => (3, 5),
            "shared_completed" or "advance_to_slot" => (1, 1),
            "set_slot_deadline" => (2, 4),
            _ => (0, 0),
        };
        if (min == 0) return;
        var args = call.Arguments;
        ContentLoadException Error(string why) => new($"{owner.ScriptId}「{owner.Id}」{call.Name}：{why}。");
        if (repository.ContextReaders?.Contains(owner.ScriptId.Split('/')[0]) != true)
            throw Error("所属包须必选 rules.context");
        if (args.Count < min || args.Count > max) throw Error("参数数量不符");
        string? Text(int i, bool empty = false)
        {
            if (i >= args.Count || args[i] is not LiteralExpressionSyntax literal) return null;
            if (literal.Value.Text is not { } s || (!empty && s.Length == 0) || s.Trim() != s)
                throw Error($"参数 {i + 1} 需要有效文本键");
            return s;
        }
        var first = Text(0);
        switch (call.Name)
        {
            case "roster_has" or "roster_count":
                if (first is not (null or "active" or "members" or "followers" or "reserves" or "all" or "recall"))
                    throw Error($"未知人物范围 {first}");
                Text(1, call.Name == "roster_count");
                if (Text(2, true) is { Length: > 0 } && first is not (null or "recall"))
                    throw Error("仅 recall 能按暂离组过滤");
                break;
            case "party_relation" or "related":
                Text(1);
                Text(2);
                break;
            case "advance_to_slot":
                if (first != null && (first.Length != 1 || !"子丑寅卯辰巳午未申酉戌亥".Contains(first)))
                    throw Error("无效时辰");
                break;
            case "set_slot_deadline":
                if (args[1] is LiteralExpressionSyntax slots &&
                    (slots.Value.Kind != ExpressionValueKind.Number || slots.Value.Number is < 1 or > int.MaxValue ||
                     !double.IsInteger(slots.Value.Number)))
                    throw Error("期限必须为正整数");
                if (Text(2, true) is { Length: > 0 } story && !repository.StorySegments.ContainsKey(story))
                    throw Error($"未找到到期剧情 {story}");
                break;
        }
    }
}
