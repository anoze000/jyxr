using System.Text.Json;
using Game.Application;
using Game.Core.Persistence;
using Game.Core.Serialization;
using Game.Godot.Settings;
using Godot;

namespace Game.Godot.Persistence;

public partial class ProfilePersistenceCoordinator : Node
{
    private GameSession? _session;
    private UserSettingsService? _settings;
    private LocalProfileStore? _store;
    private string? _savedSnapshot;
    private long _lastCheckpoint;

    public override void _Ready() => ProcessMode = ProcessModeEnum.Always;

    public void Bind(GameSession session, LocalProfileStore store, UserSettingsService settings, string snapshot)
    {
        _session = session;
        _settings = settings;
        _store = store;
        _savedSnapshot = snapshot;
        _lastCheckpoint = TimeProvider.System.GetTimestamp();
    }

    public void FlushNow()
    {
        TryPersist(FlushProfile);
        TryPersist(() => _settings?.Flush());
    }

    // A failed write must stop a switch: this coordinator is the only owner of pending edits.
    internal void FlushBeforeSwitch()
    {
        if (_session?.Payments.Pending == true)
            throw new InvalidOperationException("请等待结算结束再切换 MOD。");
        FlushProfile();
        _settings?.Flush();
    }

    private void FlushProfile()
    {
        if (_session is null || _session.Payments.Pending) return;
        _session.PlayTimeService.Checkpoint();
        var snapshot = Snapshot(_session);
        if (snapshot == _savedSnapshot) return;
        _store!.Save(snapshot);
        _savedSnapshot = snapshot;
    }

    public override void _Process(double delta)
    {
        if (_session is not null &&
            TimeProvider.System.GetElapsedTime(_lastCheckpoint) >= TimeSpan.FromSeconds(60))
        {
            _lastCheckpoint = TimeProvider.System.GetTimestamp();
            FlushNow();
        }
        TryPersist(() => _settings?.FlushIfDue());
    }

    public override void _ExitTree()
    {
        _session?.PlayTimeService.Stop();
        FlushNow();
    }

    internal static string Snapshot(GameSession session) => JsonSerializer.Serialize(GameProfileRecord.Create(session.Profile), GameJson.Default);

    private static void TryPersist(Action action)
    {
        try { action(); }
        catch (Exception exception) { Game.Logger.Error("Persisting user data failed; pending changes retained.", exception); }
    }
}
