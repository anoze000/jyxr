using System.Globalization;
using System.Text;

namespace Game.Application;

public sealed class StoryCommandLineService
{
    private readonly StoryCommandDispatcher _dispatcher;
    private readonly ExpressionParser _parser = new();

    public StoryCommandLineService(StoryCommandDispatcher dispatcher) =>
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));

    public StoryCommandInvocation Parse(string line)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);
        if (IsFullDslCall(line))
        {
            var call = _parser.ParseCall(line, "debug console");
            return new StoryCommandInvocation(call.Root.Name, call.Root.Arguments.Select(ReadLiteral).ToArray());
        }

        var tokens = Tokenize(line);
        if (tokens.Count == 0) throw new InvalidOperationException("请输入有效指令。");
        return new StoryCommandInvocation(tokens[0].Text, tokens.Skip(1).Select(ParseToken).ToArray());
    }

    public async ValueTask<StoryCommandInvocation> ExecuteAsync(string line, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(line);
        if (IsFullDslCall(line))
        {
            var call = _parser.ParseCall(line, "debug console");
            await _dispatcher.ExecuteCallAsync(call, cancellationToken);
            return new StoryCommandInvocation(call.Root.Name, []);
        }

        var invocation = Parse(line);
        await _dispatcher.ExecuteCommandAsync(invocation.Name, invocation.Arguments, cancellationToken);
        return invocation;
    }

    private static bool IsFullDslCall(string line)
    {
        var index = 0;
        while (index < line.Length && char.IsWhiteSpace(line[index])) index++;
        if (index >= line.Length || line[index] != '_' && (line[index] < 'a' || line[index] > 'z')) return false;
        index++;
        while (index < line.Length && (line[index] == '_' || line[index] is >= 'a' and <= 'z' || char.IsDigit(line[index]))) index++;
        while (index < line.Length && char.IsWhiteSpace(line[index])) index++;
        return index < line.Length && line[index] == '(';
    }

    private static IReadOnlyList<ConsoleToken> Tokenize(string line)
    {
        var tokens = new List<ConsoleToken>();
        var current = new StringBuilder();
        char quote = '\0';
        var wasQuoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var ch = line[index];
            if (ch == '[' && quote == '\0' && current.Length == 0 && !wasQuoted && tokens.Count > 0)
            {
                var start = index;
                index = FindListEnd(line, start);
                tokens.Add(new ConsoleToken(line[start..(index + 1)], false, IsList: true));
                continue;
            }
            if (ch is '\'' or '"')
            {
                if (quote == '\0') { quote = ch; wasQuoted = true; continue; }
                if (quote == ch) { quote = '\0'; continue; }
            }
            if (char.IsWhiteSpace(ch) && quote == '\0') { Flush(tokens, current, ref wasQuoted); continue; }
            current.Append(ch);
        }
        if (quote != '\0') throw new InvalidOperationException("命令行引号未闭合。");
        Flush(tokens, current, ref wasQuoted);
        return tokens;
    }

    private static void Flush(List<ConsoleToken> tokens, StringBuilder current, ref bool wasQuoted)
    {
        if (current.Length == 0 && !wasQuoted) return;
        tokens.Add(new ConsoleToken(current.ToString(), wasQuoted));
        current.Clear();
        wasQuoted = false;
    }

    // Keep the brackets and quotes intact; the same DSL parser handles both console forms.
    private static int FindListEnd(string line, int start)
    {
        char quote = '\0';
        for (var index = start + 1; index < line.Length; index++)
        {
            var ch = line[index];
            if (quote != '\0')
            {
                if (ch == '\\') index++;
                else if (ch == quote) quote = '\0';
                continue;
            }
            if (ch is '\'' or '"') quote = ch;
            if (ch == '[') throw new InvalidOperationException("控制台列表不能嵌套。");
            if (ch != ']') continue;
            if (index + 1 < line.Length && !char.IsWhiteSpace(line[index + 1]))
            {
                throw new InvalidOperationException("列表与后续参数之间需要空格。");
            }
            return index;
        }
        throw new InvalidOperationException("命令行列表未闭合。");
    }

    private static ExpressionValue ReadLiteral(ExpressionSyntax argument) =>
        argument switch
        {
            LiteralExpressionSyntax literal => literal.Value,
            UnaryExpressionSyntax { Operator: UnaryOperator.Negate or UnaryOperator.Plus,
                Operand: LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Number } number } unary =>
                ExpressionValue.FromNumber(unary.Operator == UnaryOperator.Negate ? -number.Value.Number : number.Value.Number),
            ListExpressionSyntax list when list.Items.All(item => item is not ListExpressionSyntax) =>
                ExpressionValue.FromList(list.Items.Select(ReadLiteral).ToArray()),
            _ => throw new InvalidOperationException("此处仅接受字面量和列表；表达式请使用完整 DSL 调用。"),
        };

    private ExpressionValue ParseToken(ConsoleToken token)
    {
        if (token.IsList) return ReadLiteral(_parser.ParseExpression(token.Text, "debug console").Root);
        if (token.WasQuoted) return ExpressionValue.FromString(token.Text);
        if (bool.TryParse(token.Text, out var boolean)) return ExpressionValue.FromBoolean(boolean);
        if (double.TryParse(token.Text, NumberStyles.Float | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var number)) return ExpressionValue.FromNumber(number);
        return ExpressionValue.FromString(token.Text);
    }

    private readonly record struct ConsoleToken(string Text, bool WasQuoted, bool IsList = false);
}

public sealed record StoryCommandInvocation(string Name, IReadOnlyList<ExpressionValue> Arguments);
