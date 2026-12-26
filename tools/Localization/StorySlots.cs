using Game.Core.Story;
using Game.Expressions;

namespace Game.StoryDsl;

// Compiled only in the offline tool. Bind compiled steps back to the parser's
// own logical lines. Never infer a choice from '-' alone (battle outcomes).
internal sealed partial class StoryParser
{
    internal record Entry(string segment, string route, string field, string value, int line,
        int column, int length, string guard, string speaker = "");

    internal List<Entry> Extract()
    {
        StoryScript story = Parse();
        var rows = new List<Entry>();
        int cursor = 0;
        string section = "";
        StoryLine Read() => _lines[cursor++];

        void Add(StoryLine l, string route, string kind, string value, int offset = -1,
            int size = 0, string speaker = "")
        {
            string guard = offset < 0 ? l.Text : l.Text.Remove(offset, size).Insert(offset, "<slot>");
            rows.Add(new(section, route, kind, value, l.Number, l.Indent + 1 + Math.Max(0, offset),
                offset < 0 ? l.Text.Length : size, guard, speaker));
        }

        void Phrase(StoryLine l, string route, string kind, string speaker, string text)
        {
            int separator = FindDialogueSeparator(l.Text);
            if (separator < 0 || !l.Text.EndsWith(text, StringComparison.Ordinal) ||
                l.Text[..separator].Trim() != speaker) throw new InvalidDataException(route);
            if (speaker != "") Add(l, route, "speaker", speaker, 0, speaker.Length);
            Add(l, route, kind, text, l.Text.Length - text.Length, text.Length, speaker);
        }

        void Options(IReadOnlyList<ChoiceOption> choices, string path)
        {
            int i = 0;
            foreach (var opt in choices)
            {
                var route = $"{path}/option{++i}";
                StoryLine l = Read();
                int start = l.Text.Length - l.Text[1..].TrimStart().Length;
                int stop = FindConditionSuffix(l.Text[start..]);
                if (!l.IsOption || l.Text[start..(stop < 0 ? l.Text.Length : start + stop)].TrimEnd() != opt.Text ||
                    (opt.When != null) != (stop >= 0)) throw new InvalidDataException(route);
                Add(l, route, "option", opt.Text, start, opt.Text.Length);
                Steps(opt.Steps, route);
            }
        }

        void Steps(IReadOnlyList<StoryStep> steps, string path)
        {
            int i = 0;
            foreach (var step in steps)
            {
                string route = $"{path}/{++i}";
                int b = 0;
                switch (step)
                {
                    case DialogueStep d:
                        Phrase(Read(), route, "dialogue", d.Speaker, d.Text);
                        break;
                    case ChoiceStep choice:
                        Phrase(Read(), route, "prompt", choice.Prompt.Speaker, choice.Prompt.Text);
                        foreach (var block in choice.Blocks)
                        {
                            string group = $"{route}/block{++b}";
                            if (block is ChoiceOptionsBlock normal) Options(normal.Options, group);
                            else if (block is ChoiceBranchBlock branch)
                            {
                                int j = 0;
                                foreach (var item in branch.Cases)
                                {
                                    var p = $"{group}/if{++j}";
                                    Add(Read(), p, "condition", item.When.Source);
                                    Options(item.Options, p);
                                }
                                if (branch.Fallback != null)
                                {
                                    Add(Read(), group + "/else", "condition", "else");
                                    Options(branch.Fallback, group + "/else");
                                }
                            }
                            else throw new InvalidDataException(group);
                        }
                        break;
                    case BranchStep branch:
                        foreach (var item in branch.Cases)
                        {
                            var p = $"{route}/if{++b}";
                            Add(Read(), p, "condition", item.When.Source);
                            Steps(item.Steps, p);
                        }
                        if (branch.Fallback != null)
                        {
                            Add(Read(), route + "/else", "condition", "else");
                            Steps(branch.Fallback, route + "/else");
                        }
                        break;
                    case BattleStep battle:
                        var header = Read();
                        Add(header, route, "battle", battle.BattleId);
                        while (battle.IsEntry && cursor < _lines.Count && _lines[cursor].Indent > header.Indent)
                        {
                            var arg = Read();
                            Add(arg, $"{route}/arg{++b}", "battle.arg", arg.Text);
                        }
                        foreach (var result in battle.Outcomes)
                        {
                            var l = Read();
                            if (!l.IsOption || l.Text[1..].Trim() != result.Key.ToString().ToLowerInvariant())
                                throw new InvalidDataException(route);
                            string p = route + "/" + result.Key;
                            Add(l, p, "outcome", l.Text);
                            Steps(result.Value, p);
                        }
                        break;
                    case CommandStep c:
                        var line = Read();
                        var call = c.Call.Root;
                        if (line.Text != c.Call.Source) throw new InvalidDataException(route);
                        int count = rows.Count;
                        for (int k = 0; k < call.Arguments.Count; k++)
                        {
                            var arg = call.Arguments[k];
                            if (call.Name == "flow_choose" && k == 3 && arg is ListExpressionSyntax labels)
                            {
                                for (int n = 0; n < labels.Items.Count; n++)
                                    Literal(labels.Items[n], $"label.{n}");
                            }
                            else if (StoryLanguage.IsTextArgument(call.Name, k))
                                Literal(arg, k.ToString());
                        }
                        if (count == rows.Count) Add(line, route, "call." + call.Name, line.Text);

                        void Literal(ExpressionSyntax arg, string index)
                        {
                            if (arg is not LiteralExpressionSyntax { Value.Text: { } value } literal) return;
                            var span = literal.Span;
                            string raw = line.Text[span.Offset..span.EndOffset];
                            if (raw[0] is not ('\'' or '"') || raw[^1] != raw[0]) throw new InvalidDataException(raw);
                            Add(line, route, $"arg.{call.Name}.{index}", value, span.Offset + 1, span.Length - 2);
                        }
                        break;
                    default:
                        var rawLine = Read();
                        Add(rawLine, route, step.GetType().Name, rawLine.Text);
                        break;
                }
            }
        }

        foreach (var segment in story.Segments)
        {
            var head = Read();
            if (!head.IsHeader || head.Text[1..].Trim() != segment.Name) throw new InvalidDataException(segment.Name);
            section = segment.Name;
            Add(head, "/", "segment", section);
            Steps(segment.Steps, "");
        }
        if (cursor != _lines.Count) throw new InvalidDataException(_sourceName);
        return rows;
    }
}
