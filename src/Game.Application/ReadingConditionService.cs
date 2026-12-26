using Game.Core.Definitions;

namespace Game.Application;

/// <summary>Capture once per refresh; a new frame observes subsequent writes.</summary>
public sealed class ReadingConditionService
{
    private readonly GameSession _session;

    internal ReadingConditionService(GameSession session) => _session = session;

    public ReadingConditionFrame Capture(ReadingContext context,
        IReadOnlyDictionary<string, ExpressionValue>? inputs = null) => new(_session, context, inputs);

    // UI projections have no ambient access to game variables or other packages' windows.
    public ReadingConditionFrame CapturePublicPage(IReadOnlyDictionary<string, ExpressionValue> inputs) =>
        new(_session, ReadingContext.Game, inputs, publicPage: true);
}

internal sealed class StoryConditionQueries(GameSession session, StoryExecutionContext context)
{
    [ExpressionFunction("condition")]
    public bool Condition(string key) => session.Conditions.Capture(ReadingContext.Game, context.Variables).Evaluate(key);
}

public sealed partial class ReadingConditionFrame
{
    private readonly GameSession _session;
    private readonly long _generation;
    private readonly bool _publicPage;
    private readonly Game.Core.Model.GameProfile _profile;
    private readonly Dictionary<string, object?> _windows = new(StringComparer.Ordinal);
    private readonly Dictionary<(ReadingSource, string), ExpressionValue?> _values = [];
    private readonly Dictionary<string, bool> _results = new(StringComparer.Ordinal);
    private readonly ExpressionEvaluator _evaluator = new();

    public ReadingContext Context { get; }
    public bool IsCurrent => _generation == _session.Generation && !_session.IsRetired &&
        ReferenceEquals(_profile, _session.Profile) &&
        (Context != ReadingContext.Game || !_session.Execution.IsTerminal) &&
        _windows.All(w => ReferenceEquals(w.Value, _session.ModState.WindowIdentity(w.Key)));

    internal ReadingConditionFrame(GameSession session, ReadingContext context,
        IReadOnlyDictionary<string, ExpressionValue>? inputs, bool publicPage = false)
    {
        _session = session;
        _profile = session.Profile;
        _generation = session.Generation;
        Context = context;
        if (!IsCurrent) throw new InvalidOperationException($"条件上下文 {context} 已失效。");
        _publicPage = publicPage;
        if (publicPage)
        {
            _values.Add((ReadingSource.BuiltIn, "is_game"), ExpressionValue.FromBoolean(true));
            foreach (var pair in inputs!) _values.Add((ReadingSource.Input, pair.Key), pair.Value);
            return;
        }

        var builtIns = new GameExpressionVariableResolver(session, StoryExecutionContext.Empty);
        foreach (var row in session.ContentRepository.ReadingConditions.Entries.Values)
            if (row.Contexts.Contains(context)) CaptureFields(row.Bindings.Values);
        CaptureFields(session.ContentRepository.ReadingTexts.FieldsFor(context));

        void CaptureFields(IEnumerable<ReadingBinding> fields)
        {
            foreach (var field in fields)
            {
                if (field.Source == ReadingSource.Condition || _values.ContainsKey((field.Source, field.Key))) continue;
                _values.Add((field.Source, field.Key), CaptureValue(field));
            }
        }

        ExpressionValue? CaptureValue(ReadingBinding field)
        {
            var key = field.Key;
            switch (field.Source)
            {
                case ReadingSource.Relation:
                    var (source, kind, target) = field.Relation!.Value;
                    return ExpressionValue.FromBoolean(session.State.Party.Related(source, kind, target));
                case ReadingSource.Memory:
                    var (eventKey, actor, from) = field.Memory!.Value;
                    if (from != null)
                    {
                        var id = CaptureValue(new(from.Value, actor, ExpressionValueKind.Text));
                        if (id is not { Kind: ExpressionValueKind.Text } text) return null;
                        actor = text.Text!;
                    }
                    return ExpressionValue.FromBoolean(session.ModState.Remembers(eventKey, actor));
                case ReadingSource.Input:
                    return inputs != null && inputs.TryGetValue(key, out var input) ? input : null;
                case ReadingSource.ItemCount:
                    return ExpressionValue.FromNumber(new InventoryQueryFunctions(session).ItemCount(key));
                case ReadingSource.InTeam:
                    return ExpressionValue.FromBoolean(session.PartyService.ContainsActiveMemberId(key));
                case ReadingSource.Completed:
                    return ExpressionValue.FromBoolean(session.State.Story.IsStoryCompleted(key));
                case ReadingSource.Story:
                    return session.State.Story.TryGetVariable(key, out var story) ? story : null;
                case ReadingSource.Constant:
                    return session.ContentRepository.Constants[key].Value;
                case ReadingSource.State:
                    if (!session.Capabilities.States.TryGetValue(key, out var definition))
                        throw new InvalidOperationException($"当前组合缺少状态 {key}。");
                    if (Mods.ModStateDeclaration.Windows.Contains(definition.Scope))
                    {
                        var window = session.ModState.WindowIdentity(definition.Scope);
                        _windows[definition.Scope] = window;
                        if (window == null) return null;
                    }
                    return session.ModState.Read(key);
                case ReadingSource.BuiltIn:
                    return key switch
                    {
                        "is_title" => ExpressionValue.FromBoolean(context == ReadingContext.Title),
                        "is_game" => ExpressionValue.FromBoolean(context == ReadingContext.Game),
                        "is_history" => ExpressionValue.FromBoolean(context == ReadingContext.History),
                        "auto_save" => ExpressionValue.FromBoolean(session.Settings.AutoSave),
                        "typewriter" => ExpressionValue.FromBoolean(session.Settings.DialogueTypewriterEnabled),
                        _ => builtIns.TryResolve(key, out var value) ? value : null
                    };
                default: throw new InvalidOperationException($"未知条件来源 {field.Source}。");
            }
        }
    }

