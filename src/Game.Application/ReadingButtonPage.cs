using Game.Core.Definitions;

namespace Game.Application;

// One immutable quote per refresh. Revision covers the target instance and any
// business parameters not represented directly by Price or Parameters.
public sealed record ButtonOffer(string Target, long Revision = 0, long Price = 0, string Parameters = "");
public sealed record ButtonInputs(ButtonOffer Offer, IReadOnlyDictionary<string, ExpressionValue>? Values = null);
public enum ButtonAnswer { Yes, No, Cancel }
public enum ButtonStatus { Completed, Failed, Cancelled, Timeout, Stale, Busy, Disabled, Left }
public sealed record ButtonOutcome(ButtonStatus Status, string? Result = null, string? Diagnostic = null);
public sealed record ButtonReceipt(string Result, bool Leave = false, bool Accepted = true);

public interface IReadingButtonPrompts
{
    ValueTask<ButtonAnswer> AskAsync(IReadingText text, CancellationToken token);
    ValueTask ShowAsync(IReadingText text, CancellationToken token);
}

// Page code, not JSON, grants a particular button permission to use a particular operation.
// A commit is synchronous on the session thread. It owns business validation and writes.
public sealed record ButtonCommand(string Button, string Command, ReadingContext Context,
    Func<ButtonOffer, ButtonReceipt> Commit);

public sealed class ReadingButtonState
{
    public string Key { get; }
    public bool Visible { get; internal init; }
    public bool Enabled { get; internal init; }
    public IReadingText? Label { get; internal init; }
    public ButtonHint? Hint { get; internal init; }
    public IReadingText? Help { get; internal init; }
    public string? Diagnostic { get; internal init; }
    internal long Version { get; init; }
    internal long DisplayRevision { get; init; }
    internal IReadOnlyList<(string Key, bool Value)> Route { get; init; } = [];
    internal ReadingButtonPage? Page { get; init; }
    internal ReadingConditionFrame? Frame { get; init; }
    public ButtonOffer? Offer { get; internal init; }
    internal ReadingButtonState(string key) => Key = key;
}

/// <summary>One owner per appearance of a page. Closing or navigating disposes the owner.</summary>
public sealed class ReadingButtonPage : IDisposable
{
    private readonly GameSession _session;
    private readonly ReadingContext _context;
    private readonly Func<string, ButtonInputs> _read;
    private readonly IReadingButtonPrompts _prompts;
    private readonly Dictionary<string, ReadingButton> _buttons;
    private readonly Dictionary<(string Button, string Command), ButtonCommand> _commands;
    private readonly CancellationTokenSource _closed = new();
    private readonly ReadingConditionFrame _owner;
    private ReadingButtonState? _down;
    private bool _disposed;
    private long _version;
    internal SessionExecutionService.PendingStoryRequest? Document { get; init; }
    internal event Action<string>? Returned;
    private bool AnotherRequest => !ReferenceEquals(_session.Execution.Pending, Document?.Ticket);
    public event Action? Changed;
    public bool Busy { get; private set; }
    public bool IsCurrent => !_disposed && _owner.IsCurrent &&
        (Document == null || !AnotherRequest && Document.Ticket.Result == null && !Document.Token.IsCancellationRequested) &&
        (_context == ReadingContext.Title ? _session.Execution.AllowsTitle : !_session.Execution.IsTerminal);
    private ReadingButtonCatalog Catalog => _session.ContentRepository.ReadingButtons;

    public ReadingButtonPage(GameSession session, ReadingContext context, IEnumerable<string> keys,
        Func<string, ButtonInputs> read, IReadingButtonPrompts prompts, IEnumerable<ButtonCommand>? commands = null)
    {
        if (context is not (ReadingContext.Game or ReadingContext.Title))
            throw new InvalidOperationException("回看不能提交按钮。");
        _session = session;
        _context = context;
        _read = read;
        _prompts = prompts;
        _owner = session.Conditions.Capture(context);
        _buttons = keys.ToDictionary(key => key, key =>
            Catalog.Entries.TryGetValue(key, out var b) && b.Contexts.Contains(context)
                ? b : throw new InvalidOperationException($"按钮 {key} 不适用于 {context}。"), StringComparer.Ordinal);
        _commands = (commands ?? []).Where(c => c.Context == context)
            .ToDictionary(c => (c.Button, c.Command));
        foreach (var button in _buttons.Values) CheckAccess(button.Key, button.Action, []);
    }

