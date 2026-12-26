using Game.Core;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Application;

// Only this refusal can be returned through the story's cancel branch.
internal sealed class EncounterUnavailableException(string message) : InvalidOperationException(message);

internal sealed class BattleEncounterGenerator(
    GameSession session, BattleDefinition battle, BattleEncounter encounter, GameDifficulty difficulty)
{
    private readonly HashSet<string> _used = battle.Participants
        .Where(p => p.Team != session.Config.BattlePlayerTeam && !string.IsNullOrWhiteSpace(p.CharacterId))
        .Select(p => p.CharacterId!).ToHashSet(StringComparer.Ordinal);
    private readonly List<EnemyOrigin> _origins = [];
    public IReadOnlyList<EnemyOrigin> Origins => _origins.AsReadOnly();

    public CharacterInstance Create(BattleRandomParticipantDefinition slot, int index, EquipmentInstanceFactory equipment)
    {
        var pool = encounter.Slots[index];
        bool Available(string key) => !encounter.Unique || !_used.Contains(key);
        int? chosen = Pick(pool.Templates, Available);
        var template = chosen is int pos ? pool.Templates[pos].Id : pool.Fallback;
        if (template == null || !Available(template))
            throw new EncounterUnavailableException($"第 {index + 1} 个敌人没有可用模板（{pool.Id}）。");
        _used.Add(template);

        var added = new List<string>();
        var origin = new EnemyOrigin(index, pool.Id, slot.Boss, template, chosen, added.AsReadOnly());
        var definition = session.ContentRepository.GetCharacter(template);
        var character = CharacterMapper.CreateInitial(origin.CharacterId, definition, equipment);
        character.ApplyBattleName(slot);
        if (!string.IsNullOrWhiteSpace(slot.Model)) character.Model = slot.Model.Trim();
        Strengthen(character, pool);

        for (int i = 0; i < pool.TalentCount; i++)
        {
            int? pick = Pick(pool.Talents, id => !character.HasCandidateTalent(id) &&
                !character.HasTalent(id) && ProceduralBattleCharacterFactory.IsTalentAllowedForGender(id, character.Gender));
            if (pick == null)
            {
                if (pool.AllowFewerTalents) break;
                throw new EncounterUnavailableException($"第 {index + 1} 个敌人没有足够的可用天赋（{pool.Id}）。");
            }
            var talent = pool.Talents[pick.Value].Id;
            character.LearnTalent(session.ContentRepository.GetTalent(talent));
            added.Add(talent);
        }
        _origins.Add(origin);
        return character;
    }

    private int? Pick(IReadOnlyList<EnemyChoice> choices, Func<string, bool> eligible)
    {
        var entries = new List<PoolEntry>(choices.Count);
        var indices = new Dictionary<string, int>(StringComparer.Ordinal);
        for (int i = 0; i < choices.Count; i++)
        {
            var item = choices[i];
            if (item.Weight == 0 || item.Difficulty != null && item.Difficulty != difficulty) continue;
            string key = $"{i}:{item.Id}";
            entries.Add(new PoolEntry(key, item.Weight, eligible(item.Id)));
            indices.Add(key, i);
        }
        string picked = session.Sampling.Pick(session.RandomService, entries,
            distinct: false, retries: encounter.Retries, drawFixed: encounter.DrawFixed);
        return picked.Length == 0 ? null : indices[picked];
    }

    private void Strengthen(CharacterInstance character, EnemyPool pool)
    {
        static int Raise(int current, int bonus, int limit) =>
            current >= limit ? current : (int)Math.Min(limit, (long)current + bonus);

        foreach (var (stat, increment) in pool.Stats)
            if (increment != 0) character.AddBaseStat(stat, increment);
        if (pool.LevelBonus > 0)
        {
            int cap = Math.Min(character.Growth?.MaxLevel ?? int.MaxValue, session.Config.MaxLevel);
            character.SetLevel(Raise(character.Level, pool.LevelBonus, cap));
            int minimum = character.Growth?.Minimum(character.Level) ??
                CharacterLevelProgression.GetTotalExperienceRequiredForLevel(character.Level);
            if (minimum > character.Experience) character.GrantExperience(minimum - character.Experience);
        }
        if (pool.SkillBonus > 0)
        {
            foreach (var skill in character.ExternalSkills.Cast<SkillInstance>().Concat(character.InternalSkills))
                skill.Level = Raise(skill.Level, pool.SkillBonus,
                    Math.Min(skill.Mastery?.MaxLevel ?? int.MaxValue, session.Config.AbsoluteSkillMaxLevel));
        }
        character.RebuildSnapshot();
    }
}
