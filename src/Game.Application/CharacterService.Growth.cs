using Game.Core.Model.Character;

namespace Game.Application;

public readonly record struct CapacityView(int External, int Internal, int ExternalExcess, int InternalExcess)
{
    public bool Overflow => ExternalExcess > 0 || InternalExcess > 0;
}

public sealed partial class CharacterService
{
    public CapacityView Capacity(CharacterInstance character, string? template = null)
    {
        var cap = character.Growth?.Capacity(template ?? character.GrowTemplateId, State.Adventure.Round);
        var external = cap?.External ?? Config.MaxExternalSkillCount;
        var inner = cap?.Internal ?? Config.MaxInternalSkillCount;
        return new(external, inner, Math.Max(0, character.ExternalSkills.Count - external),
            Math.Max(0, character.InternalSkills.Count - inner));
    }

    private void CheckRoom(CharacterInstance character, string id, bool inner)
    {
        if (character.Growth?.Capacities is not { Length: > 0 }) return;
        var cap = Capacity(character);
        if (inner ? character.GetInternalSkillLevel(id) == null && character.InternalSkills.Count >= cap.Internal
                  : character.GetExternalSkillLevel(id) == null && character.ExternalSkills.Count >= cap.External)
            throw new InvalidOperationException("武学容量不足，已学招式保留。");
    }
}
