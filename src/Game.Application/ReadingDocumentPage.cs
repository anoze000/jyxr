using Game.Core.Definitions;

namespace Game.Application;

public interface IReadingDocumentHost
{
    ValueTask PresentDocumentAsync(ReadingDocumentPage page, CancellationToken token);
}

// One appearance of a document. Returned text is bound to a single public frame.
// A hidden or collapsed body has no text binding, including in the initial update.
public sealed record DocumentUpdate(string Id, bool Visible, IReadingText? Body, IReadingText? Label);

public sealed class ReadingDocumentPage
{
    private readonly GameSession _session;
    private readonly SessionExecutionService.PendingStoryRequest _request;
    private readonly IReadOnlyDictionary<string, ExpressionValue>? _inputs;
    private readonly ReadingConditionFrame _owner;
    private readonly HashSet<string> _revealed = new(StringComparer.Ordinal);
    private readonly HashSet<string> _expanded = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ReadingBinding[]> _dependencies = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (bool Visible, bool Expanded)> _shown = new(StringComparer.Ordinal);
    private sealed class PassageText(string content) : IReadingText
    {
        public ReadingLine Render(ReadingLayout layout, string locale = "", Func<int, bool>? hasGlyph = null) =>
            new(layout, [new(content)], locale);
    }

    private readonly Dictionary<string, string?> _passages = new(StringComparer.Ordinal);
    private ReadingConditionFrame? _last;
    private ReadingButtonPage? _actions;
    private bool _closed;
    public ReadingDocument Definition { get; }
    public ReadingContext Context { get; }
    public string? Exit { get; private set; }
    public bool IsCurrent => !_closed && _owner.IsCurrent && !_request.Token.IsCancellationRequested &&
        _request.Ticket.Result == null && ReferenceEquals(_session.Execution.Pending, _request.Ticket);
    public event Action? Changed;

    private ReadingDocumentPage(GameSession session, ReadingDocument definition, ReadingContext context,
        SessionExecutionService.PendingStoryRequest request, IReadOnlyDictionary<string, ExpressionValue>? inputs)
    {
        _session = session;
        _request = request;
        Context = context;
        Definition = definition;
        _inputs = inputs;
        _owner = Capture();
        _dependencies[""] = Dependencies(definition.Title);
        foreach (var block in definition.Blocks)
            if (block.Text != null) _dependencies[block.Id] = Dependencies(block.Text, block.Label);
    }

    public static async ValueTask<string?> OpenAsync(GameSession session, string key, ReadingContext context,
        IReadingDocumentHost host, IReadOnlyDictionary<string, ExpressionValue>? inputs = null,
        CancellationToken token = default)
    {
        var catalog = session.ContentRepository.ReadingDocuments;
        if (!session.Capabilities.Enabled.Contains(Mods.ModCapabilities.ReadingDocuments) ||
            !catalog.Supports(key, context) || context is not (ReadingContext.Game or ReadingContext.Title))
            throw new InvalidOperationException($"长文 {key} 不适用于 {context}。");
        using var request = session.Execution.BeginRequest("flow_document", token, title: context == ReadingContext.Title);
        if (context == ReadingContext.Game && (request.Ticket.ScriptId is not { } script ||
            !catalog.CanOpen(script.Split('/')[0], key)))
            throw new InvalidOperationException($"剧情未获准打开长文 {key}。");
        request.Ticket.Target = key;
        var page = new ReadingDocumentPage(session, catalog.Entries[key], context, request, inputs);
        try
        {
            await request.WaitAsync(host.PresentDocumentAsync(page, request.Token));
            if (!page._owner.IsCurrent || !request.IsCurrent) return null;
            var result = page.Exit ?? "closed";
            return request.Complete(result) ? result : null;
        }
        finally { page.Close(); }
    }

    public ReadingButtonPage AttachActions(IReadingButtonPrompts prompts)
    {
        if (!IsCurrent || _actions != null) throw new InvalidOperationException("长文按钮已安装或文卷已关闭。");
        var keys = Definition.Blocks.Select(b => b.Button).OfType<string>();
        _actions = new(_session, Context, keys, key => new(new(Definition.Key + "/" + key), _inputs), prompts)
        {
            Document = _request
        };
        _actions.Returned += Apply;
        return _actions;
    }

