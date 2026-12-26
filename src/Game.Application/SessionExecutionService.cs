using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

public sealed class StoryRequestTicket
{
    internal StoryRequestTicket(long generation, long number, string owner)
    {
        Generation = generation;
        Number = number;
        Owner = owner;
    }

    public long Generation { get; }
    public long Number { get; }
    public string Owner { get; }
    public string? ScriptId { get; internal init; }
    public string? Segment { get; internal init; }
    public long Step { get; internal init; }
    public string? Target { get; internal set; }
    public long Revision { get; internal set; }
    public bool IsTimedChoice { get; internal set; }
    public int? Remaining { get; internal set; }
    public string? Result { get; internal set; }
}

public sealed class SessionExecutionService(GameSession session)
{
    private ActiveExecution? _current;
    private SaveGame? _checkpoint;
    private PendingStoryRequest? _pendingRequest;

    private long _nextRequest;
    internal bool HasFlowCursor => _current?.Cursor != null;
    public StoryRequestTicket? Pending => _pendingRequest?.Ticket;

    internal void RefreshChoice() => _pendingRequest?.RefreshChoice();

    // Requests are owned by the session thread. A timeout or closing page must supply
    // its original ticket, even when another page shows the very same operation.
    public bool CancelRequest(StoryRequestTicket ticket, bool timedOut = false)
    {
        if (_pendingRequest is not { } pending || !ReferenceEquals(ticket, pending.Ticket)) return false;
        return pending.Stop(timedOut ? "timeout" : "cancelled");
    }

    internal PendingStoryRequest BeginRequest(string name, CancellationToken token, bool title = false)
    {
        token.ThrowIfCancellationRequested();
        if ((title ? !AllowsTitle : IsTerminal) || _pendingRequest is not null)
            throw new InvalidOperationException("当前流程已结束或已有等待确认的操作。");
        var cursor = title ? null : _current?.Cursor;
        var ticket = new StoryRequestTicket(session.Generation, checked(++_nextRequest), name)
        {
            ScriptId = cursor?.Script, Segment = cursor?.Segment, Step = cursor?.Step ?? 0,
        };
        return _pendingRequest = new PendingStoryRequest(this, session.State, token, ticket, title);
    }

