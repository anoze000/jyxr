using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static void ValidateFoundationCall(CallExpressionSyntax call, CallSite site, InMemoryContentRepository repository)
    {
        var (min, max) = call.Name switch
        {
            "has_mark" => (2, 3),
            "award_mark" or "activate_mark" => (4, 4),
            _ => (0, 0)
        };
        if (min == 0) return;
        ContentLoadException Error(string why) => new($"{site.ScriptId}「{site.Id}」{call.Name}：{why}。");
        if (repository.FoundationReaders?.Contains(site.ScriptId.Split('/')[0]) != true)
            throw Error("所属包须必选 rules.foundation");
        var args = call.Arguments;
        if (args.Count < min || args.Count > max) throw Error("参数数量不符");
        for (int i = 0; i < args.Count; i++)
        {
            var expected = i == 2 && call.Name != "award_mark" ? ExpressionValueKind.Boolean : ExpressionValueKind.Text;
            if (args[i] is LiteralExpressionSyntax literal && literal.Value.Kind != expected)
                throw Error($"参数 {i + 1} 应为 {expected}");
        }
        if (args[1] is LiteralExpressionSyntax mark &&
            (string.IsNullOrWhiteSpace(mark.Value.Text) || repository.FoundationMarks?.Contains(mark.Value.Text) != true))
            throw Error($"未声明标记 {mark.Value.Text}");
        if (call.Name == "award_mark" && args[2] is LiteralExpressionSyntax route &&
            route.Value.Text is not ("book" or "story")) throw Error("来源应为 book 或 story");
    }
}
