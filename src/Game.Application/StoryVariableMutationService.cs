namespace Game.Application;

internal sealed class StoryVariableMutationService
{
    private readonly GameSession _session;
    private readonly HashSet<string> _contextVariableNames;

    public StoryVariableMutationService(GameSession session, StoryExecutionContext context)
    {
        _session = session ?? throw new ArgumentNullException(nameof(session));
        ArgumentNullException.ThrowIfNull(context);
        _contextVariableNames = context.Variables.Keys.ToHashSet(StringComparer.Ordinal);
    }

    public void Assign(string name, ExpressionValue value)
    {
        EnsureWritable(name);
        _session.State.Story.SetVariable(name, value);
        _session.Events.Publish(new StoryStateChangedEvent());
    }

    public bool Delete(string name, string operationName)
    {
        EnsureWritable(name);
        if (!_session.State.Story.RemoveVariable(name))
        {
            _session.DiagnosticLogger.Warning(
                $"Operation '{operationName}' ignored missing story variable '{name}'.");
            return false;
        }

        _session.Events.Publish(new StoryStateChangedEvent());
        return true;
    }

    public void ValidateTextResult(string name)
    {
        EnsureWritable(name);
        if (_session.State.Story.TryGetVariable(name, out var value) && value.Kind != ExpressionValueKind.Text)
            throw new InvalidOperationException($"剧情结果变量「{name}」必须为文本。");
    }

    // Validate the whole receipt before changing the first field, then notify once.
    public void ValidateReceipt(IReadOnlyDictionary<string, ExpressionValue> fields)
    {
        foreach (var (name, value) in fields)
        {
            EnsureWritable(name);
            if (_session.State.Story.TryGetVariable(name, out var previous) && previous.Kind != value.Kind)
                throw new InvalidOperationException($"剧情结果变量「{name}」必须为 {value.Kind}。");
        }
    }

    public void PublishReceipt(IReadOnlyDictionary<string, ExpressionValue> fields)
    {
        ValidateReceipt(fields);
        foreach (var (name, value) in fields) _session.State.Story.SetVariable(name, value);
        _session.Events.Publish(new StoryStateChangedEvent());
    }

    private void EnsureWritable(string name)
    {
        ExpressionSymbol.Validate(name);
        if (GameExpressionSymbols.BuiltInVariables.Contains(name) || _contextVariableNames.Contains(name))
        {
            throw new InvalidOperationException($"'{name}' is a read-only expression variable.");
        }
    }
}