    // An open document retains its outer ticket. A button may time out independently;
    // it never replaces the ticket that blocks story re-entry and saving.
    internal PendingStoryRequest BeginDocumentAction(PendingStoryRequest document, string name, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!ReferenceEquals(_pendingRequest, document) || document.Ticket.Result != null || !document.IsCurrent)
            throw new OperationCanceledException("文卷已关闭。");
        var action = new StoryRequestTicket(session.Generation, checked(++_nextRequest), name);
        return new(this, session.State, token, action, document.Title, document);
    }

    internal sealed class PendingStoryRequest(
        SessionExecutionService owner, GameState state, CancellationToken token, StoryRequestTicket ticket, bool title,
        PendingStoryRequest? document = null) : IDisposable
    {
        private readonly CancellationTokenSource _stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        public StoryRequestTicket Ticket => ticket;
        public CancellationToken Token => _stop.Token;
        public GameState State => state;

        internal bool Title => title;
        private bool OwnsTicket => ReferenceEquals(owner._pendingRequest, document ?? this) &&
            (document == null || document.Ticket.Result == null && !document.Token.IsCancellationRequested);
        private bool Ended => title ? !owner.AllowsTitle : owner.IsTerminal;
        public bool IsCurrent
        {
            get
            {
                if (!OwnsTicket || Ended) return false;
                Token.ThrowIfCancellationRequested();
                return true;
            }
        }

        public async ValueTask WaitAsync(ValueTask task)
        {
            try { await task.AsTask().WaitAsync(Token); }
            catch (OperationCanceledException) when (!ReferenceEquals(owner._pendingRequest, this) || owner.IsTerminal) { }
        }

        public async ValueTask<T> WaitAsync<T>(ValueTask<T> task)
        {
            try
            {
                return await task.AsTask().WaitAsync(Token);
            }
            catch (OperationCanceledException) when (!ReferenceEquals(owner._pendingRequest, this) || owner.IsTerminal)
            {
                return default!;
            }
        }

        // A presentation has a shorter lifetime than the business ticket. Even a host
        // which ignores cancellation cannot submit an answer from the previous view.
        private CancellationTokenSource? _presentation;
        internal void RefreshChoice() => _presentation?.Cancel();

        public async ValueTask<int?> PresentAsync(GameSession current, IRuntimeHost host, ChoiceContext choice, int timeoutMs)
        {
            using var view = CancellationTokenSource.CreateLinkedTokenSource(Token);
            _presentation = view;
            try { return await ChooseAsync(current, host, choice, timeoutMs, view.Token); }
            catch (OperationCanceledException) when (view.IsCancellationRequested && !Token.IsCancellationRequested)
            {
                return null; // Caller redraws if the ticket is still pending.
            }
            finally { _presentation = null; }
        }

        // Explicitly cancellable choices have a result branch; cancelling an outer execution still aborts it.
        public async ValueTask<int?> ChooseAsync(GameSession current, IRuntimeHost host, ChoiceContext choice, int timeoutMs,
            CancellationToken presentation = default)
        {
            var wait = presentation.CanBeCanceled ? presentation : Token;
            ArgumentOutOfRangeException.ThrowIfNegative(timeoutMs);
            try
            {
                ticket.IsTimedChoice = timeoutMs > 0;
                var task = host.ChooseOptionAsync(choice, wait).AsTask();
                if (timeoutMs > 0)
                {
                    using var timer = CancellationTokenSource.CreateLinkedTokenSource(wait);
                    var limit = Task.Delay(TimeSpan.FromMilliseconds(timeoutMs), current.StoryClock, timer.Token);
                    var finished = await Task.WhenAny(task, limit);
                    timer.Cancel();
                    if (finished == limit && !wait.IsCancellationRequested) Stop("timeout");
                }
                if (ticket.Result != null) return null;
                int selected = await task.WaitAsync(wait);
                return IsCurrent ? selected : null;
            }
            catch (OperationCanceledException) when (ticket.Result != null) { return null; }
        }

        public bool CanReport => OwnsTicket && !Ended &&
            !token.IsCancellationRequested;

        public bool Complete(string result)
        {
            if (!IsCurrent || ticket.Result is not null) return false;
            ticket.Result = result;
            return true;
        }

        internal bool Stop(string reason)
        {
            if (ticket.Result is not null) return false;
            ticket.Result = reason;
            _stop.Cancel();
            return true;
        }

        public void Dispose()
        {
            ticket.Result ??= "cancelled";
            if (ReferenceEquals(owner._pendingRequest, this)) owner._pendingRequest = null;
            _stop.Dispose();
        }
    }

    internal IDisposable EnterContinuation()
    {
        var root = _current ?? throw new InvalidOperationException("任务续接需要剧情或事件执行范围。");
        if (root.ContinuationDepth >= 32) throw new InvalidOperationException("任务续接嵌套超过 32 层。");
        root.ContinuationDepth++;
        return new Continuation(root);
    }

    private sealed class Continuation(ActiveExecution execution) : IDisposable
    {
        public void Dispose() => execution.ContinuationDepth--;
    }

    public StoryOutcome Outcome { get; private set; } = StoryOutcome.Completed;
    internal bool InExecution => _current != null;
    public bool CanSave => _current is null && _pendingRequest is null && !IsTerminal && !session.BattleService.InChallenge;
    // Returning to the title ends gameplay. A menu ticket cannot resume that story or enable saving.
    internal bool AllowsTitle => !session.IsRetired && Outcome is StoryOutcome.Completed or StoryOutcome.MainMenu;
    public bool IsTerminal => session.IsRetired || Outcome != StoryOutcome.Completed;

    public SessionExecution Begin(string reason, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (IsTerminal)
        {
            throw new InvalidOperationException("当前流程已经结束，请读档或开始新游戏。");
        }

        if (_pendingRequest is not null)
            throw new InvalidOperationException("等待中的操作不允许重入剧情。");

        if (_current is not null)
        {
            return new SessionExecution(this, _current, cancellationToken);
        }

        var checkpoint = session.SaveGameService.CaptureSave();
        if (!string.IsNullOrWhiteSpace(session.State.Location.CurrentMapId))
        {
            PublishCheckpoint(checkpoint, $"before {reason}");
        }

        var scope = new SessionExecution(this, session.State, checkpoint, cancellationToken);
        _current = scope.Execution;
        return scope;
    }

    public void End(StoryOutcome outcome)
    {
        if (outcome is not (StoryOutcome.Defeated or StoryOutcome.GameCompleted or StoryOutcome.MainMenu))
        {
            throw new ArgumentOutOfRangeException(nameof(outcome));
        }
        Outcome = outcome;
        _pendingRequest?.Stop("terminal");
        session.BattleService.CloseChallenge();
        session.ModState.CloseWindows();
    }

    public void RequestAutoSave(string reason)
    {
        if (CanSave)
        {
            PublishCheckpoint(session.SaveGameService.CaptureSave(), reason);
        }
    }

    internal void ObserveResult(StoryCommandResult result, GameState state)
    {
        if (ReferenceEquals(state, session.State) &&
            result.Outcome is StoryOutcome.Defeated or StoryOutcome.GameCompleted or StoryOutcome.MainMenu)
        {
            End(result.Outcome.Value);
        }
    }

    public bool IsCurrentCheckpoint(AutoSaveRequestedEvent request) =>
        !IsTerminal && ReferenceEquals(request.State, session.State) && ReferenceEquals(request.Save, _checkpoint);

    internal StoryOutcome GetOutcome(GameState state) =>
        !session.IsRetired && ReferenceEquals(state, session.State) ? Outcome : StoryOutcome.StateReplaced;

    internal void Reset()
    {
        session.BattleService.CloseChallenge();
        var pending = _pendingRequest;
        _pendingRequest = null;
        var previous = _current;
        _current = null;
        _checkpoint = null;
        Outcome = StoryOutcome.Completed;
        // Stopping a pending request can immediately complete and dispose the outer
        // execution. Keep its cancellation source alive until both signals are sent.
        if (previous == null) pending?.Stop("expired");
        else previous.Cancel(pending);
    }

    internal void Finish(ActiveExecution execution, bool completed)
    {
        if (!ReferenceEquals(_current, execution)) return;
        _current = null;
        if (IsTerminal && !session.Payments.Pending && !session.ModState.HasPendingMemories) return;
        Exception? paymentFailure = null;
        if (completed && session.Payments.Pending)
        {
            try
            {
                session.Payments.Commit();
                _checkpoint = null; // Ignore late deliveries of the pre-payment auto save.
            }
            catch (Exception error) { paymentFailure = error; completed = false; }
        }
        if (completed) session.ModState.CommitMemories();
        if (!completed && ReferenceEquals(execution.State, session.State))
        {
            session.ModState.DiscardMemories();
            session.Payments.Rollback();
            execution.Cancel();
            var wasStarted = session.PlayTimeService.IsStarted;
            var wasRunning = session.PlayTimeService.IsRunning;
            session.SaveGameService.RestoreState(execution.Checkpoint);
            if (wasStarted) session.PlayTimeService.Start();
            if (!wasRunning) session.PlayTimeService.Pause();
            session.Events.Publish(new ExecutionAbortedEvent());
            if (paymentFailure != null) throw new IOException(session.Capabilities.UsesRewards
                ? session.Display.Ui("rollback.reward") : session.Display.Ui("rollback.payment"), paymentFailure);
        }
    }

    private void PublishCheckpoint(SaveGame save, string reason)
    {
        _checkpoint = save;
        session.Events.Publish(new AutoSaveRequestedEvent(reason, session.State, save));
    }
}

