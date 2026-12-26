using Game.Core.Model.Skills;
using Game.Core.Story;

namespace Game.Application;

internal sealed class MasteryCommands(GameSession session)
{
    [StoryCommand("train_skill")]
    public void Train(string actor, string kind, string id, int amount) =>
        session.CharacterService.TrainSkill(actor, kind, id, amount);
}

internal sealed class MasteryQueries(GameSession session)
{
    internal static SkillInstance Find(GameSession s, string actor, string kind, string id)
    {
        if (!s.Capabilities.Enabled.Contains(Mods.ModCapabilities.Mastery))
            throw new InvalidOperationException("需要 skill.mastery。");
        var owner = s.State.Party.GetMember(actor);
        SkillInstance? skill = kind switch
        {
            "external" => owner.ExternalSkills.SingleOrDefault(x => x.Id == id),
            "internal" => owner.InternalSkills.SingleOrDefault(x => x.Id == id),
            _ => null
        };
        return skill?.Mastery != null ? skill : throw new InvalidOperationException($"未持有可修炼的武学 {actor}/{kind}/{id}。");
    }

    [ExpressionFunction("mastery_value")]
    public int Value(string actor, string kind, string id, string key)
    {
        var skill = Find(session,actor,kind,id);
        return key switch
        {
            "level" => skill.Level, "exp" => skill.Exp,
            "max" => session.SkillMaxLevelPolicy.GetMaxLevel(skill),
            "cost" => SkillExperienceProgression.GetLevelUpExp(skill),
            _ => throw new InvalidOperationException($"未知武学查询 {key}。")
        };
    }

    [ExpressionFunction("practice_exp")]
    public int Practice(string actor, string equipmentId) =>
        session.State.Party.GetMember(actor).EquippedItems.Values.Single(x => x.Id == equipmentId &&
            x.Definition.Practice != null).PracticeExperience;
}
