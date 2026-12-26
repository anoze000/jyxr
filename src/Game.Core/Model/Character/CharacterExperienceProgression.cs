using Game.Core.Definitions;

namespace Game.Core.Model.Character;

public sealed record CharacterExperienceChange(
    CharacterInstance Character,
    int AddedExperience,
    int OldLevel,
    int NewLevel)
{
    public IReadOnlyList<GrowthAward> Awards { get; init; } = [];
    public IReadOnlyList<CharacterExperienceChange> Shared { get; init; } = [];
    public IReadOnlyList<PracticeChange> Practice { get; init; } = [];
    public bool LeveledUp => NewLevel > OldLevel;
}

public static class CharacterExperienceProgression
{
    public const string DefaultGrowTemplateId = "default";
    public const int DefaultLevelUpGrantedStatPoints = 2;

    public static CharacterExperienceChange TryAddExperience(
        CharacterInstance character,
        int experience,
        int maxLevel,
        Func<GrowTemplateDefinition> growTemplateResolver,
        int levelUpGrantedStatPoints = DefaultLevelUpGrantedStatPoints, bool inBattle = false,
        Func<CharacterInstance, GrowTemplateDefinition>? companionTemplate = null)
    {
        ArgumentNullException.ThrowIfNull(character);
        ArgumentNullException.ThrowIfNull(growTemplateResolver);
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxLevel, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(levelUpGrantedStatPoints);

        var addedExperience = ExperienceGainPolicy.Resolve(character, experience);
        CharacterExperienceChange Finish(CharacterExperienceChange change)
        {
            var practice = character.PracticeEquipped(experience, inBattle);
            if (practice.Count > 0) change = change with { Practice = practice };
            if (experience == 0 || companionTemplate == null || character.RuleParty is not { } party) return change;
            List<CharacterExperienceChange>? shared = null;
            foreach (var source in party.ActiveCompanions(character))
            {
                var plan = source.Definition.Companion!;
                var amount = (int)((long)experience * plan.SharePercent / 100);
                if (amount == 0) continue;
                // A share is a leaf, even if this actor is also a master.
                var receipt = TryAddExperience(source, amount, maxLevel, () => companionTemplate(source),
                    levelUpGrantedStatPoints, inBattle);
                if (receipt.LeveledUp && plan.RestoreOnLevel) source.RefillAfterSharedGrowth();
                (shared ??= []).Add(receipt);
            }
            if (shared == null) return change;
            if (shared.Any(r => r.LeveledUp)) character.RebuildSnapshot();
            return change with { Shared = shared };
        }
        if (character.Growth != null) return Finish(character.GainPlanned(addedExperience, maxLevel));
        var oldLevel = character.Level;
        character.GrantExperience(addedExperience);

        var resolvedLevel = Math.Max(
            oldLevel,
            CharacterLevelProgression.ResolveLevel(character.Experience, maxLevel));
        if (resolvedLevel > oldLevel)
        {
            ApplyLevelUps(character, oldLevel, resolvedLevel, growTemplateResolver(), levelUpGrantedStatPoints);
            character.RebuildSnapshot();
        }

        return Finish(new CharacterExperienceChange(character, addedExperience, oldLevel, character.Level));
    }

    public static CharacterExperienceChange TryAddExperience(
        CharacterInstance character,
        int experience,
        int maxLevel,
        GrowTemplateDefinition growTemplate,
        int levelUpGrantedStatPoints = DefaultLevelUpGrantedStatPoints)
    {
        ArgumentNullException.ThrowIfNull(growTemplate);
        return TryAddExperience(
            character,
            experience,
            maxLevel,
            () => growTemplate,
            levelUpGrantedStatPoints);
    }

    private static void ApplyLevelUps(
        CharacterInstance character,
        int oldLevel,
        int newLevel,
        GrowTemplateDefinition growTemplate,
        int levelUpGrantedStatPoints)
    {
        for (var currentLevel = oldLevel + 1; currentLevel <= newLevel; currentLevel += 1)
        {
            character.SetLevel(currentLevel);
            ApplyStatGrowth(character, growTemplate);
            character.GrantStatPoints(levelUpGrantedStatPoints);
        }
    }

    private static void ApplyStatGrowth(CharacterInstance character, GrowTemplateDefinition growTemplate)
    {
        foreach (var (statType, delta) in growTemplate.StatGrowth)
        {
            if (delta == 0 || statType == StatType.Wuxue)
            {
                continue;
            }

            character.AddBaseStat(statType, delta);
        }
    }
}
