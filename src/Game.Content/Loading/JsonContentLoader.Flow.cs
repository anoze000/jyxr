using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static void ValidateFlowCall(CallExpressionSyntax call, CallSite site, InMemoryContentRepository repository)
    {
        var (min, max) = call.Name switch
        {
            "task_stage" or "task_status" or "task_revision" => (1, 1),
            "task_ready" => (2, 2),
            "task_wait" => (3, 7),
            "flow_exchange" => (5, 10),
            "flow_choose" => (4, 6),
            "flow_document" => (2, 2),
            "flow_change" => (4, 6),
            "task_resume" or "task_cancel" => (3, 4),
            _ => (0, 0),
        };
        if (min == 0) return;
        ContentLoadException Error(string why) => new($"{site.ScriptId}「{site.Id}」{call.Name}：{why}。");
        var package = site.ScriptId.Split('/')[0];
        if (repository.FlowReaders == null || !repository.FlowReaders.TryGetValue(package, out var version))
            throw Error("所属包须必选 story.flow");
        var args = call.Arguments;
        if (args.Count < min || args.Count > max) throw Error("参数数量不符");
        string? Text(int i, bool allowEmpty = false)
        {
            if (i >= args.Count || args[i] is not LiteralExpressionSyntax literal) return null;
            if (literal.Value.Text is not { } value || value.Trim() != value || !allowEmpty && value.Length == 0)
                throw Error($"参数 {i + 1} 需要有效文本");
            return value;
        }
        int? Number(int i, bool signed = false)
        {
            if (i >= args.Count) return null;
            var expr = args[i];
            var sign = 1;
            while (expr is UnaryExpressionSyntax { Operator: UnaryOperator.Negate or UnaryOperator.Plus } unary)
            {
                if (unary.Operator == UnaryOperator.Negate) sign = -sign;
                expr = unary.Operand;
            }
            if (expr is not LiteralExpressionSyntax literal) return null;
            double number = sign * literal.Value.Number;
            if (literal.Value.Kind != ExpressionValueKind.Number || !double.IsInteger(number) ||
                number < (signed ? int.MinValue : 0) || number > int.MaxValue)
                throw Error($"参数 {i + 1} 需要{(signed ? "32 位整数" : "非负整数")}");
            return (int)number;
        }
        void Segment(int i, bool empty)
        {
            var id = Text(i, empty);
            if (id is { Length: > 0 } && !repository.StorySegments.ContainsKey(id))
                throw Error($"未找到剧情 {id}");
        }
        Text(0);
        if (call.Name == "flow_document")
        {
            if (Text(0) is not { } document || Text(1) is not { } result ||
                !repository.ReadingDocuments.CanOpen(package, document))
                throw Error("需要本包必选 ui.documents、可直接引用的 game 长文键和结果变量，均须使用文本字面量");
            try { ExpressionSymbol.Validate(result); }
            catch (ArgumentException e) { throw Error(e.Message); }
            return;
        }
        if (call.Name == "flow_change")
        {
            var resource = Text(0);
            var target = Text(1, true);
            if (resource is not ("silver" or "item")) throw Error("业务种类必须为 silver 或 item 字面量");
            if (resource == "silver" && target is { Length: > 0 }) throw Error("银两无需物品键");
            if (resource == "item" && target != null && !repository.TryGetItem(target, out _))
                throw Error($"未找到物品 {target}");
            Number(2, signed: true);
            Text(3);
            if (args.Count >= 5 && args[4] is LiteralExpressionSyntax { Value.Kind: not ExpressionValueKind.Boolean })
                throw Error("参数 5 需要布尔值");
            if (args.Count == 6)
            {
                if (version.Major != 1 || version.Minor < 1) throw Error("一次键需要所属包必选 story.flow 1.1");
                Text(5, true);
            }
            return;
        }
        if (call.Name == "flow_exchange")
        {
            Number(1);
            Text(2, true);
            if (Number(3) == 0) throw Error("请求数量必须大于零");
            Text(4);
            Text(5, true);
            Number(6);
            if (args.Count > 7 && repository.ConditionSources.GetValueOrDefault(package)?.StoryLanguages != true)
                throw Error("自定义交易提示需要 text.languages 1.1");
            for (int i = 7; i < args.Count; i++) Text(i, true);
            return;
        }
        if (call.Name == "flow_choose")
        {
            Text(1, true);
            Number(4);
            if (args.Count == 6)
            {
                if (version.Major != 1 || version.Minor < 3) throw Error("排序需要所属包必选 story.flow 1.3");
                if (args[5] is ListExpressionSyntax order &&
                    (args[2] is ListExpressionSyntax idsForOrder && idsForOrder.Items.Count != order.Items.Count ||
                     order.Items.OfType<LiteralExpressionSyntax>().Any(key => key.Value.Kind != ExpressionValueKind.Text)))
                    throw Error("排序列必须是等长的文本列表");
            }
            if (args[2] is ListExpressionSyntax keys && args[3] is ListExpressionSyntax labels)
            {
                if (keys.Items.Count != labels.Items.Count) throw Error("稳定键与菜单文字数量不符");
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (var key in keys.Items.OfType<LiteralExpressionSyntax>())
                    if (string.IsNullOrWhiteSpace(key.Value.Text) || !ids.Add(key.Value.Text))
                        throw Error("稳定键为空、重复或非文本");
            }
            return;
        }
        Text(1);
        if (call.Name == "task_wait")
        {
            Segment(2, false);
            var slots = Number(3);
            Segment(4, true);
            var timeout = args.Count < 5 ? "" : Text(4, true);
            if (slots.HasValue && timeout != null && (slots == 0) != (timeout.Length == 0))
                throw Error("正时辰数与超时剧情需要成对指定");
            Number(5);
            if (args.Count == 7)
            {
                if (version.Major != 1 || version.Minor < 2) throw Error("指定到期端点需要所属包必选 story.flow 1.2");
                if (args[6] is LiteralExpressionSyntax literal)
                {
                    if (literal.Value.Kind != ExpressionValueKind.Boolean) throw Error("参数 7 需要布尔值");
                    if (slots == 0 && !literal.Value.Boolean) throw Error("无期限任务不能指定延后到期");
                }
            }
        }
        else if (call.Name is "task_resume" or "task_cancel")
        {
            Text(2);
            Number(3);
        }
    }
}