    private void CheckAccess(string key, ButtonSequence seq, HashSet<string> seen)
    {
        void Check(ButtonSequence sequence) => CheckAccess(key, sequence, seen);
        foreach (var step in seq.Steps)
        {
            switch (step)
            {
                case ButtonStep.Ask a: Check(a.Yes); Check(a.No); break;
                case ButtonStep.Branch b: Check(b.Then); Check(b.Else); break;
                case ButtonStep.Call c:
                    if (seen.Add(c.Flow)) Check(Catalog.Flows[c.Flow].Steps);
                    foreach (var next in c.On.Values) Check(next);
                    break;
                case ButtonStep.Submit s:
                    if (!_commands.ContainsKey((key, s.Command)))
                        throw new InvalidOperationException($"{_context} 按钮 {key} 未获准提交 {s.Command}。");
                    foreach (var next in s.On.Values) Check(next);
                    break;
            }
        }
    }

    public ReadingButtonState Refresh(string key)
    {
        var state = Read(key);
        if (_down?.Key == key && !Matches(_down, state)) _down = null;
        return state;
    }

    // Only trace the route to the first interaction. In particular, do not read
    // any of the answers or execute a command while painting the page.
    private IReadOnlyList<(string Key, bool Value)> FirstRoute(ReadingButton button, ReadingConditionFrame frame)
    {
        var route = new List<(string, bool)>();
        var sequence = button.Action;
        while (true)
        {
            switch (sequence.Steps[0])
            {
                case ButtonStep.Branch branch:
                    bool taken = frame.Evaluate(branch.Condition);
                    route.Add((branch.Condition, taken));
                    sequence = taken ? branch.Then : branch.Else;
                    break;
                case ButtonStep.Call call:
                    sequence = Catalog.Flows[call.Flow].Steps;
                    break;
                default: return route;
            }
        }
    }

    public bool SupportsInspection(string key) =>
        _buttons.TryGetValue(key, out var button) && button.Inspection;

    // A live explanation has no effect on the press/release transaction.
    public IReadingText? InspectHelp(string key, string target)
    {
        if (Busy || !SupportsInspection(key)) return null;
        var current = Read(key);
        return current.Visible && current.Offer?.Target == target ? current.Help : null;
    }

    private ReadingButtonState Read(string key)
    {
        if (!IsCurrent || !_buttons.TryGetValue(key, out var button)) return new(key);
        try
        {
            var input = _read(key);
            var frame = _session.Conditions.Capture(_context, input.Values);
            if (!IsCurrent || !button.Visible.Select(frame.Evaluate)) return new(key);
            var label = frame.BindText(button.Label.Select(frame.Evaluate));
            var hint = button.Hint.Select(frame.Evaluate);
            bool enabled = button.Enabled.Select(frame.Evaluate) && !string.IsNullOrWhiteSpace(input.Offer.Target);
            return new(key)
            {
                Page = this, Version = _version, DisplayRevision = _session.DisplayRevision,
                Frame = frame, Offer = input.Offer, Visible = true,
                Enabled = enabled, Route = enabled ? FirstRoute(button, frame) : [],
                Label = label, Hint = hint, Help = hint == null ? null : frame.BindText(hint.Text)
            };
        }
        catch (Exception e) when (e is ExpressionException or InvalidOperationException or KeyNotFoundException)
        {
            return new(key) { Diagnostic = $"{key}：{e.Message}" };
        }
    }

    private bool Matches(ReadingButtonState before, ReadingButtonState now) =>
        before.DisplayRevision == now.DisplayRevision &&
        before.Key == now.Key && before.Enabled && now.Enabled && before.Offer == now.Offer &&
        before.Frame is { IsCurrent: true } && now.Frame is { IsCurrent: true } &&
        ReferenceEquals(before.Page, this) && before.Route.SequenceEqual(now.Route) && IsCurrent;

