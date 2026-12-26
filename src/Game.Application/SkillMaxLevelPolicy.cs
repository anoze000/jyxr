using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Application;

public sealed class SkillMaxLevelPolicy
{
    private readonly Func<GameConfig> _configProvider;
    private readonly Func<GameProfile> _profileProvider;
    private readonly Func<int> _roundProvider;

    private readonly Core.Abstractions.IContentRepository? _content;
    private int Cap(Core.Definitions.MasteryPlan? plan, int fallback) =>
        plan == null ? fallback : Math.Min(plan.MaxLevel, _configProvider().AbsoluteSkillMaxLevel);

    public SkillMaxLevelPolicy(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _content = session.ContentRepository;
        _configProvider = () => session.Config;
        _profileProvider = () => session.Profile;
        _roundProvider = () => session.State.Adventure.Round;
    }

    public SkillMaxLevelPolicy(GameConfig? config = null, GameProfile? profile = null, int round = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        var resolvedConfig = config ?? new GameConfig();
        var resolvedProfile = profile ?? new GameProfile();
        _configProvider = () => resolvedConfig;
        _profileProvider = () => resolvedProfile;
        _roundProvider = () => round;
    }

    public int GetMaxLevel(SkillInstance skill) =>
        skill switch
        {
            ExternalSkillInstance externalSkill => Math.Max(
                externalSkill.Level,
                GetMaxLevel(externalSkill.Definition)),
            InternalSkillInstance internalSkill => Math.Max(
                internalSkill.Level,
                GetMaxLevel(internalSkill.Definition)),
            FormSkillInstance formSkill => GetMaxLevel(formSkill.Parent),
            _ => throw new NotSupportedException($"Skill '{skill.GetType().Name}' does not have a mastery max level."),
        };

    public int GetMaxLevel(ExternalSkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Cap(definition.Mastery, GetExternalSkillMaxLevel(definition.Id));
    }

    public int GetMaxLevel(InternalSkillDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        return Cap(definition.Mastery, GetInternalSkillMaxLevel(definition.Id));
    }

    public int GetExternalSkillMaxLevel(string skillId) =>
        Cap(_content?.TryGetExternalSkill(skillId, out var skill) == true ? skill.Mastery : null, ResolveMaxLevel(_configProvider().BaseExternalSkillMaxLevel, skillId));

    public int GetInternalSkillMaxLevel(string skillId) =>
        Cap(_content?.TryGetInternalSkill(skillId, out var skill) == true ? skill.Mastery : null, ResolveMaxLevel(_configProvider().BaseInternalSkillMaxLevel, skillId));

    public int GetExternalSkillMaxLevelWithoutRoundBonus(string skillId) =>
        Cap(_content?.TryGetExternalSkill(skillId, out var skill) == true ? skill.Mastery : null, ResolveMaxLevelWithoutRoundBonus(_configProvider().BaseExternalSkillMaxLevel, skillId));

    public int GetInternalSkillMaxLevelWithoutRoundBonus(string skillId) =>
        Cap(_content?.TryGetInternalSkill(skillId, out var skill) == true ? skill.Mastery : null, ResolveMaxLevelWithoutRoundBonus(_configProvider().BaseInternalSkillMaxLevel, skillId));

    private int ResolveMaxLevel(int baseMaxLevel, string skillId)
    {
        var config = _configProvider();
        var roundBonus = CalculateRoundBonus(_roundProvider(), config.RoundsPerMaxSkillLevelIncrease);
        return ResolveMaxLevelCore(config, baseMaxLevel, skillId, roundBonus);
    }

    private int ResolveMaxLevelWithoutRoundBonus(int baseMaxLevel, string skillId) =>
        ResolveMaxLevelCore(_configProvider(), baseMaxLevel, skillId, roundBonus: 0);

    private int ResolveMaxLevelCore(
        GameConfig config,
        int baseMaxLevel,
        string skillId,
        int roundBonus)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(baseMaxLevel, 1);
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ArgumentOutOfRangeException.ThrowIfNegative(roundBonus);
        var absoluteMaxLevel = config.AbsoluteSkillMaxLevel;
        ArgumentOutOfRangeException.ThrowIfLessThan(absoluteMaxLevel, 1);
        return (int)Math.Min(
            (long)baseMaxLevel + _profileProvider().GetSkillMaxLevelBonus(skillId) + roundBonus,
            absoluteMaxLevel);
    }

    private static int CalculateRoundBonus(int round, int roundsPerIncrease)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(roundsPerIncrease, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(round, 1);
        return round / roundsPerIncrease;
    }
}