    private void Apply(string result)
    {
        if (!IsCurrent || result == "completed") return;
        if (result == "closed" || Definition.Exits.Contains(result))
        {
            Exit = result;
            Close();
        }
        else if (!_revealed.Add(result)) return;
        Changed?.Invoke();
    }

    public void Close()
    {
        if (_closed) return;
        _closed = true;
        if (_actions == null) return;
        _actions.Returned -= Apply;
        _actions.Dispose();
    }

    private ReadingConditionFrame Capture() => _session.Conditions.Capture(Context, _inputs);

    public IInspectableText? Inspect(string key) =>
        IsCurrent ? Capture().BindText(key) as IInspectableText : null;

    private bool Visible(DocumentBlock block, ReadingConditionFrame frame)
    {
        if (block.After != null && !_revealed.Contains(block.After)) return false;
        try { return block.Visible.Select(frame.Evaluate); }
        catch (Exception error) when (error is ExpressionException or InvalidOperationException)
        {
            _session.DiagnosticLogger.Warning($"{Definition.Key}/{block.Id}：{error.Message}");
            return false;
        }
    }

    public bool Toggle(string id)
    {
        if (!IsCurrent || _actions?.Busy == true ||
            Definition.Blocks.FirstOrDefault(b => b.Id == id) is not { Kind: DocumentKind.Note } note ||
            !Visible(note, Capture())) return false;
        if (!_expanded.Add(id)) _expanded.Remove(id);
        Changed?.Invoke();
        return true;
    }

    // Empty ID identifies the heading. Controls are mounted once; F64 owns their own refresh.
    public IReadOnlyList<DocumentUpdate> Refresh(bool force = false, string locale = "")
    {
        if (!IsCurrent) throw new OperationCanceledException("长文已失效。");
        var frame = Capture();
        var updates = new List<DocumentUpdate>();
        bool Dirty(string id) => force || _last == null || _dependencies[id].Any(f => !frame.SameValue(_last, f));
        if (Dirty("")) updates.Add(new("", true, frame.BindText(Definition.Title), null));
        foreach (var block in Definition.Blocks)
        {
            if (block.Reminder is { } key)
            {
                var text = Visible(block, frame) ? _session.Reminders.Passage(key, locale) : null;
                if (!force && _passages.TryGetValue(block.Id, out var old) && old == text) continue;
                _passages[block.Id] = text;
                updates.Add(new(block.Id, text != null, text == null ? null : new PassageText(text), null));
                continue;
            }
            if (block.Text == null) continue;
            bool visible = Visible(block, frame);
            bool expanded = visible && (block.Kind != DocumentKind.Note || _expanded.Contains(block.Id));
            if (_shown.TryGetValue(block.Id, out var previous) && previous == (visible, expanded) &&
                (!visible || !Dirty(block.Id))) continue;
            _shown[block.Id] = (visible, expanded);
            updates.Add(new(block.Id, visible, expanded ? frame.BindText(block.Text) : null,
                visible && block.Label != null ? frame.BindText(block.Label) : null));
        }
        _last = frame;
        return updates;
    }

    // Include transitive conditions, translated branches and term disclosure, not just direct values.
    private ReadingBinding[] Dependencies(params string?[] keys)
    {
        var repository = _session.ContentRepository;
        var fields = new HashSet<ReadingBinding>();
        var visited = new HashSet<string>(StringComparer.Ordinal);
        void Condition(string? key)
        {
            if (key == null || !visited.Add(key)) return;
            foreach (var field in repository.ReadingConditions.Entries[key].Bindings.Values)
                if (field.Source == ReadingSource.Condition) Condition(field.Key);
                else fields.Add(field);
        }
        void Walk(IReadOnlyList<ReadingPart> parts)
        {
            foreach (var part in parts)
            {
                if (part is ReadingBranch branch)
                {
                    Condition(branch.Condition);
                    Walk(branch.Then);
                    Walk(branch.Else);
                }
                if (part is ReadingLiteral { Term: { } term } &&
                    repository.ReadingTexts.Terms.TryGetValue(term, out var definition)) Condition(definition.Reveal);
            }
        }
        foreach (var key in keys.OfType<string>())
        {
            var template = repository.ReadingTexts.Entries[key];
            fields.UnionWith(template.Fields);
            Condition(template.Reveal);
            foreach (var line in template.Lines.Values) Walk(line);
        }
        return fields.ToArray();
    }
}
