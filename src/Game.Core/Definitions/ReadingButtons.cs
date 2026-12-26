using System.Collections.Frozen;

namespace Game.Core.Definitions;

public enum ButtonHintTrigger { Hover, Click, Both }
public sealed record ButtonHint(string Text, ButtonHintTrigger Trigger, int DelayMs, bool Panel);

// Choices are typed at assembly time. Only the selected leaf is read at runtime.
public abstract record ButtonChoice<T>
{
    public sealed record Literal(T Value) : ButtonChoice<T>;
    public sealed record Branch(string Condition, ButtonChoice<T> Then, ButtonChoice<T> Else) : ButtonChoice<T>;

    public T Select(Func<string, bool> evaluate) => this switch
    {
        Literal item => item.Value,
        Branch branch => (evaluate(branch.Condition) ? branch.Then : branch.Else).Select(evaluate),
        _ => throw new InvalidOperationException()
    };
}

public abstract record ButtonStep
{
    public sealed record Branch(string Condition, ButtonSequence Then, ButtonSequence Else) : ButtonStep;
    public sealed record Ask(string Text, ButtonSequence Yes, ButtonSequence No, int TimeoutMs) : ButtonStep;
    public sealed record Show(string Text) : ButtonStep;
    public sealed record Call(string Flow, IReadOnlyDictionary<string, ButtonSequence> On) : ButtonStep;
    public sealed record Submit(string Command, IReadOnlyDictionary<string, ButtonSequence> On) : ButtonStep;
    public sealed record Return(string Result) : ButtonStep;
}

public sealed record ButtonSequence(IReadOnlyList<ButtonStep> Steps);
public sealed record ButtonFlow(string Key, IReadOnlySet<ReadingContext> Contexts, ButtonSequence Steps);
public sealed record ReadingButton(string Key, IReadOnlySet<ReadingContext> Contexts,
    ButtonChoice<bool> Visible, ButtonChoice<bool> Enabled, ButtonChoice<string> Label,
    ButtonChoice<ButtonHint?> Hint, ButtonSequence Action, bool Inspection = false);

public sealed class ReadingButtonCatalog(IEnumerable<ReadingButton> buttons, IEnumerable<ButtonFlow> flows)
{
    public static ReadingButtonCatalog Empty { get; } = new([], []);
    public IReadOnlyDictionary<string, ReadingButton> Entries { get; } =
        buttons.ToFrozenDictionary(b => b.Key, StringComparer.Ordinal);
    public IReadOnlyDictionary<string, ButtonFlow> Flows { get; } =
        flows.ToFrozenDictionary(f => f.Key, StringComparer.Ordinal);

    // Enumerate final results, including the branches of nested named flows.
    public IReadOnlySet<string> ResultsFor(string key, Func<string,bool> allowed)
    {
        var flows = new Dictionary<string,HashSet<string>>(StringComparer.Ordinal);
        return Results(Entries[key].Action);

        // F64 call returns can be consumed by the caller's on table.
        // A missing completed branch continues the outer sequence.
        HashSet<string> Results(ButtonSequence steps)
        {
            var codes = new HashSet<string>(StringComparer.Ordinal);
            bool next = true;
            foreach (var step in steps.Steps)
            {
                if (!next) throw new InvalidOperationException($"按钮 {key} 含不可达的动作。");
                switch (step)
                {
                    case ButtonStep.Return r: codes.Add(r.Result); next = false; break;
                    case ButtonStep.Branch b: Branch(b.Then,b.Else); break;
                    case ButtonStep.Ask a: Branch(a.Yes,a.No); break;
                    case ButtonStep.Call c:
                        if (!flows.TryGetValue(c.Flow,out var results))
                            flows[c.Flow] = results = Results(Flows[c.Flow].Steps);
                        Route(results,c.On);
                        break;
                    case ButtonStep.Submit s:
                        if (!allowed(s.Command))
                            throw new InvalidOperationException($"按钮 {key} 未获准提交 {s.Command}。");
                        Route(["completed"],s.On);
                        break;
                }
            }
            if (next) codes.Add("");
            return codes;

            void Branch(ButtonSequence a, ButtonSequence b)
            {
                var both = Results(a);
                both.UnionWith(Results(b));
                next = both.Remove("");
                codes.UnionWith(both);
            }

            void Route(IEnumerable<string> values, IReadOnlyDictionary<string,ButtonSequence> on)
            {
                next = false;
                var possible = values.Select(v => v == "" ? "completed" : v).ToHashSet(StringComparer.Ordinal);
                foreach (var (code,steps) in on)
                {
                    if (!possible.Remove(code)) throw new InvalidOperationException($"按钮 {key} 的返回分支 {code} 不可达。");
                    var branch = Results(steps);
                    next |= branch.Remove("");
                    codes.UnionWith(branch);
                }
                next |= possible.Remove("completed");
                codes.UnionWith(possible);
            }
        }
    }
}
