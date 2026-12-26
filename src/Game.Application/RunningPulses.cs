using System.Globalization;
using System.Text.Json;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

public sealed partial class ModStateService
{
    private const string PulseType = "running.pulse";
    private sealed class Pulse(long start, int limit)
    {
        internal readonly long Start = start;
        internal readonly int Limit = limit;
        internal int Count;
    }

    private sealed class PulseGroup
    {
        internal readonly Dictionary<int, Pulse> Active = [];
        internal double Elapsed;
    }
    private readonly Dictionary<string, PulseGroup> _pulses = new(StringComparer.Ordinal);

    private string PulseKey(string owner, int id)
    {
        if (!_session.Capabilities.PulseOwners.Contains(owner) || _session.IsRetired || id is < 0 or > 49)
            throw new InvalidOperationException($"无效现实标记 {owner}/{id}。");
        return owner + ":@pulse." + id.ToString(CultureInfo.InvariantCulture);
    }

    private (string Owner, int Id, Pulse Entry) CheckPulse(ModValueRecord r, string domain)
    {
        var pair = r.Key.Split(":@pulse.");
        if (domain != "slot" || r.Scope != "round" || r.Version != 1 || pair.Length != 2 ||
            !_session.Capabilities.PulseOwners.Contains(pair[0]) ||
            !int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out int id) ||
            id is < 0 or > 49 || r.Key != PulseKey(pair[0],id) ||
            r.Value.ValueKind != JsonValueKind.Array || r.Value.GetArrayLength() != 2 ||
            r.Value[0].ValueKind != JsonValueKind.Number || !r.Value[0].TryGetInt64(out long start) ||
            start < 0 || start > DateTime.MaxValue.Ticks ||
            r.Value[1].ValueKind != JsonValueKind.Number || !r.Value[1].TryGetInt32(out int target) || target < 1)
            throw new InvalidDataException($"现实标记 {r.Key} 缺少有效起点、计次目标或所属包。");
        return (pair[0],id,new(start,target));
    }

    private void RestartPulses()
    {
        _pulses.Clear();
        foreach (var record in _slot.Values)
        {
            if (record.Type != PulseType) continue;
            var (owner,id,entry) = CheckPulse(record,"slot");
            Group(owner).Active.Add(id,entry);
        }
    }

    private PulseGroup Group(string owner)
    {
        if (!_pulses.TryGetValue(owner,out var group)) _pulses.Add(owner,group = new());
        return group;
    }

    // One scheduled callback contributes at most one tick. Suspended time is never replayed.
    public void AdvancePulses(long generation, double seconds)
    {
        if (generation != _session.Generation || _session.IsRetired || _session.Execution.IsTerminal) return;
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        foreach (var group in _pulses.Values)
        {
            if (group.Active.Count == 0 || (group.Elapsed += seconds) < 1) continue;
            group.Elapsed = 0;
            foreach (var item in group.Active.Values)
                if (item.Count < item.Limit) item.Count++;
        }
    }

    internal void StartPulse(string owner, int id, double beats, bool replace)
    {
        var key = PulseKey(owner,id);
        if (!replace && _slot.ContainsKey(key)) return;
        if (!double.IsFinite(beats) || beats > int.MaxValue) throw new ArgumentOutOfRangeException(nameof(beats));
        int limit = (int)Math.Max(1,Math.Truncate(beats));
        var start = _session.StoryClock.GetUtcNow().UtcTicks;
        _slot[key] = new(key,"round",1,PulseType,JsonSerializer.SerializeToElement(new long[] { start,limit }));
        var group = Group(owner);
        group.Elapsed = 0;
        group.Active[id] = new(start,limit);
    }

    internal bool CheckReady(string owner, int id, double seconds, bool take)
    {
        PulseKey(owner,id);
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        if (!_pulses.TryGetValue(owner,out var group) || !group.Active.TryGetValue(id,out var entry) ||
            entry.Count != entry.Limit ||
            (_session.StoryClock.GetUtcNow().UtcTicks-entry.Start)/(double)TimeSpan.TicksPerSecond < seconds) return false;
        if (take) group.Active.Remove(id);
        return true;
    }

    internal void ClearPulse(string owner, int id)
    {
        _slot.Remove(PulseKey(owner,id));
        _pulses.GetValueOrDefault(owner)?.Active.Remove(id);
    }
}

internal sealed class PulseQueries(GameSession session)
{
    [ExpressionFunction("pulse_ready")]
    public bool Ready(string owner, int id, double seconds) => session.ModState.CheckReady(owner,id,seconds,false);
}

internal sealed class PulseCommands(GameSession session, StoryVariableMutationService variables)
{
    [StoryCommand("pulse_start")]
    public void Start(string owner, int id, double beats, bool replace = false) =>
        session.ModState.StartPulse(owner,id,beats,replace);

    [StoryCommand("pulse_take")]
    public void Take(string owner, int id, double seconds, string result)
    {
        variables.ValidateTextResult(result);
        var took = session.ModState.CheckReady(owner,id,seconds,true);
        variables.Assign(result,ExpressionValue.FromString(took ? "taken" : "waiting"));
    }

    [StoryCommand("pulse_clear")]
    public void Clear(string owner, int id) => session.ModState.ClearPulse(owner,id);

    [StoryCommand("pulse_clear_all")]
    public void ClearAll(string owner)
    {
        for (int id = 0; id < 50; id++) Clear(owner,id);
    }
}