// The service tracks one checkpoint shared by all nested scopes. Only the
// caller's outer scope owns the cancellation source; resetting just signals it.
internal sealed class ActiveExecution(GameState state, SaveGame checkpoint, CancellationTokenSource cancellation)
{
    public GameState State { get; } = state;
    public SaveGame Checkpoint { get; } = checkpoint;
    private readonly Lock _lifetime = new();
    private bool _cancelling;
    private bool _released;
    public CancellationToken Token { get; } = cancellation.Token;
    public bool Aborted { get; set; }
    public int ContinuationDepth { get; set; }
    public (string Script, string Segment, long Step)? Cursor { get; set; }

    public void Cancel(SessionExecutionService.PendingStoryRequest? pending = null)
    {
        bool signal;
        lock (_lifetime)
        {
            signal = !_released && !_cancelling;
            if (signal) _cancelling = true;
        }
        // Cancellation invokes user callbacks. Never call them under the lifetime lock.
        try
        {
            try { pending?.Stop("expired"); }
            finally { if (signal) cancellation.Cancel(); }
        }
        finally
        {
            if (signal)
            {
                lock (_lifetime)
                {
                    _cancelling = false;
                    if (_released) cancellation.Dispose();
                }
            }
        }
    }

    public void Release()
    {
        lock (_lifetime)
        {
            if (_released) return;
            _released = true;
            if (!_cancelling) cancellation.Dispose();
        }
    }
}

public sealed class SessionExecution : IDisposable
{
    private readonly SessionExecutionService _service;
    private readonly bool _nested;
    private readonly CancellationTokenSource _cancellation;
    private bool _finished;

    internal SessionExecution(SessionExecutionService service, GameState state, SaveGame checkpoint, CancellationToken token)
    {
        _service = service;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        Execution = new ActiveExecution(state, checkpoint, _cancellation);
    }

    internal SessionExecution(SessionExecutionService service, ActiveExecution execution, CancellationToken token)
    {
        _service = service;
        _nested = true;
        Execution = execution;
        _cancellation = CancellationTokenSource.CreateLinkedTokenSource(execution.Token, token);
    }

    internal ActiveExecution Execution { get; }
    internal GameState State => Execution.State;
    public CancellationToken Token => _cancellation.Token;
    public StoryOutcome Outcome => _service.GetOutcome(State);

    public StoryOutcome Complete()
    {
        var outcome = Outcome;
        if (!_finished)
        {
            if (!_nested && Execution.Aborted) throw new InvalidOperationException("子流程未完整执行，正在恢复检查点。");
            if (outcome != StoryOutcome.StateReplaced) Token.ThrowIfCancellationRequested();
            _finished = true;
            if (!_nested) _service.Finish(Execution, completed: true);
        }
        return outcome;
    }

    public void Dispose()
    {
        try
        {
            if (_finished) return;
            _finished = true;
            if (_nested) Execution.Aborted = true;
            else _service.Finish(Execution, completed: false);
        }
        finally
        {
            if (_nested) _cancellation.Dispose();
            else Execution.Release();
        }
    }
}
