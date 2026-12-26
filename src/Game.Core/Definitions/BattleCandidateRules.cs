using Game.Core.Model.Skills;
using Game.Core.Definitions.Skills;

namespace Game.Core.Definitions;

public enum BattleFallback { Rest, MoveRest, End }

public sealed record BattleCandidateRules(bool Move, bool Ordinary, bool Borrowed, bool Special,
    bool Support, IReadOnlySet<string> Items, BattleFallback Fallback)
{
    internal bool Allows(SkillInstance skill, bool attackOnly) => skill switch
    {
        SpecialSkillInstance s when s.Definition.Intent == SpecialSkillIntent.Support => Support && !attackOnly,
        SpecialSkillInstance s => Special && s.Definition.Intent == SpecialSkillIntent.Offensive,
        { Loan: not null } => Borrowed,
        _ => Ordinary
    };
}