    public bool Press(ReadingButtonState shown)
    {
        if (shown.Version != _version || Busy || _down != null || !IsCurrent || !shown.Enabled || AnotherRequest ||
            !ReferenceEquals(shown.Page, this)) return false;
        var fresh = Read(shown.Key);
        if (!Matches(shown, fresh)) { Changed?.Invoke(); return false; }
        _down = shown;
        return true;
    }

    public void CancelPress(string key)
    {
        if (_down?.Key == key) _down = null;
    }

    public async ValueTask<ButtonOutcome> ReleaseAsync(string key, CancellationToken token = default)
    {
        if (Busy || AnotherRequest)
        {
            CancelPress(key);
            return new(ButtonStatus.Busy);
        }
        if (_down is not { } down || key != down.Key) return new(ButtonStatus.Disabled);
        _down = null;
        if (!Matches(down, Read(key)))
        {
            _version++;
            Changed?.Invoke();
            return new(ButtonStatus.Stale);
        }
        _version++;
        Busy = true;
        try
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(_closed.Token, token, Document?.Token ?? default);
            using var request = Document != null
                ? _session.Execution.BeginDocumentAction(Document, "ui.buttons:" + key, stop.Token)
                : _session.Execution.BeginRequest("ui.buttons:" + key, stop.Token, title: _context == ReadingContext.Title);
            request.Ticket.Target = down.Offer!.Target;
            request.Ticket.Revision = down.Offer.Revision;
            var run = new Interaction(this, down, request);
            try
            {
                Changed?.Invoke();
                var code = await run.Execute(_buttons[key].Action);
                run.EnsureOwner();
                string result = code ?? run.Receipt ?? "completed";
                if (!request.Complete(result)) return new(ButtonStatus.Stale);
                if (!run.Rejected) Returned?.Invoke(result);
                return new(run.Rejected ? ButtonStatus.Failed : ButtonStatus.Completed, result);
            }
            catch (Interrupted e)
            {
                if (request.CanReport && request.Ticket.Result == null) request.Complete(e.Status.ToString().ToLowerInvariant());
                if (e.Status == ButtonStatus.Left) Dispose();
                return new(e.Status, run.Receipt, e.Message);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                if (request.CanReport && request.Ticket.Result == null) request.Complete("failed");
                return new(ButtonStatus.Failed, run.Receipt, e.Message);
            }
            catch (OperationCanceledException)
            {
                return new(!IsCurrent ? ButtonStatus.Stale :
                    request.Ticket.Result == "timeout" ? ButtonStatus.Timeout : ButtonStatus.Cancelled, run.Receipt);
            }
        }
        catch (OperationCanceledException) { return new(ButtonStatus.Cancelled); }
        finally { Busy = false; Changed?.Invoke(); }
    }

    private sealed class Interrupted(ButtonStatus status, string message) : Exception(message)
    {
        public ButtonStatus Status { get; } = status;
    }

    private sealed class Interaction(ReadingButtonPage page, ReadingButtonState down,
        SessionExecutionService.PendingStoryRequest request)
    {
        private readonly Dictionary<string, bool> _path = new(StringComparer.Ordinal);
        private int _budget = 512;
        internal string? Receipt { get; private set; }
        internal bool Rejected { get; private set; }

        internal void EnsureOwner()
        {
            request.Token.ThrowIfCancellationRequested();
            if (!page.IsCurrent || !request.IsCurrent) throw new Interrupted(ButtonStatus.Stale, "页面已失效。");
        }

        private ReadingConditionFrame Recheck()
        {
            EnsureOwner();
            // After a write the button may legitimately disappear. Only allow feedback
            // and return paths based on a fresh frame; never repeat a write.
            if (Receipt != null)
                return page._session.Conditions.Capture(page._context, page._read(down.Key).Values);
            var now = page.Read(down.Key);
            if (!page.Matches(down, now) || _path.Any(pair => now.Frame!.Evaluate(pair.Key) != pair.Value))
                throw new Interrupted(ButtonStatus.Stale, "资格、价格、对象或分支已变更，请重新选择。");
            return now.Frame!;
        }

        private async ValueTask<ButtonAnswer> Ask(ButtonStep.Ask ask, ReadingConditionFrame frame)
        {
            if (Receipt != null) throw new Interrupted(ButtonStatus.Failed, "已提交，不能再次询问。");
            var prompt = frame.BindText(ask.Text);
            if (prompt.Render(ReadingLayout.Hint).Diagnostic is { } missing)
                throw new Interrupted(ButtonStatus.Failed, missing);
            var answer = page._prompts.AskAsync(prompt, request.Token).AsTask();
            if (ask.TimeoutMs > 0)
            {
                using var clock = CancellationTokenSource.CreateLinkedTokenSource(request.Token);
                var delay = Task.Delay(TimeSpan.FromMilliseconds(ask.TimeoutMs), page._session.StoryClock, clock.Token);
                var first = await Task.WhenAny(answer, delay);
                clock.Cancel();
                if (first == delay && !request.Token.IsCancellationRequested) request.Stop("timeout");
            }
            var value = await answer.WaitAsync(request.Token);
            EnsureOwner();
            if (value == ButtonAnswer.Cancel) throw new Interrupted(ButtonStatus.Cancelled, "已取消。");
            if (value is not (ButtonAnswer.Yes or ButtonAnswer.No))
                throw new Interrupted(ButtonStatus.Failed, "未知确认结果。");
            var current = Recheck();
            if ((page._context == ReadingContext.Title || page.Document != null) &&
                !prompt.Render(ReadingLayout.Hint).Runs.SequenceEqual(current.BindText(ask.Text).Render(ReadingLayout.Hint).Runs))
                throw new Interrupted(ButtonStatus.Stale, "确认内容已变更，请重新选择。");
            return value;
        }

        internal async ValueTask<string?> Execute(ButtonSequence sequence)
        {
            foreach (var step in sequence.Steps)
            {
                if (--_budget < 0) throw new Interrupted(ButtonStatus.Failed, "动作步骤超过上限。");
                var frame = Recheck();
                string? result;
                switch (step)
                {
                    case ButtonStep.Return r: return r.Result;
                    case ButtonStep.Show s:
                        await page._prompts.ShowAsync(frame.BindText(s.Text), request.Token).AsTask().WaitAsync(request.Token);
                        Recheck();
                        continue;
                    case ButtonStep.Branch b:
                        var selected = frame.Evaluate(b.Condition);
                        if (Receipt == null)
                        {
                            if (selected != down.Frame!.Evaluate(b.Condition))
                                throw new Interrupted(ButtonStatus.Stale, "动作分支已变更。");
                            _path[b.Condition] = selected;
                        }
                        result = await Execute(selected ? b.Then : b.Else);
                        break;
                    case ButtonStep.Ask a:
                        var answer = await Ask(a, frame);
                        result = await Execute(answer == ButtonAnswer.Yes ? a.Yes : a.No);
                        break;
                    case ButtonStep.Call c:
                        var code = await Execute(page.Catalog.Flows[c.Flow].Steps) ?? "completed";
                        result = await Route(c.On, code);
                        break;
                    case ButtonStep.Submit s:
                        if (Receipt != null) throw new Interrupted(ButtonStatus.Failed, "同次点击不能重复提交。");
                        var commit = page._commands[(down.Key, s.Command)];
                        var receipt = commit.Commit(down.Offer!);
                        if (string.IsNullOrWhiteSpace(receipt.Result))
                            throw new Interrupted(ButtonStatus.Failed, "业务返回空结果。");
                        Receipt = receipt.Result;
                        Rejected = !receipt.Accepted;
                        if (receipt.Leave && receipt.Accepted) throw new Interrupted(ButtonStatus.Left, "已离开当前页面。");
                        EnsureOwner();
                        result = await Route(s.On, receipt.Result);
                        if (Rejected && result == null) result = receipt.Result;
                        break;
                    default: throw new InvalidOperationException("未知按钮动作。");
                }
                if (result != null) return result;
            }
            return null;
        }

        private async ValueTask<string?> Route(IReadOnlyDictionary<string, ButtonSequence> on, string code)
        {
            if (on.TryGetValue(code, out var route)) return await Execute(route);
            if (code == "completed") return null;
            return code;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _down = null;
        _closed.Cancel();
        _closed.Dispose();
    }
}
