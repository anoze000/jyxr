using System.Collections.Frozen;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Content.Loading;

// Compile only the winning segments. Bind explicit source tokens, never line numbers,
// evaluated strings, translated values, character names or presentation order.
internal static class StoryLanguageLoader
{
    public static void Bind(InMemoryContentRepository repository)
    {
        if (!repository.ConditionSources.Values.Any(s => s.StoryLanguages)) return;
        var packs = repository.LanguagePacks.Where(p => !p.IsTranslation)
            .ToDictionary(p => p.Provider, StringComparer.Ordinal);
        foreach (var entry in repository.StorySegments.Values)
        {
            string owner = entry.ScriptId.Split('/')[0];
            if (repository.ConditionSources.GetValueOrDefault(owner) is not { StoryLanguages: true } rights) continue;
            if (!packs.ContainsKey(owner) || repository.Languages == null)
                throw Error("未装入所属包的默认语言目录");
            var bindings = new Dictionary<string, StoryPhrase>(StringComparer.Ordinal);
            Walk(entry.Segment.Steps);
            if (bindings.Count > 0)
                repository.StorySegments[entry.Id] = entry with
                {
                    Language = new StoryLanguage(repository.Languages, bindings.ToFrozenDictionary(StringComparer.Ordinal))
                };

            ContentLoadException Error(string why) =>
                new($"{entry.ScriptId}.story 段「{entry.Id}」@loc：{why}。");

            void Read(string raw, bool speaker = false)
            {
                int start = speaker ? raw.IndexOf("@loc(", StringComparison.Ordinal) :
                    raw.StartsWith("@loc(", StringComparison.Ordinal) ? 0 : -1;
                if (start < 0) return;
                if (!raw.EndsWith(')')) throw Error($"引用必须占满显示位：{raw}");
                string token = raw[(start + 5)..^1];
                int colon = token.IndexOf(':');
                string target = colon < 0 ? owner : token[..colon];
                string key = token[(colon + 1)..];
                if (!rights.CanRead(owner, target)) throw Error($"{raw} 不属于本包或直接依赖");
                if (!packs.TryGetValue(target, out var pack) || pack.Exact(pack.DefaultLanguage, key) is not { } row)
                    throw Error($"{target}:{key} 缺少有效默认文案或键格式错误");
                bindings[raw[start..]] = new(target, key, row.Value);
            }

            void Protect(ExpressionSyntax expression, string position)
            {
                switch (expression)
                {
                    case LiteralExpressionSyntax { Value.Text: { } text } when text.StartsWith("@loc(", StringComparison.Ordinal):
                        throw Error($"{position} 不是可翻译的显示字面量：{text}");
                    case CallExpressionSyntax call:
                        foreach (var arg in call.Arguments) Protect(arg, position);
                        break;
                    case ListExpressionSyntax list:
                        foreach (var item in list.Items) Protect(item, position);
                        break;
                    case UnaryExpressionSyntax unary: Protect(unary.Operand, position); break;
                    case BinaryExpressionSyntax binary:
                        Protect(binary.Left, position);
                        Protect(binary.Right, position);
                        break;
                    case ConditionalExpressionSyntax conditional:
                        Protect(conditional.Condition, position);
                        Protect(conditional.WhenTrue, position);
                        Protect(conditional.WhenFalse, position);
                        break;
                }
            }

            void Command(CallExpressionSyntax call)
            {
                if (call.Name == "input_name" && call.Arguments.Count is < 1 or > 2)
                    throw Error("input_name 需要人物 ID 和可选初值");
                for (int i = 0; i < call.Arguments.Count; i++)
                {
                    var arg = call.Arguments[i];
                    string position = $"{call.Name} 参数 {i + 1}";
                    if (call.Name == "flow_choose" && i == 3 && arg is ListExpressionSyntax labels)
                    {
                        foreach (var label in labels.Items)
                            if (label is LiteralExpressionSyntax { Value.Text: { } text }) Read(text);
                            else Protect(label, position);
                    }
                    else if (StoryLanguage.IsTextArgument(call.Name, i) &&
                             arg is LiteralExpressionSyntax { Value.Text: { } value }) Read(value);
                    else Protect(arg, position);
                }
            }

            void Options(IReadOnlyList<ChoiceOption> options)
            {
                foreach (var option in options)
                {
                    Read(option.Text);
                    if (option.When != null) Protect(option.When.Root, "选项条件");
                    Walk(option.Steps);
                }
            }

            void Walk(IReadOnlyList<StoryStep> steps)
            {
                foreach (var step in steps)
                {
                    switch (step)
                    {
                        case DialogueStep line:
                            Read(line.Speaker, true);
                            Read(line.Text);
                            break;
                        case ChoiceStep choice:
                            Read(choice.Prompt.Speaker, true);
                            Read(choice.Prompt.Text);
                            foreach (var block in choice.Blocks)
                                if (block is ChoiceOptionsBlock direct) Options(direct.Options);
                                else if (block is ChoiceBranchBlock branch)
                                {
                                    foreach (var arm in branch.Cases)
                                    {
                                        Protect(arm.When.Root, "选项分支");
                                        Options(arm.Options);
                                    }
                                    if (branch.Fallback != null) Options(branch.Fallback);
                                }
                            break;
                        case CommandStep command: Command(command.Call.Root); break;
                        case SetVariableStep assignment: Protect(assignment.Value.Root, "赋值"); break;
                        case BattleStep battle:
                            if (battle.CountOverride != null) Protect(battle.CountOverride.Root, "场次");
                            if (battle.FirstEntry != null) Protect(battle.FirstEntry.Root, "战斗入口");
                            foreach (var outcome in battle.Outcomes.Values) Walk(outcome);
                            break;
                        case BranchStep branch:
                            foreach (var arm in branch.Cases)
                            {
                                Protect(arm.When.Root, "分支条件");
                                Walk(arm.Steps);
                            }
                            if (branch.Fallback != null) Walk(branch.Fallback);
                            break;
                    }
                }
            }
        }
    }
}
