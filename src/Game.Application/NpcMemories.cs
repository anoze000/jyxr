using System.Text.Json;
using Game.Application.Mods;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Persistence;
using Game.Core.Story;

namespace Game.Application;

// One F03 record per event. The entries are a set of witnesses, never a counter.
public sealed partial class ModStateService
{
    private const string MemoryType = "npc.memory";
    private static readonly JsonSerializerOptions MemoryFormat = new()
    {
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };
    private readonly Dictionary<string, ModValueRecord?> _pendingMemories = new(StringComparer.Ordinal);
    internal bool HasPendingMemories => _pendingMemories.Count != 0;
    internal void DiscardMemories() => _pendingMemories.Clear();

    private void ValidateMemoryRecord(ModValueRecord row, string domain, Party? roster)
    {
        var parts = row.Key.Split(':');
        var declaration = _session.Capabilities.Memories.GetValueOrDefault(row.Key);
        if (domain is not ("slot" or "profile") || row.Type != MemoryType || row.Version != 1 ||
            _definitions.ContainsKey(row.Key) || parts.Length != 2 || string.IsNullOrWhiteSpace(parts[0]) ||
            !ModCapabilities.IsKey(parts[1]) || declaration != null && row.Scope != declaration.Scope ||
            row.Value.ValueKind != JsonValueKind.Array || row.Value.GetArrayLength() == 0)
            throw new InvalidDataException($"经历 {row.Key} 的声明、版本或范围不匹配。");

        // Disabled packages keep inert records. On re-enable the entire identity must match again.
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var identities = new HashSet<string>(StringComparer.Ordinal);
        try
        {
            foreach (var actor in row.Value.Deserialize<NpcIdentity[]>(MemoryFormat)!)
            {
                if (actor == null || string.IsNullOrWhiteSpace(actor.Instance) || string.IsNullOrWhiteSpace(actor.Character) ||
                    !seen.Add(actor.Instance) || (row.Scope == "round"
                        ? actor.Identity != "" || roster == null || !roster.TryGetCharacter(actor.Instance, out var npc) ||
                            npc.Definition.Id != actor.Character
                        : !ModCapabilities.IsKey(actor.Identity) || !identities.Add(actor.Identity) ||
                            declaration != null && declaration.Actors?.Contains(actor) != true))
                    throw new InvalidDataException($"经历 {row.Key} 的人物缺失、重复或身份不符。");
            }
        }
        catch (JsonException error)
        {
            throw new InvalidDataException($"经历 {row.Key} 的人物记录损坏。", error);
        }
    }

    private NpcIdentity? ResolveActor(NpcMemoryDeclaration entry, string instance)
    {
        if (!_session.State.Party.TryGetCharacter(instance, out var npc)) return null;
        return entry.Scope == "round" ? new("", instance, npc.Definition.Id)
            : entry.Actors!.FirstOrDefault(a => a.Instance == instance && a.Character == npc.Definition.Id);
    }

    private ModValueRecord? MemoryRecord(string key, string scope) =>
        scope == "profile" && _pendingMemories.TryGetValue(key, out var pending)
            ? pending : Values(scope).GetValueOrDefault(key);

    public bool Remembers(string key, string instance)
    {
        if (!_session.Capabilities.Memories.TryGetValue(key, out var entry))
            throw new InvalidOperationException($"未声明经历 {key}。");
        if (_session.Execution.IsTerminal || MemoryRecord(key, entry.Scope) is not { } record ||
            ResolveActor(entry, instance) is not { } actor) return false;
        foreach (var row in record.Value.EnumerateArray())
            if (row.GetProperty(nameof(NpcIdentity.Instance)).ValueEquals(actor.Instance) &&
                row.GetProperty(nameof(NpcIdentity.Character)).ValueEquals(actor.Character) &&
                row.GetProperty(nameof(NpcIdentity.Identity)).ValueEquals(actor.Identity)) return true;
        return false;
    }

    internal void ChangeMemory(string key, string instance, bool remember)
    {
        if (!_session.Execution.InExecution || _session.Execution.IsTerminal ||
            !_session.Capabilities.Memories.TryGetValue(key, out var entry) ||
            ResolveActor(entry, instance) is not { } actor)
            throw new InvalidOperationException($"经历 {key} 需要有效剧情和匹配的人物实例：{instance}。");
        var witnesses = MemoryRecord(key, entry.Scope)?.Value.Deserialize<List<NpcIdentity>>(MemoryFormat) ?? [];
        if (remember == witnesses.Contains(actor)) return;
        if (remember) witnesses.Add(actor);
        else witnesses.Remove(actor);
        ModValueRecord? next = witnesses.Count == 0 ? null :
            new(key, entry.Scope, 1, MemoryType,
                JsonSerializer.SerializeToElement(witnesses.OrderBy(a => a.Instance, StringComparer.Ordinal), MemoryFormat));

        if (entry.Scope == "profile") _pendingMemories[key] = next;
        else if (next == null) _slot.Remove(key);
        else _slot[key] = next;
        _session.Events.Publish(new StoryStateChangedEvent());
    }

    // A payment must persist the exact profile that will be published on successful completion.
    internal GameProfileRecord WithPendingMemories(GameProfileRecord profile)
    {
        if (!HasPendingMemories) return profile;
        var rows = _profile.Where(p => !_pendingMemories.ContainsKey(p.Key)).Select(p => p.Value)
            .Concat(_pendingMemories.Values.OfType<ModValueRecord>()).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
        return profile with { ModValues = rows.Length == 0 ? null : rows };
    }

    internal void CommitMemories()
    {
        if (!HasPendingMemories) return;
        foreach (var (key, record) in _pendingMemories)
        {
            if (record == null) _profile.Remove(key);
            else _profile[key] = record;
        }
        DiscardMemories();
        _session.Profile.SetModValues(_profile.Values.OrderBy(r => r.Key, StringComparer.Ordinal).ToArray());
        _session.Events.Publish(new ProfileChangedEvent());
    }
}

internal sealed class NpcMemoryCommands(GameSession session)
{
    [ExpressionFunction("npc_remembers")]
    public bool Remembers(string key, string actor) => session.ModState.Remembers(key, actor);

    [StoryCommand("npc_remember")]
    public void Remember(string key, string actor) => session.ModState.ChangeMemory(key, actor, true);

    [StoryCommand("npc_forget")]
    public void Forget(string key, string actor) => session.ModState.ChangeMemory(key, actor, false);
}
