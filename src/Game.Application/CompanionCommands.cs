using Game.Core.Model;
using Game.Core.Story;

namespace Game.Application;

internal sealed class CompanionsQueries(GameSession session)
{
    private Party Party => session.State.Party;
    [ExpressionFunction("companion_has")]
    public bool Has(string id) => Party.HasCompanion(id);
    [ExpressionFunction("companion_master")]
    public bool Master(string id, string actor) => Party.MasterOf(id) == actor;
    [ExpressionFunction("companion_enabled")]
    public bool Enabled(string id) => Party.CompanionEnabled(id);
    [ExpressionFunction("companion_allowed")]
    public bool Allowed(string id, string skill) => Party.SkillAllowed(id,skill);
    [ExpressionFunction("companion_eligible")]
    public bool Eligible(string id, string actor) => Party.CanBind(id,actor);
}

internal sealed class CompanionCommands(GameSession session, StoryVariableMutationService variables)
{
    [StoryCommand("companion_bind")]
    public void Bind(string id, string actor, string result)
    {
        variables.ValidateTextResult(result);
        variables.Assign(result, ExpressionValue.FromString(session.State.Party.BindCompanion(id,actor)));
    }

    [StoryCommand("companion_enable")]
    public void Enable(string id, bool enabled) => session.State.Party.EnableCompanion(id,enabled);
    [StoryCommand("companion_allow")]
    public void Allow(string id, string skill, bool enabled) => session.State.Party.AllowSkill(id,skill,enabled);
}
