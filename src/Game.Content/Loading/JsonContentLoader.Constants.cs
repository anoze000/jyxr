using Game.Core.Definitions;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    // This walk never evaluates a condition, changes story state or consumes a random number.
    private readonly record struct CallSite(string ScriptId, string Id);

    private static void ValidateConstantReads(ExpressionSyntax expression, StorySegmentEntry entry,
        InMemoryContentRepository repository) =>
        ValidateExtensionCalls(expression, new CallSite(entry.ScriptId, entry.Id), repository);

    private static void ValidateExtensionCalls(ExpressionSyntax expression, CallSite entry,
        InMemoryContentRepository repository)
    {
        if (repository.ConstantReaders is null) return;
        switch (expression)
        {
            case CallExpressionSyntax call:
                if (call.Name is "encounter_pick" or "encounter_claim" or "encounter_result" or "encounter_count")
                    EncounterLoader.ValidateCall(repository, entry.ScriptId.Split('/')[0], call,
                        $"{entry.ScriptId}「{entry.Id}」{call.Name}");
                if (call.Name == "condition")
                    ReadingConditionLoader.ValidateStoryCall(repository, entry.ScriptId, entry.Id, call);
                if (call.Name is "npc_remembers" or "npc_remember" or "npc_forget")
                    ReadingConditionLoader.ValidateMemory(repository, entry.ScriptId.Split('/')[0], call,
                        $"{entry.ScriptId}「{entry.Id}」{call.Name}");
                ValidateConstantCall(call, entry, repository);
                ValidateTableCall(call, entry, repository);
                ValidateContextCall(call, entry, repository);
                ValidateFlowCall(call, entry, repository);
                ValidateFoundationCall(call, entry, repository);
                ValidateProgressionCall(call, entry, repository);
                foreach (var arg in call.Arguments) ValidateExtensionCalls(arg, entry, repository);
                break;
            case UnaryExpressionSyntax unary:
                ValidateExtensionCalls(unary.Operand, entry, repository);
                break;
            case BinaryExpressionSyntax binary:
                ValidateExtensionCalls(binary.Left, entry, repository);
                ValidateExtensionCalls(binary.Right, entry, repository);
                break;
            case ConditionalExpressionSyntax conditional:
                ValidateExtensionCalls(conditional.Condition, entry, repository);
                ValidateExtensionCalls(conditional.WhenTrue, entry, repository);
                ValidateExtensionCalls(conditional.WhenFalse, entry, repository);
                break;
            case ListExpressionSyntax list:
                foreach (var item in list.Items) ValidateExtensionCalls(item, entry, repository);
                break;
        }
    }

    private static void ValidateConstantCall(CallExpressionSyntax call, CallSite entry,
        InMemoryContentRepository repository)
    {
        ConstantKind? kind = call.Name switch
        {
            "constant_int" => ConstantKind.Integer,
            "constant_number" => ConstantKind.Number,
            "constant_bool" => ConstantKind.Boolean,
            "constant_text" => ConstantKind.Text,
            _ => null,
        };
        if (kind is null && call.Name is not ("has_constant" or "constant_is_null")) return;

        var location = $"{entry.ScriptId} 段「{entry.Id}」{call.Name}";
        var separator = entry.ScriptId.IndexOf('/');
        if (separator < 1 || !repository.ConstantReaders!.Contains(entry.ScriptId[..separator]))
            throw new ContentLoadException($"{location}：剧情所属包须必选 data.constants。");
        if (call.Arguments.Count < 1 || call.Arguments.Count > (kind.HasValue ? 2 : 1))
            throw new ContentLoadException($"{location}：参数数量不符。");
        if (call.Arguments.Count == 2 && call.Arguments[1] is LiteralExpressionSyntax fallback)
        {
            var valid = kind switch
            {
                ConstantKind.Boolean => fallback.Value.Kind == ExpressionValueKind.Boolean,
                ConstantKind.Text => fallback.Value.Kind == ExpressionValueKind.Text,
                ConstantKind.Number => fallback.Value.Kind == ExpressionValueKind.Number,
                _ => fallback.Value.Kind == ExpressionValueKind.Number &&
                    fallback.Value.AsNumber(location) is >= int.MinValue and <= int.MaxValue &&
                    double.IsInteger(fallback.Value.AsNumber(location)),
            };
            if (!valid) throw new ContentLoadException($"{location}：缺省值应为 {kind}。");
        }

        if (call.Arguments[0] is not LiteralExpressionSyntax key) return;
        if (key.Value.Kind != ExpressionValueKind.Text || string.IsNullOrWhiteSpace(key.Value.AsString(location)))
            throw new ContentLoadException($"{location}：常量键必须为非空文本。");
        var id = key.Value.AsString(location);
        if (kind.HasValue && repository.Constants.TryGetValue(id, out var found) && found.Kind != kind)
            throw new ContentLoadException($"{location}：常量「{id}」需要 {kind}，实际 {found.Kind}。来源：{found.Source}");
    }
}