    internal bool SameValue(ReadingConditionFrame other, ReadingBinding field) =>
        _values[(field.Source, field.Key)].Equals(other._values[(field.Source, field.Key)]);

    public bool Evaluate(string key)
    {
        if (!IsCurrent) throw new InvalidOperationException($"条件 {key} 的 {Context} 上下文已失效。");
        if (!_session.ContentRepository.ReadingConditions.Entries.TryGetValue(key, out var row))
            throw new InvalidOperationException($"未声明条件 {key}。");
        if (!row.Contexts.Contains(Context))
            throw new InvalidOperationException($"条件 {key} 不适用于 {Context}。");
        if (_results.TryGetValue(key, out var cached)) return cached;
        var environment = new ExpressionEnvironment(new Resolver(this, row), ReadingConditionCatalog.Functions);
        return _results[key] = _evaluator.EvaluateBoolean(row.Expression, environment, key);
    }

    public bool TryEvaluate(string key, out bool result, out string? diagnostic)
    {
        try
        {
            result = Evaluate(key);
            diagnostic = null;
            return true;
        }
        catch (Exception e) when (e is ExpressionException or InvalidOperationException)
        {
            result = false;
            diagnostic = e.Message;
            return false;
        }
    }

    private ExpressionValue ReadValue(ReadingBinding field, string owner)
    {
        if (!_values.TryGetValue((field.Source, field.Key), out var actual))
            throw new InvalidOperationException($"{owner} 未公开 {field.Source}.{field.Key}。");
        if (field.Exists) return ExpressionValue.FromBoolean(actual.HasValue);
        if (actual is not { } found)
            throw new ExpressionEvaluationException($"{owner} 缺少 {field.Source} 值 {field.Key}，或作用域未开启。");
        if (found.Kind != field.Kind)
            throw new ExpressionEvaluationException($"{owner} 的 {field.Key} 需要 {field.Kind}，实际为 {found.Kind}。");
        return found;
    }

    private sealed class Resolver(ReadingConditionFrame frame, ReadingCondition row) : IExpressionVariableResolver
    {
        public bool TryResolve(string name, out ExpressionValue value)
        {
            var field = row.Bindings[name];
            if (field.Source == ReadingSource.Condition)
            {
                value = ExpressionValue.FromBoolean(frame.Evaluate(field.Key));
                return true;
            }
            value = frame.ReadValue(field, row.Key);
            return true;
        }
    }
}
