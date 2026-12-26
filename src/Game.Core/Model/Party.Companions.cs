using Game.Core.Definitions;
using Game.Core.Model.Character;
using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed partial class Party
{
    private sealed class Link(CharacterInstance source, CompanionPlan plan)
    {
        public CharacterInstance Source { get; } = source;
        public string? Master { get; set; }
        public bool Enabled { get; set; } = plan.InitiallyEnabled;
        public HashSet<string> Skills { get; } = new(StringComparer.Ordinal);
    }

    private Dictionary<string, Link>? _companions;

    public bool HasCompanion(string id) => TryGetCharacter(id, out var c) && c.Definition.Companion != null;
    public string? MasterOf(string id) => _companions?.GetValueOrDefault(id)?.Master;
    public bool CompanionEnabled(string id) => _companions?.GetValueOrDefault(id)?.Enabled ??
        (TryGetCharacter(id, out var c) && c.Definition.Companion?.InitiallyEnabled == true);
    public bool SkillAllowed(string id, string skill) => _companions?.GetValueOrDefault(id)?.Skills.Contains(skill) == true;

    private Link Edit(string id)
    {
        if (!TryGetCharacter(id, out var c) || c.Definition.Companion is not { } plan)
            throw new InvalidOperationException($"未持有可配置的附属角色 {id}。");
        _companions ??= new(StringComparer.Ordinal);
        if (!_companions.TryGetValue(id, out var link)) _companions.Add(id, link = new(c,plan));
        return link;
    }

    private bool WouldCycle(string id, string master)
    {
        for (string? cursor = master; cursor != null; cursor = MasterOf(cursor))
            if (cursor == id) return true;
        return false;
    }

    public bool CanBind(string id, string master) =>
        TryGetCharacter(id, out var c) && c.Definition.Companion is { } plan &&
        TryGetMember(master, out var candidate) && !WouldCycle(id,master) &&
        (plan.Masters == null || plan.Masters.Contains(candidate.Definition.Id)) &&
        candidate.Level >= plan.MinLevel &&
        (plan.Requirements == null || plan.Requirements.All(x => candidate.GetBaseStat(x.Key) >= x.Value));

    public string BindCompanion(string id, string master)
    {
        if (!HasCompanion(id) || master != "" && !ContainsMember(master)) return "missing";
        if (master != "" && WouldCycle(id,master)) return "cycle";
        var link = Edit(id);
        var policy = link.Source.Definition.Companion!.OnFailure;
        string? next = master == "" ? null : master;
        string status = master == "" ? "released" : "bound";
        if (next != null && !CanBind(id,next))
        {
            if (policy == "clear" || link.Master != null && !CanBind(id,link.Master))
            {
                next = null;
                status = "cleared";
            }
            else if (policy == "assign") status = "assigned_ineligible";
            else return "rejected";
        }
        if (link.Master != next)
        {
            var old = link.Master;
            Revoke(link);
            link.Master = next;
            if (old != null) ClampSource(old);
            if (next != null) ClampSource(next);
        }
        return status;
    }

    public void EnableCompanion(string id, bool enabled)
    {
        var link = Edit(id);
        if (link.Enabled == enabled) return;
        link.Enabled = enabled;
        Revoke(link);
        if (link.Master != null) ClampSource(link.Master);
    }

    public void AllowSkill(string id, string skill, bool enabled)
    {
        if (!TryGetCharacter(id,out var c) || c.Definition.Companion?.Skills.Contains(skill) != true ||
            enabled && c.GetExternalSkillLevel(skill) == null)
            throw new InvalidOperationException($"不可授权 {id}/{skill}。");
        var link = Edit(id);
        if (enabled ? link.Skills.Add(skill) : link.Skills.Remove(skill)) Revoke(link,skill);
    }

    private void Revoke(Link link, string? skill = null)
    {
        if (link.Master != null && TryGetCharacter(link.Master, out var owner))
            owner.RevokeLoan(link.Source.Id, skill);
    }

    private void InvalidateLoans(string id)
    {
        if (_companions == null) return;
        foreach (var link in _companions.Values)
            if (link.Source.Id == id || link.Master == id)
            {
                Revoke(link);
                if (link.Master != null) ClampSource(link.Master);
            }
    }

    internal bool IsLinked(CharacterInstance master, CharacterInstance source) =>
        _companions?.GetValueOrDefault(source.Id) is { Enabled:true } link &&
        ReferenceEquals(link.Source,source) && link.Master == master.Id &&
        TryGetMember(master.Id,out var candidate) && ReferenceEquals(candidate,master) &&
        !ContainsReserve(source.Id) && CanBind(source.Id,master.Id);

    internal IEnumerable<CharacterInstance> ActiveCompanions(CharacterInstance master)
    {
        if (_companions == null) yield break;
        // Use roster order, independent of link creation order or save serialization.
        foreach (var actor in GetActiveMembers())
            if (IsLinked(master,actor)) yield return actor;
    }

    private IReadOnlyList<CompanionRecord>? SaveCompanions() =>
        _companions?.Values.OrderBy(x => x.Source.Id, StringComparer.Ordinal)
            .Select(x => new CompanionRecord(x.Source.Id,x.Source.Definition.Companion!.Id,x.Master,
                x.Enabled,x.Skills.Order(StringComparer.Ordinal).ToArray())).ToArray();

    private void RestoreCompanions(IReadOnlyList<CompanionRecord>? rows)
    {
        foreach (var row in rows ?? [])
        {
            if (row == null || string.IsNullOrEmpty(row.Id) || !TryGetCharacter(row.Id,out var source) ||
                source.Definition.Companion is not { } plan || plan.Id != row.Plan ||
                _companions?.ContainsKey(row.Id) == true || row.Skills == null ||
                row.Skills.Any(x => !plan.Skills.Contains(x)) || row.Skills.Distinct().Count() != row.Skills.Length ||
                row.Master != null && (!ContainsCharacter(row.Master) || WouldCycle(row.Id,row.Master)))
                throw new InvalidDataException($"无效主从记录：{row?.Id}。");
            var link = Edit(row.Id);
            link.Master = row.Master;
            link.Enabled = row.Enabled;
            link.Skills.UnionWith(row.Skills);
        }
    }
}
