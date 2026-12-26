namespace Game.Core.Story;

public static class StoryRuntime
{
    public static IAsyncEnumerable<StoryEvent> RunAsync(
        StoryScript script,
        IStoryRuntimeContext host,
        string? startSegment = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(script);
        var session = new StoryRuntimeSession(script, host, startSegment);
        return session.RunAsync(cancellationToken);
    }
}
