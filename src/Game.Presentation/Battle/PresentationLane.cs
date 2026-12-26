using System.Runtime.CompilerServices;

namespace Game.Presentation.Battle;

// Each battle has one lane. A skip wakes only the current presentation;
// invalidation also prevents its queued successors from starting.
public sealed class PresentationLane
{
    private readonly ConditionalWeakTable<object, Task> _seen = new();
    private Task _tail = Task.CompletedTask;
    private bool _closed;
    private PresentationRun? _active;
    public bool Busy => !_tail.IsCompleted;
    public bool Skip() => !_closed && _active?.Skip() == true;

    public void Close()
    {
        _closed = true;
        _active?.Abort();
    }

    public Task Enqueue(object identity, Func<PresentationRun, Task> play)
    {
        if (_closed) return Task.FromCanceled(new CancellationToken(true));
        if (_seen.TryGetValue(identity, out var existing)) return existing;
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var previous = _tail;
        _tail = done.Task;
        _seen.Add(identity, done.Task);
        _ = PerformAsync(previous, done, play);
        return done.Task;
    }

    private async Task PerformAsync(Task previous, TaskCompletionSource done, Func<PresentationRun, Task> play)
    {
        // A fault belongs to its original caller. It cannot poison the next input.
        await previous.ConfigureAwait(ConfigureAwaitOptions.ContinueOnCapturedContext | ConfigureAwaitOptions.SuppressThrowing);
        if (_closed)
        {
            done.TrySetCanceled();
            return;
        }
        using var run = new PresentationRun();
        _active = run;
        Exception? failure = null;
        try { await play(run); }
        catch (Exception error) { failure = error; }
        finally { _active = null; }
        if (_closed || failure is OperationCanceledException) done.TrySetCanceled();
        else if (failure != null) done.TrySetException(failure);
        else done.TrySetResult();
    }
}

public sealed class PresentationRun : IDisposable
{
    private readonly CancellationTokenSource _stop = new();
    public bool Skipped { get; private set; }
    public bool Aborted { get; private set; }
    public bool Playing => !Skipped && !Aborted;

    internal bool Skip()
    {
        if (!Playing) return false;
        Skipped = true;
        _stop.Cancel();
        return true;
    }

    internal void Abort()
    {
        Aborted = true;
        _stop.Cancel();
    }

    public async Task WaitAsync(Task work)
    {
        if (!Playing) return;
        try { await work.WaitAsync(_stop.Token); }
        catch (OperationCanceledException) when (!Playing) { }
    }

    public void Dispose() => _stop.Dispose();
}
